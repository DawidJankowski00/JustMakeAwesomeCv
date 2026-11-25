using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jmac.Api.Pdf;

/// <summary>A command of the browser's DevTools protocol failed, or the connection ended.</summary>
public sealed class DevToolsException(string message) : Exception(message);

/// <summary>
/// A minimal Chrome DevTools Protocol client over the browser's WebSocket: commands with an id and their answers,
/// and events handed to <see cref="EventReceived"/> (on the thread pool, so a handler may send commands itself).
/// </summary>
internal sealed class DevToolsConnection : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private Task _receiving = Task.CompletedTask;
    private int _nextId;
    private int _disposed;

    private DevToolsConnection()
    {
    }

    /// <summary>An event: the session it belongs to (null for the browser), its method and its parameters.</summary>
    public event Action<string?, string, JsonNode?>? EventReceived;

    public bool IsOpen => _socket.State == WebSocketState.Open;

    public static async Task<DevToolsConnection> ConnectAsync(Uri address, CancellationToken cancellationToken)
    {
        var connection = new DevToolsConnection();
        // A printed PDF arrives as one message of several megabytes.
        connection._socket.Options.KeepAliveInterval = TimeSpan.Zero;
        await connection._socket.ConnectAsync(address, cancellationToken);
        connection._receiving = Task.Run(connection.ReceiveAsync, CancellationToken.None);
        return connection;
    }

    public async Task<JsonNode?> SendAsync(string method, JsonObject? parameters, string? sessionId, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextId);
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        var message = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters ?? new JsonObject() };
        if (sessionId is not null)
        {
            message["sessionId"] = sessionId;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
            await _send.WaitAsync(cancellationToken);
            try
            {
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
            }
            finally
            {
                _send.Release();
            }

            return await answer.Task.WaitAsync(cancellationToken);
        }
        catch (WebSocketException failure)
        {
            throw new DevToolsException($"The browser connection failed: {failure.Message}");
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private async Task ReceiveAsync()
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        try
        {
            while (_socket.State == WebSocketState.Open)
            {
                var part = await _socket.ReceiveAsync(buffer, _closing.Token);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                await message.WriteAsync(buffer.AsMemory(0, part.Count), _closing.Token);
                if (!part.EndOfMessage)
                {
                    continue;
                }

                var node = JsonNode.Parse(message.GetBuffer().AsSpan(0, (int)message.Length));
                message.SetLength(0);
                Dispatch(node);
            }
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or JsonException)
        {
            // The connection ended; every waiting command fails below.
        }

        foreach (var waiting in _pending.Values)
        {
            waiting.TrySetException(new DevToolsException("The browser connection closed."));
        }
    }

    private void Dispatch(JsonNode? node)
    {
        if (node?["id"] is { } idNode && _pending.TryGetValue(idNode.GetValue<int>(), out var answer))
        {
            if (node["error"] is { } error)
            {
                answer.TrySetException(new DevToolsException(error["message"]?.GetValue<string>() ?? "DevTools error"));
            }
            else
            {
                answer.TrySetResult(node["result"]);
            }

            return;
        }

        if (node?["method"]?.GetValue<string>() is { } method)
        {
            var sessionId = node["sessionId"]?.GetValue<string>();
            var parameters = node["params"];
            ThreadPool.QueueUserWorkItem(_ => EventReceived?.Invoke(sessionId, method, parameters));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _closing.CancelAsync();
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
            }
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
        {
            // The browser is going away anyway.
        }

        await _receiving;
        _socket.Dispose();
        _send.Dispose();
        _closing.Dispose();
    }
}
