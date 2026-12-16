using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Jmac.Desktop.Core.Local;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>
/// One running app for a data folder (Windows). The first start owns a named pipe; a later start asks it there to show its
/// window and ends. Windows removes the pipe with its process, so an app that ended or crashed never blocks a new start.
/// </summary>
public sealed partial class SingleInstance : IDisposable
{
    private const string UpdaterArgumentPrefix = "--veloapp-";
    private const byte AskIfRunning = 1;
    private const byte AskToShow = 2;
    private const byte Refused = 0;
    private const byte Done = 1;

    /// <summary>How long a new start waits for an app that is still opening; one that says nothing for longer hangs.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>How long one attempt to connect takes before the new start looks again whether the other app has ended.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>How long the running app waits for each word of a new start, which may have been ended meanwhile.</summary>
    private static readonly TimeSpan TalkTimeout = TimeSpan.FromSeconds(2);

    private readonly NamedPipeServerStream? _pipe;
    private readonly CancellationTokenSource _ended = new();
    private readonly TaskCompletionSource<Func<Task<bool>>> _show = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _disposed;

    private SingleInstance(NamedPipeServerStream? pipe)
    {
        _pipe = pipe;
        if (pipe is not null)
        {
            var ended = _ended.Token;
            _ = Task.Run(() => ListenAsync(pipe, ended), CancellationToken.None);
        }
    }

    /// <summary>False when another app has the folder but does not answer: this one runs, and later starts cannot find it.</summary>
    public bool IsListening => _pipe is not null;

    /// <summary>
    /// Whether a start with these arguments opens the app's window at all: the installer and the updater start the program
    /// with their own arguments. An address any web page can open is never taken for one of them.
    /// </summary>
    public static bool Applies(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.Any(WebAppLink.IsLink)
            || !arguments.Any(argument => argument.StartsWith(UpdaterArgumentPrefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Null when the app already runs with this data folder: it has shown its window (unless <paramref name="minimized"/>)
    /// and this start ends. Otherwise this start goes on, and keeps the result until it ends.
    /// </summary>
    public static Task<SingleInstance?> StartAsync(string dataDirectory, bool minimized, CancellationToken cancellationToken = default) =>
        StartAsync(dataDirectory, minimized, Patience, AllowForeground, cancellationToken);

    internal static async Task<SingleInstance?> StartAsync(
        string dataDirectory,
        bool minimized,
        TimeSpan patience,
        Action<int> allowForeground,
        CancellationToken cancellationToken)
    {
        var name = PipeName(dataDirectory);
        var waited = Stopwatch.StartNew();
        while (true)
        {
            if (TryOwn(name) is { } pipe)
            {
                return new SingleInstance(pipe);
            }

            var left = patience - waited.Elapsed;
            if (left <= TimeSpan.Zero)
            {
                return new SingleInstance(null);
            }

            try
            {
                if (await AskAsync(name, minimized ? AskIfRunning : AskToShow, left, allowForeground, cancellationToken))
                {
                    return null;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // It runs with other rights (as an administrator): it cannot be asked, however long this start waits.
                return new SingleInstance(null);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
    }

    /// <summary>
    /// From now on the window can be shown; starts that came while the app was opening are answered now.
    /// <paramref name="show"/> answers false when there is no window any more.
    /// </summary>
    public void ShowWith(Func<Task<bool>> show)
    {
        ArgumentNullException.ThrowIfNull(show);
        _show.TrySetResult(show);
    }

    /// <summary>The app is ending: the next start opens its own window.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ended.Cancel();
        _pipe?.Dispose();
        _ended.Dispose();
    }

    /// <summary>The folder however it is written; a hash, because the names of pipes can be listed by every user.</summary>
    internal static string PipeName(string dataDirectory)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)).ToUpperInvariant();
        return "JustMakeAwsomeCv-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..32];
    }

    private static NamedPipeServerStream? TryOwn(string name)
    {
        try
        {
            // Only one start can create the first instance of the pipe, also when two come at the same moment.
            return new NamedPipeServerStream(
                name,
                PipeDirection.InOut,
                maxNumberOfServerInstances: 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static async Task<bool> AskAsync(string name, byte question, TimeSpan patience, Action<int> allowForeground, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(patience);
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(patience < ConnectTimeout ? patience : ConnectTimeout, limit.Token);
            var processId = new byte[sizeof(int)];
            await pipe.ReadExactlyAsync(processId, limit.Token);

            // The user started this program, so only it may pass the right to come to the front on to the running one.
            allowForeground(BinaryPrimitives.ReadInt32LittleEndian(processId));
            await pipe.WriteAsync(new[] { question }, limit.Token);
            var answer = new byte[1];
            await pipe.ReadExactlyAsync(answer, limit.Token);
            return answer[0] == Done;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException)
        {
            // Busy with another start, or just ended.
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task ListenAsync(NamedPipeServerStream pipe, CancellationToken ended)
    {
        while (!ended.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(ended);
                await AnswerAsync(pipe, ended);
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // That start is gone or silent; the next one is answered.
            }

            try
            {
                // The same pipe is used again: closing it would let another start own the folder.
                pipe.Disconnect();
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException)
            {
                // Nobody was connected, or the app is ending.
            }
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe, CancellationToken ended)
    {
        var processId = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(processId, Environment.ProcessId);
        var word = new byte[1];
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ended))
        {
            limit.CancelAfter(TalkTimeout);
            await pipe.WriteAsync(processId, limit.Token);
            await pipe.ReadExactlyAsync(word, limit.Token);
        }

        // Waits as long as the app is opening; a start that gives up before does not stop the window from showing.
        word[0] = word[0] == AskIfRunning || await ShowAsync(ended) ? Done : Refused;

        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ended))
        {
            limit.CancelAfter(TalkTimeout);
            await pipe.WriteAsync(word, limit.Token);

            // The answer is lost when the pipe is disconnected before it was read: the other side closes first.
            _ = await pipe.ReadAsync(word, limit.Token);
        }
    }

    private async Task<bool> ShowAsync(CancellationToken ended)
    {
        var show = await _show.Task.WaitAsync(ended);
        try
        {
            return await show().WaitAsync(ended);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or OperationCanceledException))
        {
            return false;
        }
    }

    private static void AllowForeground(int processId)
    {
        if (OperatingSystem.IsWindows())
        {
            // Without it the window only blinks in the taskbar; nothing else depends on the answer.
            _ = AllowSetForegroundWindow((uint)processId);
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
