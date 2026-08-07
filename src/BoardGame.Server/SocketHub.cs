using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace BoardGame.Server;

public sealed class SocketHub
{
    private readonly ConcurrentDictionary<string, WebSocket> _connections = new();
    private readonly RoomService _rooms;
    private readonly ILogger<SocketHub> _logger;

    public SocketHub(RoomService rooms, ILogger<SocketHub> logger)
    {
        _rooms = rooms;
        _logger = logger;
    }

    public async Task RegisterAsync(string playerId, WebSocket socket)
    {
        WebSocket? oldSocket;
        while (true)
        {
            if (!_connections.TryGetValue(playerId, out oldSocket))
            {
                if (_connections.TryAdd(playerId, socket))
                {
                    return;
                }

                continue;
            }

            if (oldSocket == socket)
            {
                return;
            }

            if (_connections.TryUpdate(playerId, socket, oldSocket))
            {
                break;
            }
        }

        // The new socket must become authoritative before the old close handshake.
        // A browser refresh can abandon the old page before it acknowledges closure.
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            if (oldSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await oldSocket.CloseOutputAsync(
                    WebSocketCloseStatus.PolicyViolation,
                    "连接已被新的页面替代",
                    timeout.Token);
            }
        }
        catch (OperationCanceledException)
        {
            oldSocket.Abort();
        }
        catch (WebSocketException)
        {
            oldSocket.Abort();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Unregister(string playerId, WebSocket socket)
    {
        if (_connections.TryGetValue(playerId, out var current) && current == socket)
        {
            _connections.TryRemove(playerId, out _);
        }
    }

    public bool IsConnected(string playerId) =>
        _connections.TryGetValue(playerId, out var socket) && socket.State == WebSocketState.Open;

    public Task SendAsync(string playerId, object message, CancellationToken cancellationToken = default)
    {
        return _connections.TryGetValue(playerId, out var socket)
            ? SendSocketAsync(socket, message, cancellationToken)
            : Task.CompletedTask;
    }

    public async Task BroadcastRoomAsync(
        string roomCode,
        IReadOnlyList<string>? events = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? privateEvents = null)
    {
        foreach (var playerId in _rooms.GetPlayerIds(roomCode))
        {
            var view = _rooms.GetView(roomCode, playerId);
            if (view is not null)
            {
                var viewerEvents = events ?? [];
                if (privateEvents?.TryGetValue(playerId, out var personalEvents) == true)
                {
                    viewerEvents = viewerEvents
                        .Concat(personalEvents)
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
                }

                await SendAsync(playerId, new
                {
                    type = "room.snapshot",
                    serverTimeUtc = DateTimeOffset.UtcNow,
                    webClientVersion = "20260808.1",
                    payload = view,
                    events = viewerEvents
                }, cancellationToken);
            }
        }
    }

    public async Task BroadcastRoomMessageAsync(
        string roomCode,
        object message,
        CancellationToken cancellationToken = default)
    {
        foreach (var playerId in _rooms.GetPlayerIds(roomCode))
        {
            await SendAsync(playerId, message, cancellationToken);
        }
    }

    private async Task SendSocketAsync(WebSocket socket, object message, CancellationToken cancellationToken)
    {
        if (socket.State != WebSocketState.Open)
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, JsonDefaults.Options));
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
        }
        catch (WebSocketException exception)
        {
            _logger.LogDebug(exception, "WebSocket send failed");
        }
    }
}
