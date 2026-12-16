<#
.SYNOPSIS
Builds and packages the Windows desktop release (desktop app + local API with web app + MCP server) with Velopack.

The installed app reads updates from the address in src/desktop/Jmac.Desktop/appsettings.json (updateUrl: the public
repository's GitHub Releases); -UpdateUrl replaces it for this build only (a local folder to try an update). Before packing, the
latest release of that repository is downloaded into the output folder, so that vpk also makes a delta package (a small
update instead of the whole app); -NoDelta skips it. Publish the result with desktop-publish.ps1.

.EXAMPLE
powershell -File .github/scripts/desktop-release.ps1 -Version 0.2.0
powershell -File .github/scripts/desktop-release.ps1 -Version 0.2.1 -OutputDir "$env:TEMP\jmac-feed" -UpdateUrl "$env:TEMP\jmac-feed"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [string]$OutputDir,

    [string]$PublishDir,

    [string]$UpdateUrl,

    [switch]$UncompressedApi,

    [switch]$SkipPack,

    [switch]$NoDelta
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') {
    throw "'$Version' is not a valid version (expected major.minor.patch, optionally -suffix)."
}

$displayVersion = ($Version -split '-')[0]
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'artifacts\releases'
}

if ([string]::IsNullOrWhiteSpace($PublishDir)) {
    $PublishDir = Join-Path $repoRoot 'artifacts\publish'
}

function Invoke-Checked {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    Write-Host ">> $FilePath $($Arguments -join ' ')" -ForegroundColor Cyan
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $FilePath $($Arguments -join ' ')"
    }
}

$appSettingsPath = Join-Path $repoRoot 'src\desktop\Jmac.Desktop\appsettings.json'
# The address the packaged app reads updates from: this build's -UpdateUrl, else the one in appsettings.json.
$effectiveUpdateUrl = if ([string]::IsNullOrWhiteSpace($UpdateUrl)) {
    $settings = [System.IO.File]::ReadAllText($appSettingsPath) | ConvertFrom-Json
    if ($settings.PSObject.Properties.Name -contains 'updateUrl') { [string]$settings.updateUrl } else { $null }
}
else {
    $UpdateUrl -replace '\\', '/'
}

Write-Host "Update address of this build: $(if ($effectiveUpdateUrl) { $effectiveUpdateUrl } else { 'none (no updates)' })" -ForegroundColor Green
$originalAppSettings = $null
if (-not [string]::IsNullOrWhiteSpace($UpdateUrl)) {
    $originalAppSettings = [System.IO.File]::ReadAllText($appSettingsPath)
    $json = $originalAppSettings | ConvertFrom-Json
    $normalizedUrl = $UpdateUrl -replace '\\', '/'
    $json | Add-Member -NotePropertyName 'updateUrl' -NotePropertyValue $normalizedUrl -Force
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($appSettingsPath, ($json | ConvertTo-Json -Depth 10), $utf8NoBom)
}

