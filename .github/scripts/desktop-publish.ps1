<#
.SYNOPSIS
Publishes a Windows desktop release built by desktop-release.ps1 to the GitHub Releases of the public repository where the
installed apps read their updates (updateUrl in the desktop appsettings.json).

.DESCRIPTION
Creates the release "JustMakeAwsomeCv <version>" (tag v<version>) with the installer, the portable zip, the full and delta
packages and the update feed (releases.win.json). It uses the GitHub CLI signed in as the owner (gh auth login); no token
is stored or passed on the command line. It refuses a version that is already released, a build whose update address is
not that repository, and a folder without the files of that version. A version with a -suffix is published as a
pre-release, which the installed apps do not take as an update.

.EXAMPLE
powershell -File .github/scripts/desktop-publish.ps1 -Version 0.4.1 -NotesFile artifacts\releases\release-notes-0.4.1.md
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [string]$NotesFile,

    [string]$OutputDir,

    [string]$Repository
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') {
    throw "'$Version' is not a valid version (expected major.minor.patch, optionally -suffix)."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'artifacts\releases'
}

# The repository the app reads its updates from.
$settings = [System.IO.File]::ReadAllText((Join-Path $repoRoot 'src\desktop\Jmac.Desktop\appsettings.json')) | ConvertFrom-Json
if ($settings.updateUrl -notmatch '^https://github\.com/(?<repo>[^/]+/[^/]+?)/?$') {
    throw "updateUrl in appsettings.json is not a GitHub repository: '$($settings.updateUrl)'."
}

$updateRepository = $Matches['repo']
if ([string]::IsNullOrWhiteSpace($Repository)) {
    $Repository = $updateRepository
}
elseif ($Repository -ne $updateRepository) {
    throw "The apps read updates from '$updateRepository', not '$Repository'."
}

if (-not (Test-Path $NotesFile)) {
    throw "Release notes not found: $NotesFile"
}

# The files of this version, as desktop-release.ps1 wrote them.
$feedPath = Join-Path $OutputDir 'releases.win.json'
if (-not (Test-Path $feedPath)) {
    throw "No update feed in ${OutputDir}: build the release with desktop-release.ps1 first."
}

$feed = [System.IO.File]::ReadAllText($feedPath) | ConvertFrom-Json
$assets = @($feed.Assets | Where-Object { $_.Version -eq $Version })
if ($assets.Count -eq 0) {
    throw "The update feed in $OutputDir has no version $Version."
}

$files = @(
    (Join-Path $OutputDir 'JustMakeAwsomeCv-win-Setup.exe'),
    (Join-Path $OutputDir 'JustMakeAwsomeCv-win-Portable.zip'),
    $feedPath
) + @($assets | ForEach-Object { Join-Path $OutputDir $_.FileName })
foreach ($file in $files) {
    if (-not (Test-Path $file)) {
        throw "Missing release file: $file"
    }
}

# The packaged app must read updates from this repository (a build with -UpdateUrl pointing elsewhere is for testing).
$fullAssets = @($assets | Where-Object { $_.Type -eq 'Full' })
if ($fullAssets.Count -ne 1) {
    throw "The update feed in $OutputDir has $($fullAssets.Count) full packages of version $Version (expected 1)."
}

$fullPackage = Join-Path $OutputDir $fullAssets[0].FileName
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($fullPackage)
try {
    # appsettings.json is embedded in the app's assembly as plain UTF-8.
    $app = $zip.Entries | Where-Object { $_.FullName -eq 'lib/app/Jmac.Desktop.dll' } | Select-Object -First 1
    if ($null -eq $app) {
        throw "$fullPackage has no desktop app."
    }

    $reader = New-Object System.IO.StreamReader($app.Open())
    try {
        $content = $reader.ReadToEnd()
    }
    finally {
        $reader.Dispose()
    }
}
finally {
    $zip.Dispose()
}

# The whole JSON value, so that another repository whose name only starts with this one does not match.
if ($content -notmatch ('"updateUrl"\s*:\s*"https://github\.com/' + [regex]::Escape($Repository) + '/?"')) {
    throw "The app in $fullPackage does not read updates from https://github.com/$Repository (built with another -UpdateUrl?)."
}

# Runs gh with its error output as text: Windows PowerShell 5.1 would otherwise stop the script (ErrorActionPreference
# Stop) on the first line gh writes to stderr, before its exit code could be read.
function Invoke-Gh {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & gh @Arguments 2>&1 | ForEach-Object { $_.ToString() }
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = ($output -join "`n") }
    }
    finally {
        $ErrorActionPreference = $previous
    }
}

$existing = Invoke-Gh @('release', 'view', "v$Version", '--repo', $Repository)
if ($existing.ExitCode -eq 0) {
    throw "Release v$Version already exists in $Repository."
}

if ($existing.Output -notmatch 'release not found') {
    throw "Could not check whether v$Version is released in ${Repository}: $($existing.Output)"
}

$arguments = @('release', 'create', "v$Version", '--repo', $Repository, '--title', "JustMakeAwsomeCv $Version", '--notes-file', $NotesFile)
if ($Version.Contains('-')) {
    $arguments += '--prerelease'
}
else {
    $arguments += '--latest'
}

Write-Host ">> gh $($arguments -join ' ') <$($files.Count) files>" -ForegroundColor Cyan
$created = Invoke-Gh ($arguments + $files)
Write-Host $created.Output
if ($created.ExitCode -ne 0) {
    throw "Publishing v$Version to $Repository failed."
}

Write-Host "Published https://github.com/$Repository/releases/tag/v$Version" -ForegroundColor Green
