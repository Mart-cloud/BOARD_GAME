using BoardGame.Games.Uno;

namespace BoardGame.Server;

public sealed class RoomService
{
    private readonly Dictionary<string, RoomState> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly SocialInteractionRateLimiter _socialInteractionRateLimiter = new();
    private readonly object _gate = new();
    private readonly FileStore _store;
    private readonly RoomCodeRegistry _roomCodes;
    private readonly ILogger<RoomService> _logger;
    private readonly int _turnSeconds;
    private readonly TimeSpan _roomIdleTimeout;

    public RoomService(
        FileStore store,
        RoomCodeRegistry roomCodes,
        IConfiguration configuration,
        ILogger<RoomService> logger)
    {
        _store = store;
        _roomCodes = roomCodes;
        _logger = logger;
        _turnSeconds = Math.Clamp(configuration.GetValue("Game:TurnSeconds", 45), 15, 180);
        _roomIdleTimeout = TimeSpan.FromMinutes(Math.Clamp(
            configuration.GetValue("Game:RoomIdleMinutes", 10),
            1,
            1440));

        foreach (var room in store.LoadRooms())
        {
            _roomCodes.RegisterExisting(room.Code, GameTypeIds.Uno);
            room.MaxPlayers = Math.Clamp(room.MaxPlayers, 2, 10);
            NormalizeSeats(room);
            if (room.Game is not null)
            {
                if (room.Game.LegacyDrawnCardId is not null)
                {
                    room.Game.HasDrawnThisTurn = true;
                    room.Game.LegacyDrawnCardId = null;
                }
                room.Game.UnoChallengeTargetPlayerIds ??= [];
                room.Game.EndRequestCooldownUntilUtc ??= [];
                if (room.Game.EndVote is not null)
                {
                    room.Game.EndVote.ApprovedPlayerIds ??= [];
                }
            }
            if (room.LastPlayerActivityUtc == default)
            {
                room.LastPlayerActivityUtc = room.UpdatedUtc != default
                    ? room.UpdatedUtc
                    : room.CreatedUtc;
            }
            foreach (var player in room.Players)
            {
                player.AvatarId = AvatarCatalog.Normalize(player.AvatarId);
                player.Connected = false;
            }

            _rooms[room.Code] = room;
        }

        _logger.LogInformation("Loaded {RoomCount} persisted rooms", _rooms.Count);
    }

    public ServiceResult CreateRoom(GuestIdentity guest, int maxPlayers)
    {
        lock (_gate)
        {
            if (FindRoomForPlayerUnsafe(guest.PlayerId) is not null)
            {
                return ServiceResult.Fail("already_in_room", "请先离开当前房间。");
            }

            var roomCode = _roomCodes.Allocate(GameTypeIds.Uno);
            var now = DateTimeOffset.UtcNow;
            var room = new RoomState
            {
                Code = roomCode,
                HostPlayerId = guest.PlayerId,
                MaxPlayers = Math.Clamp(maxPlayers, 2, 10),
                CreatedUtc = now,
                UpdatedUtc = now,
                LastPlayerActivityUtc = now,
                Players =
                [
                    NewRoomPlayer(guest, connected: true, seatIndex: 0)
                ]
            };
            try
            {
                _rooms[roomCode] = room;
                _store.SaveRoom(room);
            }
            catch
            {
                _rooms.Remove(roomCode);
                _roomCodes.Release(roomCode, GameTypeIds.Uno);
                throw;
            }
            _logger.LogInformation("Player {PlayerId} created room {RoomCode}", guest.PlayerId, roomCode);
            return ServiceResult.Ok(roomCode);
        }
    }

    public ServiceResult JoinRoom(GuestIdentity guest, string? requestedCode)
    {
        var code = NormalizeCode(requestedCode);
        lock (_gate)
        {
            if (!_rooms.TryGetValue(code, out var room))
            {
                return ServiceResult.Fail("room_not_found", "没有找到这个房间。");
            }

            var existingRoom = FindRoomForPlayerUnsafe(guest.PlayerId);
            if (existingRoom is not null && existingRoom.Code != room.Code)
            {
                return ServiceResult.Fail("already_in_room", "请先离开当前房间。");
            }

            var existingPlayer = room.Players.FirstOrDefault(player => player.PlayerId == guest.PlayerId);
            if (existingPlayer is not null)
            {
                existingPlayer.Connected = true;
                existingPlayer.Name = guest.Name;
                existingPlayer.AvatarId = guest.AvatarId;
                existingPlayer.LastSeenUtc = DateTimeOffset.UtcNow;
                SaveUnsafe(room, playerActivity: true);
                return ServiceResult.Ok(room.Code);
            }

            if (room.Status != RoomStatus.Waiting)
            {
                return ServiceResult.Fail("match_in_progress", "这局游戏已经开始。");
            }

            if (room.Players.Count >= room.MaxPlayers)
            {
                return ServiceResult.Fail("room_full", "房间人数已满。");
            }

            room.Players.Add(NewRoomPlayer(guest, connected: true, FirstAvailableSeat(room)));
            SaveUnsafe(room, playerActivity: true);
            _logger.LogInformation("Player {PlayerId} joined room {RoomCode}", guest.PlayerId, room.Code);
            return ServiceResult.Ok(room.Code);
        }
    }

