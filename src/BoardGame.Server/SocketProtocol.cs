using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace BoardGame.Server;

public static class SocketProtocol
{
    public static async Task RunAsync(
        WebSocket socket,
        GuestIdentity guest,
        SocketHub hub,
        RoomService rooms,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        await hub.RegisterAsync(guest.PlayerId, socket);
        var connectedRoom = rooms.SetConnected(guest.PlayerId, true);
        if (connectedRoom is not null)
        {
            await hub.BroadcastRoomAsync(connectedRoom, ["player_reconnected"], cancellationToken);
        }

        await hub.SendAsync(guest.PlayerId, new
        {
            type = "connection.ready",
            serverTimeUtc = DateTimeOffset.UtcNow,
            webClientVersion = "20260807.1",
            payload = new { guest.PlayerId, guest.Name, guest.AvatarId }
        }, cancellationToken);

        var buffer = new byte[16 * 1024];
        try
        {
            while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                var message = await ReceiveTextAsync(socket, buffer, cancellationToken);
                if (message is null)
                {
                    break;
                }

                await HandleMessageAsync(message, guest, hub, rooms, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (WebSocketException exception)
        {
            logger.LogDebug(exception, "WebSocket closed for {PlayerId}", guest.PlayerId);
        }
        finally
        {
            hub.Unregister(guest.PlayerId, socket);
            if (!hub.IsConnected(guest.PlayerId))
            {
                var roomCode = rooms.SetConnected(guest.PlayerId, false);
                if (roomCode is not null)
                {
                    await hub.BroadcastRoomAsync(roomCode, ["player_disconnected"], CancellationToken.None);
                }
            }

            socket.Dispose();
        }
    }

    private static async Task HandleMessageAsync(
        string message,
        GuestIdentity guest,
        SocketHub hub,
        RoomService rooms,
        CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(message);
        }
        catch (JsonException)
        {
            await SendErrorAsync(hub, guest.PlayerId, null, "invalid_json", "消息格式无效。", cancellationToken);
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            var type = GetString(root, "type") ?? string.Empty;
            var requestId = GetString(root, "requestId");
            var payload = root.TryGetProperty("payload", out var payloadElement)
                ? payloadElement
                : default;

            if (type == "game.socialInteraction")
            {
                var interactionResult = rooms.SendSocialInteraction(
                    guest.PlayerId,
                    GetString(payload, "targetPlayerId"),
                    GetString(payload, "kind"));
                if (!interactionResult.Success)
                {
                    await SendErrorAsync(
                        hub,
                        guest.PlayerId,
                        requestId,
                        interactionResult.ErrorCode!,
                        interactionResult.Message!,
                        cancellationToken);
                    return;
                }

                await hub.SendAsync(guest.PlayerId, new
                {
                    type = "command.ack",
                    requestId
                }, cancellationToken);
                await hub.BroadcastRoomMessageAsync(
                    interactionResult.RoomCode!,
                    new
                    {
                        type = "game.socialInteraction",
                        payload = interactionResult.Interaction
                    },
                    cancellationToken);
                return;
            }

            ServiceResult? result = type switch
            {
                "room.create" => rooms.CreateRoom(guest, GetInt(payload, "maxPlayers") ?? 4),
                "room.join" => rooms.JoinRoom(guest, GetString(payload, "code")),
                "room.ready" => rooms.SetReady(guest.PlayerId, GetBool(payload, "ready") ?? false),
                "room.changeSeat" => rooms.ChangeSeat(guest.PlayerId, GetInt(payload, "seatIndex") ?? -1),
                "room.start" => rooms.StartMatch(guest.PlayerId),
                "room.rematch" => rooms.PrepareRematch(guest.PlayerId),
                "room.leave" => rooms.LeaveRoom(guest.PlayerId),
                "game.play" => rooms.PlayCard(
                    guest.PlayerId,
                    GetString(payload, "cardId"),
                    GetString(payload, "chosenColor"),
                    GetBool(payload, "declareUno") ?? false,
                    GetLong(payload, "expectedVersion")),
                "game.draw" => rooms.DrawCard(guest.PlayerId, GetLong(payload, "expectedVersion")),
                "game.pass" => rooms.PassAfterDraw(guest.PlayerId, GetLong(payload, "expectedVersion")),
                "game.challengeUno" => rooms.ChallengeUno(
                    guest.PlayerId,
                    GetString(payload, "targetPlayerId"),
                    GetLong(payload, "expectedVersion")),
                "game.requestEnd" => rooms.RequestEndMatch(
                    guest.PlayerId,
                    GetLong(payload, "expectedVersion")),
                "game.voteEnd" => rooms.VoteToEndMatch(
                    guest.PlayerId,
                    GetBool(payload, "approve") ?? false,
                    GetLong(payload, "expectedVersion")),
                "state.sync" => rooms.SyncPlayerState(guest.PlayerId),
                "ping" => ServiceResult.Ok(rooms.GetRoomCode(guest.PlayerId) ?? string.Empty),
                _ => ServiceResult.Fail("unknown_command", "未知命令。")
            };

            if (!result.Success)
            {
                await SendErrorAsync(
                    hub,
                    guest.PlayerId,
                    requestId,
                    result.ErrorCode!,
                    result.Message!,
                    cancellationToken);

                if (result.ErrorCode == "version_conflict")
                {
                    var currentRoom = rooms.GetRoomCode(guest.PlayerId);
                    if (currentRoom is not null)
                    {
                        await hub.BroadcastRoomAsync(currentRoom, cancellationToken: cancellationToken);
                    }
                }

                return;
            }

            await hub.SendAsync(guest.PlayerId, new
            {
                type = type == "ping" ? "pong" : "command.ack",
                requestId
            }, cancellationToken);

            if (!string.IsNullOrWhiteSpace(result.RoomCode))
            {
                var eventDistribution = GameEventVisibility.Split(result.Events);
                await hub.BroadcastRoomAsync(
                    result.RoomCode,
                    eventDistribution.PublicEvents,
                    cancellationToken,
                    eventDistribution.PrivateEvents);
            }
        }
    }

    private static async Task<string?> ReceiveTextAsync(
        WebSocket socket,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (socket.State == WebSocketState.CloseReceived)
                {
                    await socket.CloseOutputAsync(
                        result.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                        result.CloseStatusDescription,
                        cancellationToken);
                }
                return null;
            }

            if (result.MessageType != WebSocketMessageType.Text)
            {
                await socket.CloseAsync(
                    WebSocketCloseStatus.InvalidMessageType,
                    "Only text messages are accepted",
                    cancellationToken);
                return null;
            }

            stream.Write(buffer, 0, result.Count);
            if (stream.Length > 64 * 1024)
            {
                await socket.CloseAsync(
                    WebSocketCloseStatus.MessageTooBig,
                    "Message too large",
                    cancellationToken);
                return null;
            }
        } while (!result.EndOfMessage);

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static Task SendErrorAsync(
        SocketHub hub,
        string playerId,
        string? requestId,
        string code,
        string message,
        CancellationToken cancellationToken) => hub.SendAsync(playerId, new
        {
            type = "command.error",
            requestId,
            payload = new { code, message }
        }, cancellationToken);

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? GetBool(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static int? GetInt(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.TryGetInt32(out var parsed)
            ? parsed
            : null;

    private static long? GetLong(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.TryGetInt64(out var parsed)
            ? parsed
            : null;
}
