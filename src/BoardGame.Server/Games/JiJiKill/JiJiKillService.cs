using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using BoardGame.Common;
using BoardGame.Games.JiJiKill;

namespace BoardGame.Server.Games.JiJiKill;

public sealed class JiJiKillService
{
    private const int MaxMessageBytes = 32 * 1024;
    private const int CharacterSelectionSeconds = 60;
    private const int TurnSeconds = 90;
    private const int ResponseSeconds = 30;

    private readonly Dictionary<string, JiJiKillRoom> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WebSocket> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _disconnectTimers = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly RoomCodeRegistry _roomCodes;
    private readonly ILogger<JiJiKillService> _logger;

    public JiJiKillService(RoomCodeRegistry roomCodes, ILogger<JiJiKillService> logger)
    {
        _roomCodes = roomCodes;
        _logger = logger;
        _roomCodes.ReleaseAll(GameTypeIds.JiJiKill);
    }

    public async Task RunSocketAsync(
        WebSocket socket,
        GuestIdentity identity,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_connections.TryGetValue(identity.PlayerId, out var replaced) && replaced != socket)
                _ = CloseReplacedSocketAsync(replaced);
            _connections[identity.PlayerId] = socket;
            CancelDisconnectTimerUnsafe(identity.PlayerId);