    public ServiceResult SetReady(string playerId, bool ready)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            if (room is null)
            {
                return ServiceResult.Fail("not_in_room", "你当前不在房间中。");
            }

            if (room.Status is not (RoomStatus.Waiting or RoomStatus.Finished))
            {
                return ServiceResult.Fail("match_in_progress", "游戏已经开始。");
            }

            room.Players.Single(player => player.PlayerId == playerId).Ready = ready;
            SaveUnsafe(room, playerActivity: true);
            return ServiceResult.Ok(room.Code);
        }
    }

    public ServiceResult ChangeSeat(string playerId, int targetSeat)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            if (room is null)
            {
                return ServiceResult.Fail("not_in_room", "你当前不在房间中。");
            }

            if (room.Status != RoomStatus.Waiting)
            {
                return ServiceResult.Fail("match_in_progress", "游戏已经开始，不能换座。");
            }

            if (targetSeat < 0 || targetSeat >= room.MaxPlayers)
            {
                return ServiceResult.Fail("invalid_seat", "目标座位无效。");
            }

            var player = room.Players.Single(candidate => candidate.PlayerId == playerId);
            if (player.Ready)
            {
                return ServiceResult.Fail("already_ready", "取消准备后才能换座。");
            }

            var targetPlayer = room.Players.FirstOrDefault(candidate => candidate.SeatIndex == targetSeat);
            if (targetPlayer?.Ready == true)
            {
                return ServiceResult.Fail("seat_locked", "该玩家已经准备，不能交换座位。");
            }

            if (targetPlayer is not null)
            {
                targetPlayer.SeatIndex = player.SeatIndex;
            }
            player.SeatIndex = targetSeat;
            SaveUnsafe(room, playerActivity: true);
            return ServiceResult.Ok(room.Code, ["seat_changed"]);
        }
    }

    public ServiceResult StartMatch(string playerId)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            if (room is null)
            {
                return ServiceResult.Fail("not_in_room", "你当前不在房间中。");
            }

            if (room.HostPlayerId != playerId)
            {
                return ServiceResult.Fail("host_only", "只有房主可以开始游戏。");
            }

            if (room.Status is not (RoomStatus.Waiting or RoomStatus.Finished))
            {
                return ServiceResult.Fail("already_started", "游戏已经开始。");
            }

            if (room.Players.Count < 2)
            {
                return ServiceResult.Fail("not_enough_players", "至少需要两名玩家。");
            }

            if (room.Players.Any(player => !player.Ready))
            {
                return ServiceResult.Fail("players_not_ready", "所有玩家准备后才能开始。");
            }

            room.Game = UnoGame.Create(
                $"match-{Guid.NewGuid():N}",
                room.Players.OrderBy(player => player.SeatIndex)
                    .Select(player => (player.PlayerId, player.Name)).ToList(),
                turnSeconds: _turnSeconds);
            room.Status = RoomStatus.Playing;
            SaveUnsafe(room, playerActivity: true);
            _logger.LogInformation("Match {MatchId} started in room {RoomCode}", room.Game.MatchId, room.Code);
            return ServiceResult.Ok(room.Code, ["match_started"]);
        }
    }

    public ServiceResult PrepareRematch(string playerId)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            if (room is null)
            {
                return ServiceResult.Fail("not_in_room", "你当前不在房间中。");
            }

            if (room.HostPlayerId != playerId)
            {
                return ServiceResult.Fail("host_only", "只有房主可以发起下一局。");
            }

            if (room.Status != RoomStatus.Finished)
            {
                return ServiceResult.Fail("match_not_finished", "当前对局还没有结束。");
            }

            room.Game = null;
            room.Status = RoomStatus.Waiting;
            foreach (var player in room.Players)
            {
                player.Ready = false;
            }

            SaveUnsafe(room, playerActivity: true);
            return ServiceResult.Ok(room.Code, ["rematch_prepared"]);
        }
    }

    public ServiceResult PlayCard(
        string playerId,
        string? cardId,
        string? chosenColor,
        bool declareUno,
        long? expectedVersion)
    {
        lock (_gate)
        {
            var gameResult = FindActiveGameUnsafe(playerId);
            if (gameResult.Room is null || gameResult.Game is null)
            {
                return ServiceResult.Fail("not_in_match", "当前没有进行中的游戏。");
            }

            if (expectedVersion is not null && expectedVersion != gameResult.Game.Version)
            {
                return ServiceResult.Fail("version_conflict", "游戏状态已更新，正在同步最新状态。");
            }

            if (string.IsNullOrWhiteSpace(cardId))
            {
                return ServiceResult.Fail("card_required", "请选择一张牌。");
            }

            CardColor? parsedColor = null;
            if (!string.IsNullOrWhiteSpace(chosenColor))
            {
                if (!Enum.TryParse<CardColor>(chosenColor, ignoreCase: true, out var color))
                {
                    return ServiceResult.Fail("invalid_color", "选择的颜色无效。");
                }

                parsedColor = color;
            }

            var action = gameResult.Game.PlayCard(playerId, cardId, parsedColor, declareUno);
            if (!action.Success)
            {
                return ServiceResult.Fail(action.ErrorCode!, TranslateGameError(action));
            }

            FinishActionUnsafe(gameResult.Room, playerActivity: true);
            return ServiceResult.Ok(gameResult.Room.Code, action.Events);
        }
    }

    public ServiceResult DrawCard(string playerId, long? expectedVersion)
    {
        lock (_gate)
        {
            var gameResult = FindActiveGameUnsafe(playerId);
            if (gameResult.Room is null || gameResult.Game is null)
            {
                return ServiceResult.Fail("not_in_match", "当前没有进行中的游戏。");
            }

            if (expectedVersion is not null && expectedVersion != gameResult.Game.Version)
            {
                return ServiceResult.Fail("version_conflict", "游戏状态已更新，正在同步最新状态。");
            }

            var action = gameResult.Game.DrawCard(playerId);
            if (!action.Success)
            {
                return ServiceResult.Fail(action.ErrorCode!, TranslateGameError(action));
            }

            FinishActionUnsafe(gameResult.Room, playerActivity: true);
            return ServiceResult.Ok(gameResult.Room.Code, action.Events);
        }
    }

    public ServiceResult ChallengeUno(
        string playerId,
        string? targetPlayerId,
        long? expectedVersion)
    {
        lock (_gate)
        {
            var gameResult = FindActiveGameUnsafe(playerId);
            if (gameResult.Room is null || gameResult.Game is null)
            {
                return ServiceResult.Fail("not_in_match", "当前没有进行中的游戏。");
            }

            if (expectedVersion is not null && expectedVersion != gameResult.Game.Version)
            {
                return ServiceResult.Fail("version_conflict", "游戏状态已更新，正在同步最新状态。");
            }

            if (string.IsNullOrWhiteSpace(targetPlayerId))
            {
                return ServiceResult.Fail("challenge_target_required", "请选择要质疑的玩家。");
            }

            var action = gameResult.Game.ChallengeUno(playerId, targetPlayerId);
            if (!action.Success)
            {
                return ServiceResult.Fail(action.ErrorCode!, TranslateGameError(action));
            }

            FinishActionUnsafe(gameResult.Room, playerActivity: true);
            return ServiceResult.Ok(gameResult.Room.Code, action.Events);
        }
    }

    public SocialInteractionResult SendSocialInteraction(
        string senderPlayerId,
        string? targetPlayerId,
        string? kind,
        DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            var gameResult = FindActiveGameUnsafe(senderPlayerId);
            if (gameResult.Room is null || gameResult.Game is null)
            {
                return SocialInteractionResult.Fail("not_in_match", "当前没有进行中的游戏。");
            }

            if (string.IsNullOrWhiteSpace(targetPlayerId))
            {
                return SocialInteractionResult.Fail("interaction_target_required", "请选择互动玩家。");
            }

            if (senderPlayerId == targetPlayerId)
            {
                return SocialInteractionResult.Fail("interaction_self_target", "不能给自己发送互动。");
            }

            if (!SocialInteractionRules.IsSupportedKind(kind))
            {
                return SocialInteractionResult.Fail("interaction_kind_invalid", "不支持这种互动方式。");
            }

            var sender = gameResult.Room.Players.Single(player => player.PlayerId == senderPlayerId);
            var target = gameResult.Room.Players.SingleOrDefault(player => player.PlayerId == targetPlayerId);
            if (target is null || gameResult.Game.Players.All(player => player.PlayerId != targetPlayerId))
            {
                return SocialInteractionResult.Fail("interaction_target_invalid", "该玩家不在当前对局中。");
            }

            if (!target.Connected)
            {
                return SocialInteractionResult.Fail("interaction_target_offline", "该玩家当前离线，暂时无法互动。");
            }

            var sentAt = now ?? DateTimeOffset.UtcNow;
            if (!_socialInteractionRateLimiter.TryAcquire(senderPlayerId, targetPlayerId, sentAt))
            {
                return SocialInteractionResult.Fail("interaction_too_fast", "操作过于频繁，请 3 秒后再试。");
            }

            SaveUnsafe(gameResult.Room, playerActivity: true);
            return SocialInteractionResult.Ok(
                gameResult.Room.Code,
                new SocialInteractionView(
                    Guid.NewGuid().ToString("N"),
                    kind!,
                    sender.PlayerId,
                    sender.Name,
                    target.PlayerId,
                    target.Name,
                    sentAt));
        }
    }

    public ServiceResult RequestEndMatch(string playerId, long? expectedVersion)
    {
        lock (_gate)
        {
            var gameResult = FindActiveGameUnsafe(playerId);
            if (gameResult.Room is null || gameResult.Game is null)
            {
                return ServiceResult.Fail("not_in_match", "当前没有进行中的游戏。");
            }

            if (expectedVersion is not null && expectedVersion != gameResult.Game.Version)
            {
                return ServiceResult.Fail("version_conflict", "游戏状态已更新，正在同步最新状态。");
            }

            var onlinePlayerIds = gameResult.Room.Players
                .Where(player => player.Connected)
                .Select(player => player.PlayerId)
                .ToList();
            var action = gameResult.Game.RequestEndMatch(
                playerId,
                requiredPlayerIds: onlinePlayerIds);
            if (!action.Success)
            {
                return ServiceResult.Fail(action.ErrorCode!, TranslateGameError(action));
            }

            FinishActionUnsafe(gameResult.Room, playerActivity: true);
            return ServiceResult.Ok(gameResult.Room.Code, action.Events);
        }
    }

    public ServiceResult VoteToEndMatch(string playerId, bool approve, long? expectedVersion)
    {
        lock (_gate)
        {
            var gameResult = FindActiveGameUnsafe(playerId);
            if (gameResult.Room is null || gameResult.Game is null)
            {
                return ServiceResult.Fail("not_in_match", "当前没有进行中的游戏。");
            }

            if (expectedVersion is not null && expectedVersion != gameResult.Game.Version)
            {
                return ServiceResult.Fail("version_conflict", "游戏状态已更新，正在同步最新状态。");
            }

            var onlinePlayerIds = gameResult.Room.Players
                .Where(player => player.Connected)
                .Select(player => player.PlayerId)
                .ToList();
            var action = gameResult.Game.VoteToEndMatch(
                playerId,
                approve,
                requiredPlayerIds: onlinePlayerIds);
            if (!action.Success)
            {
                return ServiceResult.Fail(action.ErrorCode!, TranslateGameError(action));
            }

            FinishActionUnsafe(gameResult.Room, playerActivity: true);
            return ServiceResult.Ok(gameResult.Room.Code, action.Events);
        }
    }

    public ServiceResult PassAfterDraw(string playerId, long? expectedVersion)
    {
        lock (_gate)
        {
            var gameResult = FindActiveGameUnsafe(playerId);
            if (gameResult.Room is null || gameResult.Game is null)
            {
                return ServiceResult.Fail("not_in_match", "当前没有进行中的游戏。");
            }

            if (expectedVersion is not null && expectedVersion != gameResult.Game.Version)
            {
                return ServiceResult.Fail("version_conflict", "游戏状态已更新，正在同步最新状态。");
            }

            var action = gameResult.Game.PassAfterDraw(playerId);
            if (!action.Success)
            {
                return ServiceResult.Fail(action.ErrorCode!, TranslateGameError(action));
            }

            FinishActionUnsafe(gameResult.Room, playerActivity: true);
            return ServiceResult.Ok(gameResult.Room.Code, action.Events);
        }
    }

    public ServiceResult LeaveRoom(string playerId)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            if (room is null)
            {
                return ServiceResult.Fail("not_in_room", "你当前不在房间中。");
            }

            var roomCode = room.Code;
            if (room.Status == RoomStatus.Playing)
            {
                var player = room.Players.Single(candidate => candidate.PlayerId == playerId);
                player.Connected = false;
                player.Ready = false;
                if (!TryFinishEndVoteAfterDisconnectUnsafe(room, playerActivity: true))
                {
                    SaveUnsafe(room, playerActivity: true);
                }
                return ServiceResult.Ok(roomCode, ["player_disconnected"]);
            }

            room.Players.RemoveAll(player => player.PlayerId == playerId);
            if (room.Players.Count == 0)
            {
                _rooms.Remove(room.Code);
                _store.DeleteRoom(room.Code);
                _roomCodes.Release(room.Code, GameTypeIds.Uno);
            }
            else
            {
                if (room.HostPlayerId == playerId)
                {
                    room.HostPlayerId = room.Players[0].PlayerId;
                }

                SaveUnsafe(room, playerActivity: true);
            }

            return ServiceResult.Ok(roomCode, ["player_left"]);
        }
    }

    public string? SetConnected(string playerId, bool connected)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            var player = room?.Players.FirstOrDefault(candidate => candidate.PlayerId == playerId);
            if (room is null || player is null)
            {
                return null;
            }

            player.Connected = connected;
            player.LastSeenUtc = DateTimeOffset.UtcNow;

            if (!connected && TryFinishEndVoteAfterDisconnectUnsafe(room))
            {
                return room.Code;
            }

            SaveUnsafe(room, playerActivity: connected);
            return room.Code;
        }
    }

    public string? UpdatePlayerIdentity(string playerId, string name, string avatarId)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            var player = room?.Players.FirstOrDefault(candidate => candidate.PlayerId == playerId);
            if (room is null || player is null)
            {
                return null;
            }

            player.Name = name;
            player.AvatarId = AvatarCatalog.Normalize(avatarId, player.AvatarId);
            if (room.Game is not null)
            {
                var gamePlayer = room.Game.Players.FirstOrDefault(candidate => candidate.PlayerId == playerId);
                if (gamePlayer is not null)
                {
                    gamePlayer.Name = name;
                }
            }

            SaveUnsafe(room, playerActivity: true);
            return room.Code;
        }
    }

    public string? GetRoomCode(string playerId)
    {
        lock (_gate)
        {
            return FindRoomForPlayerUnsafe(playerId)?.Code;
        }
    }

    public ServiceResult SyncPlayerState(string playerId)
    {
        lock (_gate)
        {
            var room = FindRoomForPlayerUnsafe(playerId);
            if (room is null)
            {
                return ServiceResult.Fail("not_in_room", "你当前不在房间中。");
            }

            SaveUnsafe(room, playerActivity: true);
            return ServiceResult.Ok(room.Code);
        }
    }

    public IReadOnlyList<string> GetPlayerIds(string roomCode)
    {
        lock (_gate)
        {
            return _rooms.TryGetValue(roomCode, out var room)
                ? room.Players.Select(player => player.PlayerId).ToList()
                : [];
        }
    }

    public IReadOnlyList<MonitorRoomView> GetMonitorRooms()
    {
        lock (_gate)
        {
            return _rooms.Values
                .OrderByDescending(room => room.UpdatedUtc)
                .Select(room => new MonitorRoomView(
                    room.Code,
                    room.Status.ToString().ToLowerInvariant(),
                    room.MaxPlayers,
                    room.CreatedUtc,
                    room.UpdatedUtc,
                    room.LastPlayerActivityUtc,
                    room.Players
                        .OrderBy(player => player.SeatIndex)
                        .Select(player => new MonitorRoomPlayerView(
                            player.PlayerId,
                            player.Name,
                            player.AvatarId,
                            player.Connected,
                            player.Ready,
                            player.SeatIndex))
                        .ToList()))
                .ToList();
        }
    }

    public IReadOnlyList<TestConsoleRoomView> GetTestConsoleRooms()
    {
        lock (_gate)
        {
            return _rooms.Values
                .Where(room => room.Game is not null)
                .OrderByDescending(room => room.UpdatedUtc)
                .Select(room =>
                {
                    var game = room.Game!;
                    var currentPlayer = game.Players[game.CurrentPlayerIndex];
                    return new TestConsoleRoomView(
                        room.Code,
                        room.Status.ToString().ToLowerInvariant(),
                        game.Version,
                        currentPlayer.PlayerId,
                        currentPlayer.Name,
                        game.PendingDrawCount,
                        ToTestConsoleCard(game.TopCard),
                        game.DrawPile.Count > 0 ? ToTestConsoleCard(game.DrawPile[^1]) : null,
                        game.DrawPile.Select(ToTestConsoleCard).ToList());
                })
                .ToList();
        }
    }

    public ServiceResult EndMatchByAdministrator(string? requestedRoomCode)
    {
        lock (_gate)
        {
            var roomCode = NormalizeCode(requestedRoomCode);
            if (!_rooms.TryGetValue(roomCode, out var room))
            {
                return ServiceResult.Fail("room_not_found", "没有找到这个房间。");
            }

            if (room.Status != RoomStatus.Playing ||
                room.Game is not { Status: MatchStatus.Playing })
            {
                return ServiceResult.Fail("match_not_playing", "该房间当前没有进行中的对局。");
            }

            var action = room.Game.EndByAdministrator();
            if (!action.Success)
            {
                return ServiceResult.Fail(action.ErrorCode!, action.Message!);
            }

            FinishActionUnsafe(room, playerActivity: true);
            _logger.LogWarning(
                "Administrator ended match {MatchId} in room {RoomCode}",
                room.Game.MatchId,
                room.Code);
            return ServiceResult.Ok(room.Code, action.Events);
        }
    }

    public ServiceResult ForceNextDrawCard(string? requestedRoomCode, string? cardId)
    {
        lock (_gate)
        {
            var roomCode = requestedRoomCode?.Trim().ToUpperInvariant() ?? string.Empty;
            if (!_rooms.TryGetValue(roomCode, out var room) || room.Game is null)
            {
                return ServiceResult.Fail("room_not_found", "没有找到该对局。");
            }

            if (room.Status != RoomStatus.Playing || room.Game.Status != MatchStatus.Playing)
            {
                return ServiceResult.Fail("match_not_playing", "该房间当前没有进行中的对局。");
            }

            var drawIndex = room.Game.DrawPile.FindIndex(card => card.Id == cardId);
            if (drawIndex < 0)
            {
                return ServiceResult.Fail("card_not_available", "这张牌已经不在牌堆中，请刷新后重试。");
            }

            var lastIndex = room.Game.DrawPile.Count - 1;
            (room.Game.DrawPile[drawIndex], room.Game.DrawPile[lastIndex]) =
                (room.Game.DrawPile[lastIndex], room.Game.DrawPile[drawIndex]);
            _store.SaveRoom(room);
            _logger.LogWarning(
                "Test console forced card {CardId} as the next draw in room {RoomCode}",
                cardId,
                room.Code);
            return ServiceResult.Ok(room.Code);
        }
    }

    public RoomView? GetView(string roomCode, string viewerPlayerId)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(roomCode, out var room) ||
                room.Players.All(player => player.PlayerId != viewerPlayerId))
            {
                return null;
            }

            var playerViews = room.Players.OrderBy(player => player.SeatIndex).Select(player => new RoomPlayerView(
                player.PlayerId,
                player.Name,
                player.AvatarId,
                player.Ready,
                player.Connected,
                player.PlayerId == room.HostPlayerId,
                player.SeatIndex)).ToList();

            return new RoomView(
                room.Code,
                room.Status.ToString().ToLowerInvariant(),
                room.MaxPlayers,
                room.HostPlayerId,
                viewerPlayerId,
                playerViews,
                room.Game is null ? null : BuildGameView(room, viewerPlayerId));
        }
    }

    public RoomMaintenanceResult ProcessMaintenance(DateTimeOffset now)
    {
        lock (_gate)
        {
            var closedRooms = _rooms.Values
                .Where(room => now - room.LastPlayerActivityUtc >= _roomIdleTimeout)
                .Select(room => new ClosedRoom(
                    room.Code,
                    room.Players.Select(player => player.PlayerId).ToList()))
                .ToList();

            foreach (var closedRoom in closedRooms)
            {
                _rooms.Remove(closedRoom.RoomCode);
                _store.DeleteRoom(closedRoom.RoomCode);
                _roomCodes.Release(closedRoom.RoomCode, GameTypeIds.Uno);
                _logger.LogInformation(
                    "Closed room {RoomCode} after {IdleMinutes} minutes without player activity",
                    closedRoom.RoomCode,
                    _roomIdleTimeout.TotalMinutes);
            }

            var changedRooms = new List<string>();
            var expiredEndVoteRooms = new List<string>();
            foreach (var room in _rooms.Values.Where(room =>
                         room.Status == RoomStatus.Playing &&
                         room.Game is { Status: MatchStatus.Playing, EndVote: not null } &&
                         room.Game.EndVote.DeadlineUtc <= now))
            {
                var result = room.Game!.ExpireEndVote(now);
                if (result.Success)
                {
                    FinishActionUnsafe(room);
                    expiredEndVoteRooms.Add(room.Code);
                }
            }

            foreach (var room in _rooms.Values.Where(room =>
                         room.Status == RoomStatus.Playing &&
                         room.Game is { Status: MatchStatus.Playing } &&
                         room.Game.TurnDeadlineUtc <= now))
            {
                try
                {
                    var result = room.Game!.HandleTimeout(now);
                    if (result.Success)
                    {
                        FinishActionUnsafe(room);
                        changedRooms.Add(room.Code);
                    }
                }
                catch (InvalidOperationException exception)
                {
                    room.Game!.TurnDeadlineUtc = now.AddSeconds(_turnSeconds);
                    SaveUnsafe(room);
                    _logger.LogWarning(
                        exception,
                        "Skipped failed timeout processing for room {RoomCode}",
                        room.Code);
                }
            }

            return new RoomMaintenanceResult(changedRooms, expiredEndVoteRooms, closedRooms);
        }
    }

    private GameView BuildGameView(RoomState room, string viewerPlayerId)
    {
        var game = room.Game!;
        var current = game.Players[game.CurrentPlayerIndex];
        var roomConnections = room.Players.ToDictionary(player => player.PlayerId, player => player.Connected);
        var roomSeats = room.Players.ToDictionary(player => player.PlayerId, player => player.SeatIndex);
        var roomAvatars = room.Players.ToDictionary(player => player.PlayerId, player => player.AvatarId);
        var gamePlayers = game.Players.Select(player => new GamePlayerView(
            player.PlayerId,
            player.Name,
            roomAvatars.GetValueOrDefault(player.PlayerId, AvatarCatalog.Default),
            player.Hand.Count,
            roomConnections.GetValueOrDefault(player.PlayerId),
            player.PlayerId == game.CurrentPlayerId,
            roomSeats.GetValueOrDefault(player.PlayerId))).ToList();
        var myHand = game.Players.Single(player => player.PlayerId == viewerPlayerId)
            .Hand.Select(ToCardView).ToList();
        var viewer = game.Players.Single(player => player.PlayerId == viewerPlayerId);
        var playableCardIds = viewer.Hand
            .Where(card => game.CurrentPlayerId == viewerPlayerId && game.CanPlay(card, viewer))
            .Select(card => card.Id)
            .ToList();
        var endVote = game.EndVote is null
            ? null
            : new EndVoteView(
                game.EndVote.InitiatorPlayerId,
                game.Players.Single(player => player.PlayerId == game.EndVote.InitiatorPlayerId).Name,
                game.EndVote.DeadlineUtc,
                game.EndVote.ApprovedPlayerIds);
        var endRequestCooldown = game.EndRequestCooldownUntilUtc.TryGetValue(
            viewerPlayerId,
            out var cooldownUntil)
            ? cooldownUntil
            : (DateTimeOffset?)null;

        return new GameView(
            game.MatchId,
            game.Version,
            game.TurnSequence,
            game.ShuffleCount,
            game.LastPlayedByPlayerId,
            game.Status.ToString().ToLowerInvariant(),
            game.CurrentPlayerId,
            current.Name,
            game.Direction > 0 ? "clockwise" : "counterclockwise",
            game.ActiveColor.ToString().ToLowerInvariant(),
            ToCardView(game.TopCard),
            game.DrawPile.Count,
            game.PendingDrawCount,
            game.MustPlayAfterPenalty,
            game.HasDrawnThisTurn,
            playableCardIds,
            game.UnoChallengeTargetPlayerIds,
            UnoGame.UnoAnnouncementMilliseconds,
            game.TurnSeconds,
            game.TurnStartsUtc,
            game.TurnDeadlineUtc,
            game.WinnerId,
            game.EndReason,
            endVote,
            endRequestCooldown,
            gamePlayers,
            myHand);
    }

    private void FinishActionUnsafe(RoomState room, bool playerActivity = false)
    {
        if (room.Game?.Status == MatchStatus.Finished)
        {
            var justFinished = room.Status != RoomStatus.Finished;
            room.Status = RoomStatus.Finished;
            if (justFinished)
            {
                foreach (var player in room.Players)
                {
                    player.Ready = false;
                }
            }
            _store.SaveCompletedMatch(room);
            _logger.LogInformation(
                "Match {MatchId} finished; winner {WinnerId}",
                room.Game.MatchId,
                room.Game.WinnerId);
        }

        SaveUnsafe(room, playerActivity);
    }

    private bool TryFinishEndVoteAfterDisconnectUnsafe(
        RoomState room,
        bool playerActivity = false)
    {
        if (room.Game is not { Status: MatchStatus.Playing, EndVote: not null })
        {
            return false;
        }

        var onlinePlayerIds = room.Players
            .Where(player => player.Connected)
            .Select(player => player.PlayerId)
            .ToList();
        var result = room.Game.ReevaluateEndVote(onlinePlayerIds);
        if (!result.Success)
        {
            return false;
        }

        FinishActionUnsafe(room, playerActivity);
        return true;
    }

    private (RoomState? Room, UnoGame? Game) FindActiveGameUnsafe(string playerId)
    {
        var room = FindRoomForPlayerUnsafe(playerId);
        return room is { Status: RoomStatus.Playing, Game: not null }
            ? (room, room.Game)
            : (null, null);
    }

    private RoomState? FindRoomForPlayerUnsafe(string playerId) =>
        _rooms.Values.FirstOrDefault(room => room.Players.Any(player => player.PlayerId == playerId));

    private void SaveUnsafe(RoomState room, bool playerActivity = false)
    {
        var now = DateTimeOffset.UtcNow;
        room.UpdatedUtc = now;
        if (playerActivity)
        {
            room.LastPlayerActivityUtc = now;
        }
        _store.SaveRoom(room);
    }

    private static RoomPlayer NewRoomPlayer(GuestIdentity guest, bool connected, int seatIndex) => new()
    {
        PlayerId = guest.PlayerId,
        Name = guest.Name,
        AvatarId = AvatarCatalog.Normalize(guest.AvatarId),
        Connected = connected,
        SeatIndex = seatIndex,
        LastSeenUtc = DateTimeOffset.UtcNow
    };

    private static int FirstAvailableSeat(RoomState room)
    {
        var occupied = room.Players.Select(player => player.SeatIndex).ToHashSet();
        return Enumerable.Range(0, room.MaxPlayers).First(index => !occupied.Contains(index));
    }

    private static void NormalizeSeats(RoomState room)
    {
        var occupied = new HashSet<int>();
        foreach (var player in room.Players)
        {
            if (player.SeatIndex < 0 || player.SeatIndex >= room.MaxPlayers || !occupied.Add(player.SeatIndex))
            {
                player.SeatIndex = Enumerable.Range(0, room.MaxPlayers)
                    .First(index => !occupied.Contains(index));
                occupied.Add(player.SeatIndex);
            }
        }
    }

    private static string NormalizeCode(string? code) =>
        (code ?? string.Empty).Trim().ToUpperInvariant();

    private static CardView ToCardView(UnoCard card) => new(
        card.Id,
        ToCamelCase(card.Kind.ToString()),
        card.Color?.ToString().ToLowerInvariant(),
        card.Number);

    private static TestConsoleCardView ToTestConsoleCard(UnoCard card) => new(
        card.Id,
        ToCamelCase(card.Kind.ToString()),
        card.Color?.ToString().ToLowerInvariant(),
        card.Number);

    private static string ToCamelCase(string value) =>
        char.ToLowerInvariant(value[0]) + value[1..];

    private static string TranslateGameError(GameActionResult action) => action.ErrorCode switch
    {
        "not_your_turn" => "现在不是你的回合。",
        "card_not_owned" => "你的手牌中没有这张牌。",
        "card_not_playable" => "这张牌现在不能打出。",
        "last_card_must_be_number" => "最后一张牌必须是数字牌，功能牌不能作为最后一张打出。",
        "color_required" => "万能牌必须选择一种颜色。",
        "post_draw_action_pending" => "本回合已经摸过牌，请打出任意合法牌或选择过牌。",
        "nothing_to_pass" => "本回合尚未进行普通摸牌，不能过牌。",
        "turn_not_started" => "UNO 特效结束后才会开始下一回合，请稍候。",
        "player_not_found" => "该玩家不在当前对局中。",
        "cannot_challenge_self" => "不能质疑自己。",
        "uno_challenge_unavailable" => "该玩家的质疑窗口已经结束。",
        "end_vote_active" => "当前已经有一项结束对局投票。",
        "end_request_cooldown" => "你需要等待 30 秒才能再次发起结束对局投票。",
        "end_vote_unavailable" => "当前没有可参与的结束对局投票。",
        "end_vote_already_approved" => "你已经同意了这项投票。",
        "match_finished" => "这局游戏已经结束。",
        _ => action.Message ?? "操作失败。"
    };
}
