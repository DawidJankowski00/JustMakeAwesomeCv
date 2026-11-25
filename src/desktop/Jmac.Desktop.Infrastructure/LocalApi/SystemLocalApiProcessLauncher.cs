using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>
/// Launches the real local API executable (or <c>dotnet Jmac.Api.dll</c> in development/tests),
/// streams its stdout/stderr to the log file, and attaches it to a Windows Job Object so it cannot
/// outlive a killed desktop process.
/// </summary>
internal sealed class SystemLocalApiProcessLauncher : ILocalApiProcessLauncher
{
    private const long MaxLogBytes = 5 * 1024 * 1024;

    public ILocalApiProcess Start(LocalApiLaunchSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var logDirectory = Path.GetDirectoryName(spec.LogPath);
        if (!string.IsNullOrEmpty(logDirectory))
        {
            Directory.CreateDirectory(logDirectory);
        }

        RotateLogIfOversized(spec.LogPath);

        var isDll = spec.ExecutablePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var info = new ProcessStartInfo(isDll ? "dotnet" : spec.ExecutablePath)
        {
            WorkingDirectory = Path.GetDirectoryName(spec.ExecutablePath) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        if (isDll)
        {
            info.ArgumentList.Add(spec.ExecutablePath);
        }

        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Local";
        info.Environment["Local__DataDirectory"] = spec.DataDirectory;
        info.Environment["Local__Port"] = spec.Port.ToString(CultureInfo.InvariantCulture);
        if (spec.ExtraEnvironment is not null)
        {
            foreach (var (key, value) in spec.ExtraEnvironment)
            {
                info.Environment[key] = value;
            }
        }

        var logStream = new FileStream(spec.LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        var logWriter = new StreamWriter(logStream, Encoding.UTF8) { AutoFlush = true };
        var job = WindowsJobObject.TryCreate();

        var process = new Process
        {
            StartInfo = info,
            EnableRaisingEvents = true,
        };

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Could not start '{spec.ExecutablePath}'.");
            }

            if (OperatingSystem.IsWindows() && (job is null || !job.TryAssignProcess(process.Handle)))
            {
                logWriter.WriteLine($"{DateTimeOffset.UtcNow:O} [WARN] Could not assign the local API process (PID {process.Id}) to a Windows Job Object.");
            }

            return new SystemLocalApiProcess(process, logWriter, job);
        }
        catch
        {
            process.Dispose();
            job?.Dispose();
            logWriter.Dispose();
            throw;
        }
    }

    private static void RotateLogIfOversized(string logPath)
    {
        try
        {
            var info = new FileInfo(logPath);
            if (!info.Exists || info.Length < MaxLogBytes)
            {
                return;
            }

            var rotated = Path.Combine(
                Path.GetDirectoryName(logPath) ?? string.Empty,
                $"{Path.GetFileNameWithoutExtension(logPath)}.previous{Path.GetExtension(logPath)}");
            File.Move(logPath, rotated, overwrite: true);
        }
        catch (IOException)
        {
            // Log file may still be held by an exiting instance; keep appending.
        }
    }

    private sealed class SystemLocalApiProcess : ILocalApiProcess
    {
        private readonly Process _process;
        private readonly StreamWriter _logWriter;
        private readonly WindowsJobObject? _job;
        private readonly Lock _logLock = new();
        private int _disposed;

        public SystemLocalApiProcess(Process process, StreamWriter logWriter, WindowsJobObject? job)
        {
            _process = process;
            _logWriter = logWriter;
            _job = job;

            _process.Exited += OnProcessExited;
            _process.OutputDataReceived += OnOutputData;
            _process.ErrorDataReceived += OnErrorData;
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        public int Id => _process.Id;

        public bool HasExited
        {
            get
            {
                try
                {
                    return _process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public int ExitCode => _process.ExitCode;

        public event EventHandler? Exited;

        public Task WaitForExitAsync(CancellationToken cancellationToken) =>
            _process.WaitForExitAsync(cancellationToken);

        public void KillTree()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(3000);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
                // Process already exited.
            }
        }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return ValueTask.CompletedTask;
            }

            _process.Exited -= OnProcessExited;
            _process.OutputDataReceived -= OnOutputData;
            _process.ErrorDataReceived -= OnErrorData;
            _process.Dispose();
            _job?.Dispose();
            lock (_logLock)
            {
                _logWriter.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        private void OnProcessExited(object? sender, EventArgs args) => Exited?.Invoke(this, args);

        private void OnOutputData(object sender, DataReceivedEventArgs args) => WriteLine("OUT", args.Data);

        private void OnErrorData(object sender, DataReceivedEventArgs args) => WriteLine("ERR", args.Data);

        private void WriteLine(string stream, string? line)
        {
            if (line is null || Volatile.Read(ref _disposed) == 1)
            {
                return;
            }

            lock (_logLock)
            {
                if (Volatile.Read(ref _disposed) == 1)
                {
                    return;
                }

                try
                {
                    _logWriter.WriteLine($"{DateTimeOffset.UtcNow:O} [{stream}] {line}");
                }
                catch (ObjectDisposedException)
                {
                    // Closing.
                }
            }
        }
    }
}