Push-Location $repoRoot
try {
    Invoke-Checked 'dotnet' @('tool', 'restore')

    if (Test-Path $PublishDir) {
        Remove-Item $PublishDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $PublishDir -Force | Out-Null
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

    # 1. Desktop app (self-contained: .NET + Windows App SDK)
    Invoke-Checked 'dotnet' @(
        'publish', 'src/desktop/Jmac.Desktop/Jmac.Desktop.csproj',
        '--configuration', 'Release',
        '--framework', 'net10.0-windows10.0.19041.0',
        '--runtime', 'win-x64',
        '--self-contained',
        '-p:WindowsAppSDKSelfContained=true',
        "-p:ApplicationDisplayVersion=$displayVersion",
        "-p:Version=$Version",
        '--output', $PublishDir
    )

    # 2. Local API + web app (api/Jmac.Api.exe + api/wwwroot/)
    $apiArgs = @(
        'publish', 'src/backend/Jmac.Api/Jmac.Api.csproj',
        '--configuration', 'Release',
        '--runtime', 'win-x64',
        '--self-contained',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:IncludeWebApp=true',
        '-p:DebugType=none',
        '-p:PublishDocumentationFile=false',
        '-p:PublishReferencesDocumentationFiles=false',
        "-p:Version=$Version",
        '--output', (Join-Path $PublishDir 'api')
    )
    if ($UncompressedApi) {
        $apiArgs += '-p:PublishReadyToRun=true'
    }
    else {
        $apiArgs += '-p:EnableCompressionInSingleFile=true'
    }
    Invoke-Checked 'dotnet' $apiArgs

    # 3. MCP server (mcp/Jmac.Mcp.exe, copied into the user data folder by the desktop app)
    Invoke-Checked 'dotnet' @(
        'publish', 'src/mcp/Jmac.Mcp/Jmac.Mcp.csproj',
        '--configuration', 'Release',
        '--runtime', 'win-x64',
        '--self-contained',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-p:DebugType=none',
        '-p:PublishDocumentationFile=false',
        '-p:PublishReferencesDocumentationFiles=false',
        "-p:Version=$Version",
        '--output', (Join-Path $PublishDir 'mcp')
    )

    # 4. Unpacked browser extension (local-edition flavour, copied into <data>/extension by the desktop app)
    # It carries the app's version: an open browser reloads the extension when the installed one is newer.
    $env:JMAC_VERSION = $Version
    try {
        Invoke-Checked 'pnpm' @('turbo', 'run', 'build:local', '--filter=@jmac/extension')
    }
    finally {
        Remove-Item Env:JMAC_VERSION -ErrorAction SilentlyContinue
    }

    $extensionOut = Join-Path $repoRoot 'apps\extension\.output\chrome-mv3-local-edition'
    $extensionDest = Join-Path $PublishDir 'extension'
    if (-not (Test-Path (Join-Path $extensionOut 'manifest.json'))) {
        throw "Local extension build did not produce manifest.json in $extensionOut"
    }
    Copy-Item $extensionOut $extensionDest -Recurse -Force

    # 5. The previous release next to the new one, so vpk also makes a delta package. Only from a GitHub
    #    repository's releases (a local feed folder already holds its packages); its first release has none, which is fine.
    $githubFeed = $effectiveUpdateUrl -match '^https://github\.com/[^/]+/[^/]+/?$'
    $hasPrevious = @(Get-ChildItem $OutputDir -Filter '*-full.nupkg' -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ne "JustMakeAwsomeCv-$Version-full.nupkg" }).Count -gt 0
    if (-not $SkipPack -and -not $NoDelta -and $githubFeed -and -not $hasPrevious) {
        Write-Host ">> dotnet vpk download github --repoUrl $effectiveUpdateUrl" -ForegroundColor Cyan
        # A failed download is only a warning: Windows PowerShell 5.1 must not stop the build on vpk's error output.
        $ErrorActionPreference = 'Continue'
        try {
            & dotnet vpk download github --repoUrl $effectiveUpdateUrl.TrimEnd('/') --channel win --outputDir $OutputDir 2>&1 |
                ForEach-Object { Write-Host $_.ToString() }
            $downloadExit = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = 'Stop'
        }

        if ($downloadExit -ne 0) {
            Write-Warning "No previous release could be downloaded from $effectiveUpdateUrl; this release has no delta package."
        }
    }

    if (-not $SkipPack) {
        $iconPath = Join-Path $PublishDir 'appicon.ico'
        $packArgs = @(
            'vpk', 'pack',
            '--packId', 'JustMakeAwsomeCv',
            '--packVersion', $Version,
            '--packDir', $PublishDir,
            '--mainExe', 'Jmac.Desktop.exe',
            '--packTitle', 'JustMakeAwsomeCv',
            '--packAuthors', 'JustMakeAwsomeCv',
            '--runtime', 'win-x64',
            '--channel', 'win',
            '--outputDir', $OutputDir
        )
        if (Test-Path $iconPath) {
            $packArgs += @('--icon', $iconPath)
        }
        Invoke-Checked 'dotnet' $packArgs
    }

    function Format-SizeMb([long]$bytes) {
        return ('{0:N2} MB' -f ($bytes / 1MB))
    }

    function Get-DirBytes([string]$path) {
        if (-not (Test-Path $path)) { return 0 }
        $sum = (Get-ChildItem $path -Recurse -File | Measure-Object -Property Length -Sum).Sum
        if ($null -eq $sum) { return 0 }
        return [long]$sum
    }

    Write-Host ''
    Write-Host "=== Release $Version sizes ===" -ForegroundColor Green
    Write-Host ("  publish/ (total): {0}" -f (Format-SizeMb (Get-DirBytes $PublishDir)))
    Write-Host ("  publish/api/:       {0}" -f (Format-SizeMb (Get-DirBytes (Join-Path $PublishDir 'api'))))
    Write-Host ("  publish/mcp/:       {0}" -f (Format-SizeMb (Get-DirBytes (Join-Path $PublishDir 'mcp'))))
    Write-Host ("  publish/extension/: {0}" -f (Format-SizeMb (Get-DirBytes (Join-Path $PublishDir 'extension'))))

    if (-not $SkipPack) {
        $files = @(
            'JustMakeAwsomeCv-win-Setup.exe',
            'JustMakeAwsomeCv-win-Portable.zip',
            "JustMakeAwsomeCv-$Version-full.nupkg",
            "JustMakeAwsomeCv-$Version-delta.nupkg"
        )
        foreach ($name in $files) {
            $fullPath = Join-Path $OutputDir $name
            if (Test-Path $fullPath) {
                $len = (Get-Item $fullPath).Length
                Write-Host ("  {0,-42} {1}" -f $name, (Format-SizeMb $len))
            }
        }
    }
}
finally {
    Pop-Location
    if ($null -ne $originalAppSettings) {
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($appSettingsPath, $originalAppSettings, $utf8NoBom)
    }
}