            var existingRoom = FindRoomByPlayerUnsafe(identity.PlayerId);
            if (existingRoom?.Players.TryGetValue(identity.PlayerId, out var existingPlayer) == true)
            {
                existingPlayer.Connected = true;
                existingPlayer.Name = identity.Name;
                existingPlayer.AvatarId = identity.AvatarId;
                existingRoom.UpdatedUtc = DateTimeOffset.UtcNow;
            }
        }
        finally
        {
            _gate.Release();
        }

        await SendAsync(socket, "hello", new
        {
            playerId = identity.PlayerId,
            config = ClientConfiguration()
        }, cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var existingRoom = FindRoomByPlayerUnsafe(identity.PlayerId);
            if (existingRoom is not null)
            {
                await SendAsync(socket, "room_joined", new { roomCode = existingRoom.Code }, cancellationToken);
                await BroadcastStateUnsafeAsync(existingRoom, $"{identity.Name}已重新连接");
            }
        }
        finally
        {
            _gate.Release();
        }

        var buffer = new byte[MaxMessageBytes];
        try
        {
            while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                var text = await ReceiveTextAsync(socket, buffer, cancellationToken);
                if (text is null) break;
                await HandleMessageAsync(socket, identity, text, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (WebSocketException exception)
        {
            _logger.LogDebug(exception, "JiJi Kill socket closed for {PlayerId}", identity.PlayerId);
        }
        finally
        {
            await DisconnectAsync(socket, identity.PlayerId);
        }
    }

    public async Task<string?> UpdateIdentityAsync(GuestIdentity identity)
    {
        await _gate.WaitAsync();
        try
        {
            var room = FindRoomByPlayerUnsafe(identity.PlayerId);
            if (room is null || !room.Players.TryGetValue(identity.PlayerId, out var player)) return null;
            player.Name = identity.Name;
            player.AvatarId = identity.AvatarId;
            if (room.Game?.FindPlayer(identity.PlayerId) is { } gamePlayer)
                gamePlayer.Name = identity.Name;
            room.UpdatedUtc = DateTimeOffset.UtcNow;
            await BroadcastStateUnsafeAsync(room);
            return room.Code;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task HandleMessageAsync(
        WebSocket socket,
        GuestIdentity identity,
        string text,
        CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            await SendErrorAsync(socket, "message_invalid", "消息格式无效。", cancellationToken);
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            var type = GetString(root, "type");
            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (!_connections.TryGetValue(identity.PlayerId, out var current) || current != socket) return;
                switch (type)
                {
                    case "ping":
                        await SendAsync(socket, "pong", new { }, cancellationToken);
                        return;
                    case "create_room":
                        await CreateRoomUnsafeAsync(socket, identity, GetInt(root, "maxPlayers", 8), cancellationToken);
                        return;
                    case "join_room":
                        await JoinRoomUnsafeAsync(socket, identity, GetString(root, "roomCode"), cancellationToken);
                        return;
                    case "exit_room":
                        await ExitRoomUnsafeAsync(socket, identity.PlayerId, cancellationToken);
                        return;
                }

                var room = FindRoomByPlayerUnsafe(identity.PlayerId);
                if (room is null || !room.Players.TryGetValue(identity.PlayerId, out var roomPlayer))
                {
                    await SendErrorAsync(socket, "not_in_room", "你当前不在吉吉杀房间中。", cancellationToken);
                    return;
                }

                switch (type)
                {
                    case "set_ready":
                        await SetReadyUnsafeAsync(socket, room, roomPlayer, GetBoolean(root, "ready"), cancellationToken);
                        break;
                    case "start_game":
                        await StartGameUnsafeAsync(socket, room, roomPlayer, cancellationToken);
                        break;
                    case "request_end_game":
                        await RequestEndGameUnsafeAsync(socket, room, roomPlayer, cancellationToken);
                        break;
                    case "vote_end_game":
                        await VoteEndGameUnsafeAsync(socket, room, roomPlayer, GetBoolean(root, "approve"), cancellationToken);
                        break;
                    default:
                        await HandleGameCommandUnsafeAsync(socket, room, roomPlayer, type, root, cancellationToken);
                        break;
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private async Task CreateRoomUnsafeAsync(
        WebSocket socket,
        GuestIdentity identity,
        int maxPlayers,
        CancellationToken cancellationToken)
    {
        if (FindRoomByPlayerUnsafe(identity.PlayerId) is not null)
        {
            await SendErrorAsync(socket, "already_in_room", "请先退出当前房间。", cancellationToken);
            return;
        }
        if (maxPlayers is < JiJiKillCatalog.MinIdentityPlayers or > JiJiKillCatalog.MaxIdentityPlayers)
        {
            await SendErrorAsync(socket, "max_players_invalid", "房间人数必须为4至8人。", cancellationToken);
            return;
        }

        var code = _roomCodes.Allocate(GameTypeIds.JiJiKill);
        var room = new JiJiKillRoom
        {
            Code = code,
            HostPlayerId = identity.PlayerId,
            MaxPlayers = maxPlayers
        };
        room.Players.Add(identity.PlayerId, NewRoomPlayer(identity, 0));
        _rooms.Add(code, room);
        await SendAsync(socket, "room_created", new { roomCode = code }, cancellationToken);
        await BroadcastStateUnsafeAsync(room, "房间已创建");
    }

    private async Task JoinRoomUnsafeAsync(
        WebSocket socket,
        GuestIdentity identity,
        string rawCode,
        CancellationToken cancellationToken)
    {
        var code = rawCode.Trim().ToUpperInvariant();
        var existing = FindRoomByPlayerUnsafe(identity.PlayerId);
        if (existing is not null)
        {
            if (string.Equals(existing.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                existing.Players[identity.PlayerId].Connected = true;
                await SendAsync(socket, "room_joined", new { roomCode = existing.Code }, cancellationToken);
                await BroadcastStateUnsafeAsync(existing);
            }
            else
            {
                await SendErrorAsync(socket, "already_in_room", "请先退出当前房间。", cancellationToken);
            }
            return;
        }
        if (!_rooms.TryGetValue(code, out var room))
        {
            await SendErrorAsync(socket, "room_not_found", "没有找到这个吉吉杀房间。", cancellationToken);
            return;
        }
        if (room.Status != "lobby")
        {
            await SendErrorAsync(socket, "game_already_started", "牌局已经开始，不能中途加入。", cancellationToken);
            return;
        }
        if (room.Players.Count >= room.MaxPlayers)
        {
            await SendErrorAsync(socket, "room_full", "房间已经满员。", cancellationToken);
            return;
        }

        var seatIndex = Enumerable.Range(0, room.MaxPlayers)
            .First(index => room.Players.Values.All(player => player.SeatIndex != index));
        room.Players.Add(identity.PlayerId, NewRoomPlayer(identity, seatIndex));
        room.UpdatedUtc = DateTimeOffset.UtcNow;
        await SendAsync(socket, "room_joined", new { roomCode = room.Code }, cancellationToken);
        await BroadcastStateUnsafeAsync(room, $"{identity.Name}加入房间");
    }

    private async Task ExitRoomUnsafeAsync(
        WebSocket socket,
        string playerId,
        CancellationToken cancellationToken)
    {
        var room = FindRoomByPlayerUnsafe(playerId);
        if (room is null)
        {
            await SendAsync(socket, "room_exited", new { }, cancellationToken);
            return;
        }
        if (room.Status == "playing")
        {
            await SendErrorAsync(socket, "cannot_exit_playing", "对局中不能退出，请发起结束投票。", cancellationToken);
            return;
        }
        var name = room.Players[playerId].Name;
        RemovePlayerUnsafe(room, playerId);
        await SendAsync(socket, "room_exited", new { }, cancellationToken);
        if (_rooms.ContainsKey(room.Code)) await BroadcastStateUnsafeAsync(room, $"{name}退出房间");
    }

    private async Task SetReadyUnsafeAsync(
        WebSocket socket,
        JiJiKillRoom room,
        JiJiKillRoomPlayer player,
        bool ready,
        CancellationToken cancellationToken)
    {
        if (room.Status == "playing")
        {
            await SendErrorAsync(socket, "ready_not_allowed", "对局进行中不能修改准备状态。", cancellationToken);
            return;
        }
        player.Ready = ready;
        room.UpdatedUtc = DateTimeOffset.UtcNow;
        await BroadcastStateUnsafeAsync(room);
    }

    private async Task StartGameUnsafeAsync(
        WebSocket socket,
        JiJiKillRoom room,
        JiJiKillRoomPlayer player,
        CancellationToken cancellationToken)
    {
        if (room.HostPlayerId != player.Id)
        {
            await SendErrorAsync(socket, "host_only", "只有房主可以开始游戏。", cancellationToken);
            return;
        }
        var orderedPlayers = room.Players.Values.OrderBy(candidate => candidate.SeatIndex).ToList();
        if (orderedPlayers.Count is < JiJiKillCatalog.MinIdentityPlayers or > JiJiKillCatalog.MaxIdentityPlayers)
        {
            await SendErrorAsync(socket, "player_count_invalid", "身份局需要4至8名玩家。", cancellationToken);
            return;
        }
        if (orderedPlayers.Any(candidate => !candidate.Connected || !candidate.Ready))
        {
            await SendErrorAsync(socket, "players_not_ready", "所有玩家在线并准备后才能开始。", cancellationToken);
            return;
        }

        room.Game = JiJiKillGame.Create(
            $"jiji-{Guid.NewGuid():N}",
            orderedPlayers.Select(candidate => (candidate.Id, candidate.Name)).ToList(),
            new Random(Random.Shared.Next()));
        room.Status = "playing";
        room.EndedByVote = false;
        room.EndVote = null;
        foreach (var candidate in orderedPlayers) candidate.Ready = false;
        room.UpdatedUtc = DateTimeOffset.UtcNow;
        ScheduleActionDeadlineUnsafe(room);
        await BroadcastStateUnsafeAsync(room, "身份已分配，请选择角色");
    }

    private async Task HandleGameCommandUnsafeAsync(
        WebSocket socket,
        JiJiKillRoom room,
        JiJiKillRoomPlayer roomPlayer,
        string type,
        JsonElement root,
        CancellationToken cancellationToken)
    {
        if (room.Status != "playing" || room.Game is null)
        {
            await SendErrorAsync(socket, "game_not_playing", "当前没有进行中的牌局。", cancellationToken);
            return;
        }
        var expectedVersion = GetLong(root, "expectedVersion", -1);
        if (expectedVersion >= 0 && expectedVersion != room.Game.Version)
        {
            await SendErrorAsync(socket, "state_outdated", "牌局状态已更新，请按最新画面操作。", cancellationToken);
            await SendStateToPlayerUnsafeAsync(room, roomPlayer.Id);
            return;
        }

        SchoolActionResult result = type switch
        {
            "select_character" => room.Game.SelectCharacter(roomPlayer.Id, GetString(root, "characterId")),
            "play_card" => room.Game.PlayCard(
                roomPlayer.Id,
                GetString(root, "cardId"),
                GetStringArray(root, "targetPlayerIds", 3),
                GetStringArray(root, "paymentCardIds", 8),
                GetNullableString(root, "option")),
            "respond" => room.Game.Respond(
                roomPlayer.Id,
                GetStringArray(root, "cardIds", 12),
                GetNullableString(root, "option"),
                GetNullableString(root, "targetPlayerId")),
            "end_action" => room.Game.EndActionPhase(roomPlayer.Id),
            "discard_cards" => room.Game.DiscardCards(roomPlayer.Id, GetStringArray(root, "cardIds", 20)),
            "activate_skill" => room.Game.ActivateSkill(
                roomPlayer.Id,
                GetString(root, "skillId"),
                GetStringArray(root, "targetPlayerIds", 3),
                GetStringArray(root, "cardIds", 20),
                GetNullableString(root, "option")),
            "study_overnight" => room.Game.StudyOvernight(roomPlayer.Id),
            "store_school_bus" => room.Game.StoreOnSchoolBus(roomPlayer.Id, GetString(root, "cardId")),
            _ => SchoolActionResult.Fail("command_unknown", "未知的吉吉杀指令。")
        };

        if (!result.Success)
        {
            await SendErrorAsync(socket, result.ErrorCode ?? "action_rejected", result.Message ?? "操作被拒绝。", cancellationToken);
            return;
        }
        room.UpdatedUtc = DateTimeOffset.UtcNow;
        if (room.Game.Phase == SchoolPhase.Finished)
        {
            room.Status = "finished";
            foreach (var candidate in room.Players.Values) candidate.Ready = false;
        }
        ScheduleActionDeadlineUnsafe(room);
        await BroadcastStateUnsafeAsync(room);
    }

    private async Task RequestEndGameUnsafeAsync(
        WebSocket socket,
        JiJiKillRoom room,
        JiJiKillRoomPlayer player,
        CancellationToken cancellationToken)
    {
        if (room.Status != "playing")
        {
            await SendErrorAsync(socket, "end_vote_not_allowed", "当前不能发起结束投票。", cancellationToken);
            return;
        }
        if (room.EndVote is not null && room.EndVote.DeadlineUtc > DateTimeOffset.UtcNow)
        {
            await SendErrorAsync(socket, "end_vote_active", "已有一个结束投票正在进行。", cancellationToken);
            return;
        }
        var vote = new JiJiKillEndVote
        {
            InitiatorPlayerId = player.Id,
            DeadlineUtc = DateTimeOffset.UtcNow.AddSeconds(RealtimePolicy.EndVoteSeconds)
        };
        vote.ApprovedPlayerIds.Add(player.Id);
        room.EndVote = vote;
        await BroadcastStateUnsafeAsync(room, $"{player.Name}发起了结束投票");
        _ = ExpireEndVoteAsync(room.Code, vote);
        await CompleteEndVoteIfApprovedUnsafeAsync(room);
    }

    private async Task VoteEndGameUnsafeAsync(
        WebSocket socket,
        JiJiKillRoom room,
        JiJiKillRoomPlayer player,
        bool approve,
        CancellationToken cancellationToken)
    {
        if (room.EndVote is null || room.EndVote.DeadlineUtc <= DateTimeOffset.UtcNow)
        {
            room.EndVote = null;
            await SendErrorAsync(socket, "end_vote_missing", "当前没有进行中的结束投票。", cancellationToken);
            return;
        }
        if (!approve)
        {
            room.EndVote = null;
            await BroadcastStateUnsafeAsync(room, $"{player.Name}拒绝了结束投票");
            return;
        }
        room.EndVote.ApprovedPlayerIds.Add(player.Id);
        if (!await CompleteEndVoteIfApprovedUnsafeAsync(room))
            await BroadcastStateUnsafeAsync(room);
    }

    private async Task<bool> CompleteEndVoteIfApprovedUnsafeAsync(JiJiKillRoom room)
    {
        if (room.EndVote is null) return false;
        var required = room.Players.Values.Where(player => player.Connected).Select(player => player.Id).ToArray();
        if (!RealtimePolicy.HasUnanimousApproval(required, room.EndVote.ApprovedPlayerIds)) return false;
        room.EndVote = null;
        room.Status = "finished";
        room.EndedByVote = true;
        foreach (var player in room.Players.Values) player.Ready = false;
        CancelActionDeadlineUnsafe(room);
        await BroadcastStateUnsafeAsync(room, "在线玩家一致同意，牌局已提前结束");
        return true;
    }

    private async Task ExpireEndVoteAsync(string roomCode, JiJiKillEndVote vote)
    {
        try
        {
            var delay = vote.DeadlineUtc - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            await _gate.WaitAsync();
            try
            {
                if (_rooms.TryGetValue(roomCode, out var room) && room.EndVote == vote)
                {
                    room.EndVote = null;
                    await BroadcastStateUnsafeAsync(room, "结束投票已超时，牌局继续");
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to expire JiJi Kill end vote in {RoomCode}", roomCode);
        }
    }

    private void ScheduleActionDeadlineUnsafe(JiJiKillRoom room)
    {
        CancelActionDeadlineUnsafe(room);
        if (room.Status != "playing" || room.Game is null) return;
        var seconds = room.Game.Phase == SchoolPhase.CharacterSelection
            ? CharacterSelectionSeconds
            : room.Game.Prompt is not null
                ? ResponseSeconds
                : TurnSeconds;
        room.ActionDeadlineUtc = DateTimeOffset.UtcNow.AddSeconds(seconds);
        room.DeadlineVersion++;
        var deadlineVersion = room.DeadlineVersion;
        var cancellation = new CancellationTokenSource();
        room.DeadlineCancellation = cancellation;
        _ = HandleActionDeadlineAsync(room.Code, deadlineVersion, seconds, cancellation.Token);
    }

    private async Task HandleActionDeadlineAsync(
        string roomCode,
        long deadlineVersion,
        int seconds,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken);
            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (!_rooms.TryGetValue(roomCode, out var room) || room.Status != "playing" ||
                    room.DeadlineVersion != deadlineVersion || room.Game is null) return;
                AutoAdvanceUnsafe(room);
                if (room.Game.Phase == SchoolPhase.Finished)
                {
                    room.Status = "finished";
                    foreach (var player in room.Players.Values) player.Ready = false;
                }
                ScheduleActionDeadlineUnsafe(room);
                await BroadcastStateUnsafeAsync(room, "操作超时，服务器已自动处理");
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to auto-advance JiJi Kill room {RoomCode}", roomCode);
        }
    }

    private static void AutoAdvanceUnsafe(JiJiKillRoom room)
    {
        var game = room.Game!;
        if (game.Phase == SchoolPhase.CharacterSelection)
        {
            foreach (var player in game.Players.Where(player => player.CharacterId is null))
                game.SelectCharacter(player.PlayerId, player.CharacterOptions[0]);
            return;
        }
        var prompt = game.Prompt;
        if (prompt is not null)
        {
            switch (prompt.Kind)
            {
                case SchoolPromptKind.DrawChoice:
                    game.Respond(prompt.PlayerId, option: "normal");
                    break;
                case SchoolPromptKind.Attendance:
                case SchoolPromptKind.DuelAttendance:
                case SchoolPromptKind.DyingRescue:
                case SchoolPromptKind.HomeworkChoice:
                case SchoolPromptKind.RollCallAfterAttendance:
                case SchoolPromptKind.ConfiscateChoice:
                case SchoolPromptKind.ComboChoice:
                    game.Respond(prompt.PlayerId, option: "pass");
                    break;
                case SchoolPromptKind.CheatSheetChoice:
                    game.Respond(prompt.PlayerId, option: "draw");
                    break;
                case SchoolPromptKind.OpenBookPick:
                case SchoolPromptKind.PaperExchange:
                    game.Respond(prompt.PlayerId, [prompt.CandidateCardIds![0]]);
                    break;
                case SchoolPromptKind.Discard:
                    var cards = prompt.CandidateCardIds!.Take(prompt.RequiredCount).ToArray();
                    var response = game.Respond(prompt.PlayerId, cards);
                    if (!response.Success) game.DiscardCards(prompt.PlayerId, cards);
                    break;
            }
            return;
        }
        if (game.Phase == SchoolPhase.Action)
            game.EndActionPhase(game.CurrentPlayerId);
    }

    private void CancelActionDeadlineUnsafe(JiJiKillRoom room)
    {
        room.DeadlineCancellation?.Cancel();
        room.DeadlineCancellation?.Dispose();
        room.DeadlineCancellation = null;
        room.ActionDeadlineUtc = null;
    }

    private async Task DisconnectAsync(WebSocket socket, string playerId)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_connections.TryGetValue(playerId, out var current) || current != socket) return;
            _connections.Remove(playerId);
            var room = FindRoomByPlayerUnsafe(playerId);
            if (room?.Players.TryGetValue(playerId, out var player) == true)
            {
                player.Connected = false;
                await BroadcastStateUnsafeAsync(room, $"{player.Name}已断开连接");
                StartDisconnectTimerUnsafe(playerId);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void StartDisconnectTimerUnsafe(string playerId)
    {
        CancelDisconnectTimerUnsafe(playerId);
        var cancellation = new CancellationTokenSource();
        _disconnectTimers[playerId] = cancellation;
        _ = RemoveDisconnectedPlayerAfterGraceAsync(playerId, cancellation);
    }

    private async Task RemoveDisconnectedPlayerAfterGraceAsync(
        string playerId,
        CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(RealtimePolicy.ReconnectGraceSeconds), cancellation.Token);
            await _gate.WaitAsync(cancellation.Token);
            try
            {
                if (_connections.ContainsKey(playerId) ||
                    !_disconnectTimers.TryGetValue(playerId, out var current) || current != cancellation) return;
                _disconnectTimers.Remove(playerId);
                var room = FindRoomByPlayerUnsafe(playerId);
                if (room is null || room.Status == "playing") return;
                var name = room.Players[playerId].Name;
                RemovePlayerUnsafe(room, playerId);
                if (_rooms.ContainsKey(room.Code)) await BroadcastStateUnsafeAsync(room, $"{name}因长时间离线离开房间");
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    private void CancelDisconnectTimerUnsafe(string playerId)
    {
        if (!_disconnectTimers.Remove(playerId, out var cancellation)) return;
        cancellation.Cancel();
        cancellation.Dispose();
    }

    private void RemovePlayerUnsafe(JiJiKillRoom room, string playerId)
    {
        CancelDisconnectTimerUnsafe(playerId);
        room.Players.Remove(playerId);
        if (room.Players.Count == 0)
        {
            CancelActionDeadlineUnsafe(room);
            _rooms.Remove(room.Code);
            _roomCodes.Release(room.Code, GameTypeIds.JiJiKill);
            return;
        }
        if (room.HostPlayerId == playerId)
            room.HostPlayerId = room.Players.Values.OrderBy(player => player.SeatIndex).First().Id;
        var ordered = room.Players.Values.OrderBy(player => player.SeatIndex).ToList();
        for (var index = 0; index < ordered.Count; index++) ordered[index].SeatIndex = index;
        room.UpdatedUtc = DateTimeOffset.UtcNow;
    }

    private async Task BroadcastStateUnsafeAsync(JiJiKillRoom room, string? notice = null)
    {
        foreach (var player in room.Players.Values)
        {
            if (_connections.TryGetValue(player.Id, out var socket))
                await SendAsync(socket, "state", new { state = StateView(room, player.Id), notice }, CancellationToken.None);
        }
    }

    private async Task SendStateToPlayerUnsafeAsync(JiJiKillRoom room, string playerId)
    {
        if (_connections.TryGetValue(playerId, out var socket))
            await SendAsync(socket, "state", new { state = StateView(room, playerId) }, CancellationToken.None);
    }

    private static object StateView(JiJiKillRoom room, string viewerPlayerId)
    {
        var game = room.Game;
        return new
        {
            room = new
            {
                code = room.Code,
                status = room.Status,
                maxPlayers = room.MaxPlayers,
                hostPlayerId = room.HostPlayerId,
                myPlayerId = viewerPlayerId,
                canStart = CanStart(room),
                createdUtc = room.CreatedUtc,
                updatedUtc = room.UpdatedUtc,
                players = room.Players.Values.OrderBy(player => player.SeatIndex).Select(player => new
                {
                    playerId = player.Id,
                    player.Name,
                    player.AvatarId,
                    player.Ready,
                    player.Connected,
                    player.SeatIndex,
                    isHost = player.Id == room.HostPlayerId
                })
            },
            game = game is null ? null : GameView(room, game, viewerPlayerId)
        };
    }

    private static object GameView(JiJiKillRoom room, JiJiKillGame game, string viewerPlayerId)
    {
        var viewer = game.FindPlayer(viewerPlayerId);
        var prompt = game.Prompt;
        return new
        {
            game.MatchId,
            game.Version,
            phase = EnumName(game.Phase),
            game.CurrentPlayerId,
            game.Week,
            game.Semester,
            drawPileCount = game.DrawPile.Count,
            discardPileCount = game.DiscardPile.Count,
            actionDeadlineUtc = room.ActionDeadlineUtc,
            endedByVote = room.EndedByVote,
            attendanceDisabled = game.AttendanceDisabledThisTurn,
            prompt = prompt is null ? null : new
            {
                kind = EnumName(prompt.Kind),
                prompt.PlayerId,
                prompt.Message,
                prompt.SourcePlayerId,
                prompt.TargetPlayerId,
                prompt.SourceCardId,
                prompt.RequiredCount,
                candidateCardIds = prompt.PlayerId == viewerPlayerId ? prompt.CandidateCardIds : null,
                candidatePlayerIds = prompt.PlayerId == viewerPlayerId ? prompt.CandidatePlayerIds : null
            },
            endVote = room.EndVote is null ? null : new
            {
                room.EndVote.InitiatorPlayerId,
                room.EndVote.DeadlineUtc,
                approvedPlayerIds = room.EndVote.ApprovedPlayerIds.Order().ToArray()
            },
            winner = game.Winner,
            openBookPool = game.OpenBookPool.Select(CardView),
            players = game.Players.OrderBy(player => player.SeatIndex).Select(player => PlayerGameView(player, viewerPlayerId)),
            myRole = viewer is null ? null : EnumName(viewer.Role),
            myCharacterOptions = viewer?.CharacterOptions
                .Select(id => JiJiKillCatalog.CharacterById[id])
                .Select(CharacterView),
            myHand = viewer?.Hand.Select(CardView) ?? [],
            recentLog = game.Log.TakeLast(40).ToArray()
        };
    }

    private static object PlayerGameView(SchoolPlayer player, string viewerPlayerId)
    {
        var roleVisible = player.PlayerId == viewerPlayerId || player.RoleRevealed;
        return new
        {
            player.PlayerId,
            player.Name,
            player.SeatIndex,
            player.Alive,
            player.Gpa,
            player.MaxGpa,
            handCount = player.Hand.Count,
            role = roleVisible ? EnumName(player.Role) : null,
            roleName = roleVisible ? RoleDisplayName(player.Role) : null,
            character = player.CharacterId is null ? null : CharacterView(JiJiKillCatalog.CharacterById[player.CharacterId]),
            equipment = player.Equipment.OrderBy(pair => pair.Key).Select(pair => new
            {
                slot = EnumName(pair.Key),
                card = CardView(pair.Value)
            }),
            delayedCards = player.DelayedCards.Select(CardView),
            schoolBusCardCount = player.SchoolBusCards.Count,
            player.RollCallsUsedThisTurn,
            player.RollCallImmuneThisTurn,
            awakenedSkills = player.AwakenedSkills.Order().ToArray()
        };
    }

    private static object CardView(SchoolCard card) => new
    {
        card.Id,
        kind = EnumName(card.Kind),
        card.Name,
        suit = EnumName(card.Suit),
        suitName = SuitDisplayName(card.Suit),
        card.Rank,
        category = EnumName(card.Category),
        card.Description,
        equipmentSlot = card.EquipmentSlot is null ? null : EnumName(card.EquipmentSlot.Value),
        card.AttackRange,
        card.IsRed
    };

    private static object CharacterView(CharacterDefinition character) => new
    {
        character.Id,
        character.Name,
        character.Gender,
        character.Archetype,
        character.InitialGpa,
        character.Skills
    };

    private static object ClientConfiguration() => new
    {
        gameType = GameTypeIds.JiJiKill,
        minPlayers = JiJiKillCatalog.MinIdentityPlayers,
        maxPlayers = JiJiKillCatalog.MaxIdentityPlayers,
        deckSize = JiJiKillCatalog.StandardDeckSize,
        characterSelectionSeconds = CharacterSelectionSeconds,
        turnSeconds = TurnSeconds,
        responseSeconds = ResponseSeconds,
        endVoteSeconds = RealtimePolicy.EndVoteSeconds,
        reconnectGraceSeconds = RealtimePolicy.ReconnectGraceSeconds,
        heartbeatSeconds = RealtimePolicy.HeartbeatSeconds,
        connectionTimeoutSeconds = RealtimePolicy.ConnectionTimeoutSeconds,
        maximumReconnectDelaySeconds = RealtimePolicy.MaximumReconnectDelaySeconds,
        characters = JiJiKillCatalog.Characters.Select(CharacterView)
    };

    private static bool CanStart(JiJiKillRoom room)
    {
        var players = room.Players.Values.ToArray();
        return room.Status is "lobby" or "finished" &&
            players.Length is >= JiJiKillCatalog.MinIdentityPlayers and <= JiJiKillCatalog.MaxIdentityPlayers &&
            players.All(player => player.Connected && player.Ready);
    }

    private JiJiKillRoom? FindRoomByPlayerUnsafe(string playerId) =>
        _rooms.Values.FirstOrDefault(room => room.Players.ContainsKey(playerId));

    private static JiJiKillRoomPlayer NewRoomPlayer(GuestIdentity identity, int seatIndex) => new()
    {
        Id = identity.PlayerId,
        Name = identity.Name,
        AvatarId = identity.AvatarId,
        Connected = true,
        SeatIndex = seatIndex
    };

    private static async Task SendAsync(
        WebSocket socket,
        string type,
        object payload,
        CancellationToken cancellationToken)
    {
        if (socket.State != WebSocketState.Open) return;
        var json = JsonSerializer.Serialize(MergeEnvelope(type, payload), JsonDefaults.Options);
        try
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, cancellationToken);
        }
        catch (WebSocketException)
        {
        }
    }

    private static Task SendErrorAsync(
        WebSocket socket,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        SendAsync(socket, "error", new { code, message }, cancellationToken);

    private static Dictionary<string, object?> MergeEnvelope(string type, object payload)
    {
        var envelope = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["serverTimeUtc"] = DateTimeOffset.UtcNow
        };
        var element = JsonSerializer.SerializeToElement(payload, JsonDefaults.Options);
        foreach (var property in element.EnumerateObject()) envelope[property.Name] = property.Value.Clone();
        return envelope;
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
            if (result.MessageType == WebSocketMessageType.Close) return null;
            if (result.MessageType != WebSocketMessageType.Text) return null;
            stream.Write(buffer, 0, result.Count);
            if (stream.Length > MaxMessageBytes) return null;
        } while (!result.EndOfMessage);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static async Task CloseReplacedSocketAsync(WebSocket socket)
    {
        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.CloseOutputAsync(
                    WebSocketCloseStatus.PolicyViolation,
                    "连接已被新页面替代",
                    CancellationToken.None);
        }
        catch (WebSocketException)
        {
        }
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string? GetNullableString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int GetInt(JsonElement element, string name, int fallback) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var result) ? result : fallback;

    private static long GetLong(JsonElement element, string name, long fallback) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var result) ? result : fallback;

    private static bool GetBoolean(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static IReadOnlyList<string> GetStringArray(JsonElement element, string name, int maximum)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array) return [];
        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty)
            .Where(item => item.Length > 0)
            .Take(maximum)
            .ToArray();
    }

    private static string EnumName<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static string RoleDisplayName(SchoolRole role) => role switch
    {
        SchoolRole.Principal => "校长",
        SchoolRole.Monitor => "班长",
        SchoolRole.Truant => "逃课生",
        SchoolRole.Grinder => "卷王",
        _ => role.ToString()
    };

    private static string SuitDisplayName(SchoolSuit suit) => suit switch
    {
        SchoolSuit.Hearts => "红桃",
        SchoolSuit.Diamonds => "方块",
        SchoolSuit.Clubs => "梅花",
        SchoolSuit.Spades => "黑桃",
        _ => suit.ToString()
    };
}
