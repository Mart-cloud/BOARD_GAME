using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using BoardGame.Common;
using BoardGame.Games.WhoIsBullKing;

namespace BoardGame.Server.Games.WhoIsBullKing;

public sealed class WhoIsBullKingService
{
    private const int TotalCards = WhoIsBullKingGame.TotalCards;
    private const int MinPlayers = 2;
    private const int MaxPlayers = 10;
    private const int MaxMessageBytes = 16 * 1024;
    private static readonly HashSet<string> InteractionItems = ["egg", "tomato", "poop", "flower", "clap"];
    private static readonly IReadOnlyList<BullCard> CardCatalog = WhoIsBullKingGame.CardCatalog;

    private readonly Dictionary<string, BullRoom> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WebSocket> _connections = new();
    private readonly Dictionary<string, CancellationTokenSource> _disconnectTimers = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly RoomCodeRegistry _roomCodes;
    private readonly ILogger<WhoIsBullKingService> _logger;

    public WhoIsBullKingService(RoomCodeRegistry roomCodes, ILogger<WhoIsBullKingService> logger)
    {
        _roomCodes = roomCodes;
        _logger = logger;
        _roomCodes.ReleaseAll(GameTypeIds.WhoIsBullKing);
    }

    public async Task RunSocketAsync(WebSocket socket, GuestIdentity identity, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_connections.TryGetValue(identity.PlayerId, out var oldSocket) && oldSocket != socket)
            {
                _ = CloseReplacedSocketAsync(oldSocket);
            }
            _connections[identity.PlayerId] = socket;
            if (_disconnectTimers.Remove(identity.PlayerId, out var disconnectTimer))
            {
                disconnectTimer.Cancel();
                disconnectTimer.Dispose();
            }
        }
        finally
        {
            _gate.Release();
        }

        await SendAsync(socket, "hello", new
        {
            playerId = identity.PlayerId,
            config = ClientConfig()
        }, cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var existingRoom = FindRoomByPlayer(identity.PlayerId);
            if (existingRoom is not null && existingRoom.Players.TryGetValue(identity.PlayerId, out var existingPlayer))
            {
                existingPlayer.Connected = true;
                existingPlayer.Nickname = identity.Name;
                existingPlayer.Avatar = identity.AvatarId;
                await SendAsync(socket, "room_joined", new { code = existingRoom.Code }, cancellationToken);
                await SendAsync(socket, "room_settings", new { settings = existingRoom.Settings }, cancellationToken);
                await BroadcastRoomUpdateAsync(existingRoom, $"{existingPlayer.Nickname}已重新连接");
                if (existingRoom.Status is "playing" or "finished")
                {
                    await SendAsync(socket, "game_config", new { config = GameConfig(existingRoom) }, cancellationToken);
                    await SendAsync(socket, "game_state", new { game = GameState(existingRoom, existingPlayer) }, cancellationToken);
                    if (existingRoom.RoundResolution?.WaitingPlayerIds.Contains(existingPlayer.Id) == true)
                        await SendAsync(socket, "resolution_confirmation_required", new
                        {
                            round = existingRoom.RoundResolution.Round
                        }, cancellationToken);
                }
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
            _logger.LogDebug(exception, "Who Is Bull King socket closed for {PlayerId}", identity.PlayerId);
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
            var room = FindRoomByPlayer(identity.PlayerId);
            if (room is null) return null;
            var player = room.Players[identity.PlayerId];
            player.Nickname = identity.Name;
            player.Avatar = identity.AvatarId;
            await BroadcastRoomUpdateAsync(room);
            if (room.Status == "playing") await BroadcastGameStateAsync(room);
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
            await SendErrorAsync(socket, "消息格式无效", cancellationToken);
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

                if (type == "create_room")
                {
                    BullSettings? settings = null;
                    if (root.TryGetProperty("settings", out _))
                    {
                        if (!TryReadSettings(root, out var requestedSettings))
                        {
                            await SendErrorAsync(socket, "房间设置超出允许范围", cancellationToken);
                            return;
                        }
                        settings = requestedSettings;
                    }
                    await CreateRoomAsync(socket, identity, settings, cancellationToken);
                    return;
                }
                if (type == "join_room")
                {
                    await JoinRoomAsync(socket, identity, GetString(root, "code"), cancellationToken);
                    return;
                }
                if (type == "ping")
                {
                    await SendAsync(socket, "pong", new { }, cancellationToken);
                    return;
                }
                if (type == "exit_room")
                {
                    var currentRoom = FindRoomByPlayer(identity.PlayerId);
                    if (currentRoom?.Status == "playing")
                    {
                        await SendErrorAsync(socket, "对局进行中不能退出，请使用结束投票", cancellationToken);
                        return;
                    }
                    if (_disconnectTimers.Remove(identity.PlayerId, out var disconnectTimer))
                    {
                        disconnectTimer.Cancel();
                        disconnectTimer.Dispose();
                    }
                    await RemovePlayerAsync(identity.PlayerId, true);
                    return;
                }

                var room = FindRoomByPlayer(identity.PlayerId);
                if (room is null || !room.Players.TryGetValue(identity.PlayerId, out var player))
                {
                    await SendErrorAsync(socket, "你当前不在房间中", cancellationToken);
                    return;
                }

                switch (type)
                {
                    case "get_room_settings":
                        await SendAsync(socket, "room_settings", new { settings = room.Settings }, cancellationToken);
                        break;
                    case "update_room_settings":
                        await UpdateSettingsAsync(room, player, root, socket, cancellationToken);
                        break;
                    case "set_ready":
                        if (room.Status != "lobby" || player.Spectator)
                            await SendErrorAsync(socket, "当前不能修改准备状态", cancellationToken);
                        else
                        {
                            player.Ready = GetBoolean(root, "ready");
                            await BroadcastRoomUpdateAsync(room);
                        }
                        break;
                    case "start_game":
                        if (room.HostId != player.Id)
                            await SendErrorAsync(socket, "只有房主可以开始游戏", cancellationToken);
                        else if (!CanStart(room))
                            await SendErrorAsync(socket, "人数不足或仍有玩家未准备", cancellationToken);
                        else
                            await StartGameAsync(room, false);
                        break;
                    case "play_card":
                        await PlayCardAsync(room, player, GetInt(root, "cardNumber"), socket, cancellationToken);
                        break;
                    case "retract_card":
                        await RetractCardAsync(room, player);
                        break;
                    case "choose_row":
                        await ChooseRowAsync(room, player, GetInt(root, "rowIndex"), socket, cancellationToken);
                        break;
                    case "player_interact":
                        await InteractAsync(room, player, root, socket, cancellationToken);
                        break;
                    case "request_rematch":
                        await RequestRematchAsync(room, player, socket, cancellationToken);
                        break;
                    case "rematch_response":
                        await RespondToRematchAsync(room, player, GetBoolean(root, "agree"), socket, cancellationToken);
                        break;
                    case "request_end_game":
                        await RequestEndGameAsync(room, player, socket, cancellationToken);
                        break;
                    case "vote_end_game":
                        await VoteEndGameAsync(room, player, GetBoolean(root, "approve"), socket, cancellationToken);
                        break;
                    case "resolution_complete":
                        await CompleteRoundResolutionAsync(room, player, GetInt(root, "round"));
                        break;
                    case "return_lobby":
                        if (room.Status != "finished")
                            await SendErrorAsync(socket, "当前不能返回房间", cancellationToken);
                        else if (room.Rematch is not null)
                            await SendErrorAsync(socket, "请先等待再来一局确认结束", cancellationToken);
                        else
                        {
                            ResetGame(room);
                            await BroadcastRoomUpdateAsync(room, $"{player.Nickname}返回了房间大厅");
                        }
                        break;
                    default:
                        await SendErrorAsync(socket, "未知消息类型", cancellationToken);
                        break;
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private async Task CreateRoomAsync(
        WebSocket socket,
        GuestIdentity identity,
        BullSettings? settings,
        CancellationToken cancellationToken)
    {
        if (FindRoomByPlayer(identity.PlayerId) is not null)
        {
            await SendErrorAsync(socket, "请先退出当前房间", cancellationToken);
            return;
        }

        var code = _roomCodes.Allocate(GameTypeIds.WhoIsBullKing);
        var player = NewPlayer(identity);
        var room = new BullRoom
        {
            Code = code,
            HostId = player.Id,
            Settings = settings ?? new BullSettings(),
            Players = new Dictionary<string, BullPlayer> { [player.Id] = player }
        };
        _rooms.Add(code, room);
        await SendAsync(socket, "room_created", new { code }, cancellationToken);
        await BroadcastRoomUpdateAsync(room, "房间已创建");
    }

    private async Task JoinRoomAsync(
        WebSocket socket,
        GuestIdentity identity,
        string code,
        CancellationToken cancellationToken)
    {
        code = code.Trim().ToUpperInvariant();
        if (FindRoomByPlayer(identity.PlayerId) is not null)
        {
            var existing = FindRoomByPlayer(identity.PlayerId)!;
            if (string.Equals(existing.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                await SendAsync(socket, "room_joined", new { code = existing.Code }, cancellationToken);
                await BroadcastRoomUpdateAsync(existing, $"{identity.Name}已重新连接");
                if (existing.Status is "playing" or "finished")
                    await SendAsync(socket, "game_state", new { game = GameState(existing, existing.Players[identity.PlayerId]) }, cancellationToken);
                return;
            }
            await SendErrorAsync(socket, "请先退出当前房间", cancellationToken);
            return;
        }
        if (!_rooms.TryGetValue(code, out var room))
        {
            await SendErrorAsync(socket, "房间不存在", cancellationToken);
            return;
        }

        var spectator = room.Status == "playing" && room.Settings.AllowSpectators;
        if (room.Status != "lobby" && !spectator)
        {
            await SendErrorAsync(socket, "牌局进行中，不允许新玩家加入", cancellationToken);
            return;
        }
        if (room.Players.Count >= MaxPlayers)
        {
            await SendErrorAsync(socket, "房间人数已满", cancellationToken);
            return;
        }

        var player = NewPlayer(identity);
        player.Spectator = spectator;
        room.Players.Add(player.Id, player);
        await SendAsync(socket, "room_joined", new { code }, cancellationToken);
        await BroadcastRoomUpdateAsync(room, $"{player.Nickname}{(spectator ? "加入观战" : "加入了房间")}");
        if (spectator)
        {
            await SendAsync(socket, "game_config", new { config = GameConfig(room) }, cancellationToken);
            await SendAsync(socket, "game_state", new { game = GameState(room, player) }, cancellationToken);
        }
    }

    private async Task UpdateSettingsAsync(
        BullRoom room,
        BullPlayer player,
        JsonElement root,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        if (room.HostId != player.Id || room.Status != "lobby")
        {
            await SendErrorAsync(socket, "只有房主可以在等待时修改房间设置", cancellationToken);
            return;
        }
        if (!TryReadSettings(root, out var settings))
        {
            await SendErrorAsync(socket, "房间设置超出允许范围", cancellationToken);
            return;
        }
        if (settings.InitialRows + ActivePlayers(room).Count * settings.CardsPerPlayer > TotalCards)
        {
            await SendErrorAsync(socket, "当前人数使用这套规则会超过卡牌池容量", cancellationToken);
            return;
        }

        room.Settings = settings;
        await BroadcastAsync(room, "room_settings_changed", new { settings, changedBy = player.Nickname });
        await BroadcastRoomUpdateAsync(room, $"{player.Nickname}更新了房间规则");
    }

    private static bool TryReadSettings(JsonElement root, out BullSettings settings)
    {
        settings = new BullSettings();
        if (!root.TryGetProperty("settings", out var value) || value.ValueKind != JsonValueKind.Object)
            return false;

        settings = new BullSettings(
            GetInt(value, "cardsPerPlayer"),
            GetInt(value, "initialRows"),
            GetInt(value, "rowMaxCards"),
            GetInt(value, "turnTimeLimit"),
            GetInt(value, "rowChoiceTime"),
            GetBoolean(value, "allowSpectators"));
        return settings.CardsPerPlayer is >= 5 and <= 15 &&
               settings.InitialRows is >= 2 and <= 6 &&
               settings.RowMaxCards is >= 3 and <= 8 &&
               settings.TurnTimeLimit is 0 or 30 or 60 or 120 &&
               settings.RowChoiceTime is 0 or 15 or 30 or 60;
    }

    private async Task StartGameAsync(BullRoom room, bool rematch)
    {
        var players = ActivePlayers(room);
        if (players.Count < MinPlayers || players.Count > MaxPlayers) return;
        if (!rematch && players.Any(player => !player.Ready)) return;
        if (room.Settings.InitialRows + players.Count * room.Settings.CardsPerPlayer > TotalCards) return;

        room.Timer?.Dispose();
        room.Deck = CardCatalog.OrderBy(_ => Random.Shared.Next()).ToList();
        room.Rows = Enumerable.Range(0, room.Settings.InitialRows)
            .Select(_ => new List<BullCard> { Draw(room) })
            .ToList();
        room.Pending.Clear();
        room.TurnDeadline = null;
        room.ResolutionQueue.Clear();
        room.AwaitingChoice = null;
        room.Revealed.Clear();
        room.PlacementEvents.Clear();
        room.Round = 1;
        room.Status = "playing";
        room.Phase = "choosing";

        foreach (var player in players)
        {
            player.Score = 0;
            player.Hand = Enumerable.Range(0, room.Settings.CardsPerPlayer)
                .Select(_ => Draw(room))
                .OrderBy(card => card.Number)
                .ToList();
            player.Ready = false;
        }

        await BroadcastAsync(room, "game_config", new { config = GameConfig(room) });
        await BroadcastAsync(room, "game_start", new { round = room.Round, config = GameConfig(room), players = PublicPlayers(room) });
        await BeginTurnAsync(room);
    }

    private async Task BeginTurnAsync(BullRoom room)
    {
        room.Timer?.Dispose();
        room.Timer = null;
        room.Phase = "choosing";
        room.TurnDeadline = room.Settings.TurnTimeLimit > 0
            ? DateTimeOffset.UtcNow.AddSeconds(room.Settings.TurnTimeLimit)
            : null;
        await BroadcastGameStateAsync(room);
        await BroadcastAsync(room, "turn_start", new
        {
            round = room.Round,
            deadline = room.TurnDeadline?.ToUnixTimeMilliseconds(),
            timeLimit = room.Settings.TurnTimeLimit
        });
        if (room.Settings.TurnTimeLimit > 0)
        {
            room.Timer = new Timer(_ => _ = AutoSubmitAsync(room.Code), null,
                TimeSpan.FromSeconds(room.Settings.TurnTimeLimit), Timeout.InfiniteTimeSpan);
        }
    }

    private async Task AutoSubmitAsync(string roomCode)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_rooms.TryGetValue(roomCode, out var room) || room.Status != "playing" || room.Phase != "choosing") return;
            room.Timer?.Dispose();
            room.Timer = null;
            foreach (var player in ActivePlayers(room))
            {
                await AutoSubmitPlayerUnsafeAsync(room, player);
            }
            await BroadcastGameStateAsync(room);
            if (room.Pending.Count == ActivePlayers(room).Count) await RevealAndResolveAsync(room);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task AutoSubmitPlayerUnsafeAsync(BullRoom room, BullPlayer player)
    {
        if (room.Status != "playing" || room.Phase != "choosing" || player.Spectator ||
            room.Pending.ContainsKey(player.Id) || player.Hand.Count == 0) return;
        var index = Random.Shared.Next(player.Hand.Count);
        var card = player.Hand[index];
        player.Hand.RemoveAt(index);
        room.Pending[player.Id] = new BullPlay(player.Id, card);
        await SendToPlayerAsync(player.Id, "play_card", new { accepted = true, cardNumber = card.Number, automatic = true });
        await BroadcastAsync(room, "auto_play", new { playerId = player.Id, nickname = player.Nickname, avatar = player.Avatar });
    }

    private async Task PlayCardAsync(
        BullRoom room,
        BullPlayer player,
        int cardNumber,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        if (room.Status != "playing" || room.Phase != "choosing" || player.Spectator || room.Pending.ContainsKey(player.Id))
        {
            await SendErrorAsync(socket, "当前阶段不能出牌", cancellationToken);
            return;
        }
        var card = player.Hand.FirstOrDefault(candidate => candidate.Number == cardNumber);
        if (card is null)
        {
            await SendErrorAsync(socket, "该卡牌不在你的手牌中", cancellationToken);
            return;
        }
        player.Hand.Remove(card);
        room.Pending[player.Id] = new BullPlay(player.Id, card);
        await SendAsync(socket, "play_card", new { accepted = true, cardNumber }, cancellationToken);
        await BroadcastGameStateAsync(room);
        if (room.Pending.Count == ActivePlayers(room).Count) await RevealAndResolveAsync(room);
    }

    private async Task RetractCardAsync(BullRoom room, BullPlayer player)
    {
        if (room.Status != "playing" || room.Phase != "choosing" ||
            !room.Pending.Remove(player.Id, out var pending)) return;
        player.Hand.Add(pending.Card);
        player.Hand.Sort((left, right) => left.Number.CompareTo(right.Number));
        await BroadcastAsync(room, "player_retracted", new
        {
            playerId = player.Id,
            nickname = player.Nickname,
            cardNumber = pending.Card.Number
        });
        await BroadcastGameStateAsync(room);
    }

    private async Task RevealAndResolveAsync(BullRoom room)
    {
        room.Timer?.Dispose();
        room.Timer = null;
        room.Phase = "resolving";
        var ordered = room.Pending.Values.OrderBy(play => play.Card.Number).ToList();
        room.ResolutionQueue = new Queue<BullPlay>(ordered);
        room.Revealed = ordered.Select(play =>
        {
            var owner = room.Players[play.PlayerId];
            return new RevealedPlay(play.PlayerId, owner.Nickname, owner.Avatar, play.Card);
        }).ToList();
        room.PlacementEvents.Clear();
        await BroadcastAsync(room, "cards_revealed", new { plays = room.Revealed });
        await BroadcastGameStateAsync(room);
        await ContinueResolutionAsync(room);
    }

    private async Task ContinueResolutionAsync(BullRoom room)
    {
        while (room.ResolutionQueue.Count > 0)
        {
            var play = room.ResolutionQueue.Dequeue();
            if (!room.Players.TryGetValue(play.PlayerId, out var player)) continue;
            var targetRowIndex = WhoIsBullKingGame.FindPlacementRow(room.Rows, play.Card);
            if (targetRowIndex is null)
            {
                room.Phase = "row_choice";
                room.AwaitingChoice = play;
                room.RowChoiceDeadline = room.Settings.RowChoiceTime > 0
                    ? DateTimeOffset.UtcNow.AddSeconds(room.Settings.RowChoiceTime)
                    : null;
                room.RowChoiceTimer?.Dispose();
                room.RowChoiceTimer = null;
                await BroadcastGameStateAsync(room);
                await SendToPlayerAsync(player.Id, "row_choice_required", new { card = play.Card });
                if (room.Settings.RowChoiceTime > 0)
                {
                    room.RowChoiceTimer = new Timer(_ => _ = AutoChooseRowAsync(room.Code, player.Id), null,
                        TimeSpan.FromSeconds(room.Settings.RowChoiceTime), Timeout.InfiniteTimeSpan);
                }
                return;
            }

            var row = room.Rows[targetRowIndex.Value];
            row.Add(play.Card);
            if (row.Count > room.Settings.RowMaxCards)
            {
                var taken = row.Take(room.Settings.RowMaxCards).ToList();
                var penalty = WhoIsBullKingGame.Score(taken);
                player.Score += penalty;
                room.Rows[targetRowIndex.Value] = [play.Card];
                await AddPlacementAsync(room, new PlacementEvent(
                    "overflow", player.Id, player.Nickname, player.Avatar, play.Card, targetRowIndex.Value, taken, penalty));
            }
            else
            {
                await AddPlacementAsync(room, new PlacementEvent(
                    "placed", player.Id, player.Nickname, player.Avatar, play.Card, targetRowIndex.Value, [], 0));
            }
        }
        await FinishRoundAsync(room);
    }

    private async Task ChooseRowAsync(
        BullRoom room,
        BullPlayer player,
        int rowIndex,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        var choice = room.AwaitingChoice;
        if (player.Spectator || room.Phase != "row_choice" || choice is null || choice.PlayerId != player.Id ||
            rowIndex < 0 || rowIndex >= room.Rows.Count)
        {
            await SendErrorAsync(socket, "当前不能选择该行", cancellationToken);
            return;
        }
        room.RowChoiceTimer?.Dispose();
        room.RowChoiceTimer = null;
        room.RowChoiceDeadline = null;
        var taken = room.Rows[rowIndex].ToList();
        var penalty = WhoIsBullKingGame.Score(taken);
        player.Score += penalty;
        room.Rows[rowIndex] = [choice.Card];
        room.AwaitingChoice = null;
        room.Phase = "resolving";
        await AddPlacementAsync(room, new PlacementEvent(
            "manual_take", player.Id, player.Nickname, player.Avatar, choice.Card, rowIndex, taken, penalty));
        await BroadcastGameStateAsync(room);
        await ContinueResolutionAsync(room);
    }

    private async Task AutoChooseRowAsync(string roomCode, string playerId)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_rooms.TryGetValue(roomCode, out var room) || room.Phase != "row_choice" ||
                room.AwaitingChoice?.PlayerId != playerId || !room.Players.TryGetValue(playerId, out var player)) return;
            await AutoChooseRowUnsafeAsync(room, player);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task AutoChooseRowUnsafeAsync(BullRoom room, BullPlayer player)
    {
        if (room.Phase != "row_choice" || room.AwaitingChoice?.PlayerId != player.Id) return;
        room.RowChoiceTimer?.Dispose();
        room.RowChoiceTimer = null;
        room.RowChoiceDeadline = null;
        var rowIndex = Random.Shared.Next(room.Rows.Count);
        var choice = room.AwaitingChoice;
        var taken = room.Rows[rowIndex].ToList();
        var penalty = WhoIsBullKingGame.Score(taken);
        player.Score += penalty;
        room.Rows[rowIndex] = [choice.Card];
        room.AwaitingChoice = null;
        room.Phase = "resolving";
        await AddPlacementAsync(room, new PlacementEvent(
            "manual_take", player.Id, player.Nickname, player.Avatar, choice.Card, rowIndex, taken, penalty));
        await BroadcastGameStateAsync(room);
        await ContinueResolutionAsync(room);
    }

    private async Task AddPlacementAsync(BullRoom room, PlacementEvent placement)
    {
        room.PlacementEvents.Add(placement);
        await BroadcastAsync(room, "resolution_update", new
        {
            rows = room.Rows,
            players = PublicPlayers(room),
            @event = placement
        });
    }

    private async Task FinishRoundAsync(BullRoom room)
    {
        room.Phase = "round_end";
        room.TurnDeadline = null;
        var awaitsConfirmation = !ActivePlayers(room).All(player => player.Hand.Count == 0);
        await BroadcastAsync(room, "round_result", new
        {
            awaitsConfirmation,
            result = new
            {
                round = room.Round,
                plays = room.Revealed,
                events = room.PlacementEvents,
                rows = room.Rows,
                players = PublicPlayers(room)
            }
        });
        if (!awaitsConfirmation)
        {
            await FinishGameAsync(room);
            return;
        }

        ClearRoundResolution(room);
        var resolution = new BullRoundResolution
        {
            Round = room.Round
        };
        foreach (var player in ActivePlayers(room).Where(player => player.Connected))
            resolution.WaitingPlayerIds.Add(player.Id);
        resolution.Timer = new Timer(_ => _ = ExpireRoundResolutionAsync(room.Code, resolution), null,
            TimeSpan.FromSeconds(120), Timeout.InfiniteTimeSpan);
        room.RoundResolution = resolution;

        if (resolution.WaitingPlayerIds.Count == 0)
            await BeginNextRoundAsync(room);
    }

    private async Task CompleteRoundResolutionAsync(BullRoom room, BullPlayer player, int round)
    {
        var resolution = room.RoundResolution;
        if (room.Status != "playing" || room.Phase != "round_end" || resolution is null ||
            resolution.Round != round || !resolution.WaitingPlayerIds.Remove(player.Id)) return;
        if (resolution.WaitingPlayerIds.Count == 0)
            await BeginNextRoundAsync(room);
    }

    private async Task ExpireRoundResolutionAsync(string roomCode, BullRoundResolution expectedResolution)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_rooms.TryGetValue(roomCode, out var room) || room.RoundResolution != expectedResolution ||
                room.Status != "playing" || room.Phase != "round_end") return;
            await BeginNextRoundAsync(room);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task BeginNextRoundAsync(BullRoom room)
    {
        ClearRoundResolution(room);
        room.Round++;
        room.Pending.Clear();
        room.Revealed.Clear();
        room.PlacementEvents.Clear();
        await BeginTurnAsync(room);
    }

    private static void ClearRoundResolution(BullRoom room)
    {
        room.RoundResolution?.Timer?.Dispose();
        room.RoundResolution = null;
    }

    private async Task FinishGameAsync(BullRoom room, string endReason = "completed")
    {
        ClearRematch(room);
        ClearEndVote(room);
        ClearRoundResolution(room);
        room.Status = "finished";
        room.Phase = "finished";
        room.Pending.Clear();
        var previousScore = -1;
        var previousRank = 0;
        var rankings = ActivePlayers(room)
            .OrderBy(player => player.Score)
            .Select((player, index) =>
            {
                var rank = player.Score == previousScore ? previousRank : index + 1;
                previousScore = player.Score;
                previousRank = rank;
                return new { id = player.Id, nickname = player.Nickname, avatar = player.Avatar, score = player.Score, rank };
            }).ToList();
        await BroadcastAsync(room, "game_over", new { rankings, hostId = room.HostId, endReason });
        await BroadcastGameStateAsync(room);
        await BroadcastRoomUpdateAsync(room);
    }

    private async Task RequestEndGameAsync(
        BullRoom room,
        BullPlayer player,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        if (room.Status != "playing" || player.Spectator || !player.Connected)
        {
            await SendErrorAsync(socket, "当前不能发起结束投票", cancellationToken);
            return;
        }
        var now = DateTimeOffset.UtcNow;
        if (room.EndVote is not null && room.EndVote.Deadline > now)
        {
            await SendErrorAsync(socket, "已有正在进行的结束投票", cancellationToken);
            return;
        }
        if (player.EndRequestCooldownUntil is { } cooldown && cooldown > now)
        {
            await SendErrorAsync(socket, "请等待当前冷却结束后再发起投票", cancellationToken);
            return;
        }

        ClearEndVote(room);
        var deadline = now.AddSeconds(RealtimePolicy.EndVoteSeconds);
        var vote = new BullEndVote
        {
            InitiatorId = player.Id,
            Deadline = deadline
        };
        vote.ApprovedPlayerIds.Add(player.Id);
        vote.Timer = new Timer(_ => _ = ExpireEndVoteAsync(room.Code, vote), null,
            TimeSpan.FromSeconds(RealtimePolicy.EndVoteSeconds), Timeout.InfiniteTimeSpan);
        room.EndVote = vote;
        player.EndRequestCooldownUntil = deadline;

        if (HasEveryOnlineEndVoteApproval(room))
        {
            await FinishGameAsync(room, "vote");
            return;
        }
        await BroadcastEndVoteAsync(room, "结束本局投票已发起");
    }

    private async Task VoteEndGameAsync(
        BullRoom room,
        BullPlayer player,
        bool approve,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        var vote = room.EndVote;
        if (room.Status != "playing" || player.Spectator || !player.Connected ||
            vote is null || vote.Deadline <= DateTimeOffset.UtcNow)
        {
            await SendErrorAsync(socket, "当前没有可参与的结束投票", cancellationToken);
            return;
        }
        if (vote.ApprovedPlayerIds.Contains(player.Id))
        {
            await SendErrorAsync(socket, "你已经同意了本次投票", cancellationToken);
            return;
        }
        if (!approve)
        {
            ClearEndVote(room);
            await BroadcastAsync(room, "end_vote_cancelled", new { message = $"{player.Nickname}拒绝结束，本局继续" });
            await BroadcastGameStateAsync(room);
            return;
        }

        vote.ApprovedPlayerIds.Add(player.Id);
        if (HasEveryOnlineEndVoteApproval(room))
        {
            await FinishGameAsync(room, "vote");
            return;
        }
        await BroadcastEndVoteAsync(room, $"{player.Nickname}已同意结束本局");
    }

    private async Task ExpireEndVoteAsync(string roomCode, BullEndVote expectedVote)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_rooms.TryGetValue(roomCode, out var room) || room.EndVote != expectedVote ||
                expectedVote.Deadline > DateTimeOffset.UtcNow) return;
            ClearEndVote(room);
            await BroadcastAsync(room, "end_vote_cancelled", new { message = "结束投票已超时，本局继续" });
            await BroadcastGameStateAsync(room);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task BroadcastEndVoteAsync(BullRoom room, string message)
    {
        await BroadcastAsync(room, "end_vote_changed", new { vote = EndVoteView(room), message });
        await BroadcastGameStateAsync(room);
    }

    private static bool HasEveryOnlineEndVoteApproval(BullRoom room) =>
        room.EndVote is not null && RealtimePolicy.HasUnanimousApproval(
            ActivePlayers(room).Where(player => player.Connected).Select(player => player.Id),
            room.EndVote.ApprovedPlayerIds);

    private static object? EndVoteView(BullRoom room)
    {
        var vote = room.EndVote;
        if (vote is null) return null;
        return new
        {
            initiatorId = vote.InitiatorId,
            initiatorNickname = room.Players.GetValueOrDefault(vote.InitiatorId)?.Nickname ?? "玩家",
            deadline = vote.Deadline.ToUnixTimeMilliseconds(),
            approvedPlayerIds = vote.ApprovedPlayerIds,
            players = ActivePlayers(room).Select(player => new
            {
                id = player.Id,
                nickname = player.Nickname,
                avatar = player.Avatar,
                connected = player.Connected
            }).ToArray()
        };
    }

    private static void ClearEndVote(BullRoom room)
    {
        room.EndVote?.Timer?.Dispose();
        room.EndVote = null;
    }

    private async Task RequestRematchAsync(
        BullRoom room,
        BullPlayer player,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        if (room.Status != "finished" || room.HostId != player.Id)
        {
            await SendErrorAsync(socket, "只有房主可以发起再来一局", cancellationToken);
            return;
        }
        if (room.Rematch is not null)
        {
            await SendErrorAsync(socket, "再来一局正在等待确认", cancellationToken);
            return;
        }
        var participants = ActivePlayers(room).Where(candidate => candidate.Connected).ToList();
        if (participants.Count < MinPlayers)
        {
            await SendErrorAsync(socket, "房间人数不足，无法再来一局", cancellationToken);
            return;
        }

        var request = new RematchRequest
        {
            InitiatorId = player.Id,
            Participants = participants.Select(candidate => new RematchParticipant(
                candidate.Id, candidate.Nickname, candidate.Avatar)).ToList(),
            Deadline = DateTimeOffset.UtcNow.AddSeconds(60)
        };
        request.Responses[player.Id] = true;
        room.Rematch = request;
        request.Timer = new Timer(_ => _ = CancelRematchLaterAsync(room.Code, request), null,
            TimeSpan.FromSeconds(60), Timeout.InfiniteTimeSpan);

        foreach (var participant in participants)
        {
            await SendToPlayerAsync(participant.Id, "rematch_requested", new
            {
                hostId = player.Id,
                hostNickname = player.Nickname,
                deadline = request.Deadline.ToUnixTimeMilliseconds(),
                responses = RematchResponses(request),
                requiresResponse = participant.Id != player.Id
            });
        }
    }

    private async Task RespondToRematchAsync(
        BullRoom room,
        BullPlayer player,
        bool agree,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        var request = room.Rematch;
        if (room.Status != "finished" || request is null ||
            request.InitiatorId == player.Id || request.Responses.ContainsKey(player.Id) ||
            request.Participants.All(participant => participant.Id != player.Id))
        {
            await SendErrorAsync(socket, "当前没有需要你确认的再来一局请求", cancellationToken);
            return;
        }
        request.Responses[player.Id] = agree;
        await BroadcastAsync(room, "rematch_progress", new
        {
            confirmed = request.Responses.Count,
            total = request.Participants.Count,
            responses = RematchResponses(request)
        });
        if (!agree)
        {
            await CancelRematchAsync(room, $"{player.Nickname}拒绝了再来一局");
            return;
        }
        if (request.Participants.Any(participant => !room.Players.ContainsKey(participant.Id)))
        {
            await CancelRematchAsync(room, "确认期间有玩家离开，再来一局已取消");
            return;
        }
        if (request.Participants.Any(participant => request.Responses.GetValueOrDefault(participant.Id) != true)) return;

        ClearRematch(room);
        ResetGame(room);
        await BroadcastAsync(room, "rematch_accepted", new { message = "全员同意，已返回房间等待页" });
        await BroadcastRoomUpdateAsync(room, "全员同意再来一局，请重新准备");
    }

    private async Task CancelRematchLaterAsync(string roomCode, RematchRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            if (_rooms.TryGetValue(roomCode, out var room) && room.Rematch == request)
                await CancelRematchAsync(room, "有人未在 60 秒内确认，再来一局已取消");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task CancelRematchAsync(BullRoom room, string reason)
    {
        if (room.Rematch is null) return;
        var responses = RematchResponses(room.Rematch);
        ClearRematch(room);
        await BroadcastAsync(room, "rematch_cancelled", new { reason, responses });
    }

    private static object[] RematchResponses(RematchRequest request) => request.Participants.Select(participant => (object)new
    {
        id = participant.Id,
        nickname = participant.Nickname,
        avatar = participant.Avatar,
        status = request.Responses.TryGetValue(participant.Id, out var response)
            ? response ? "agreed" : "rejected"
            : "pending"
    }).ToArray();

    private static void ClearRematch(BullRoom room)
    {
        room.Rematch?.Timer?.Dispose();
        room.Rematch = null;
    }

    private async Task InteractAsync(
        BullRoom room,
        BullPlayer player,
        JsonElement root,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        var targetId = GetString(root, "to");
        var item = GetString(root, "item");
        if (room.Status != "playing" || player.Spectator || !player.Connected || targetId == player.Id ||
            !room.Players.TryGetValue(targetId, out var target) || !target.Connected ||
            !InteractionItems.Contains(item))
        {
            await SendErrorAsync(socket, "互动请求无效", cancellationToken);
            return;
        }
        await BroadcastAsync(room, "player_interact", new
        {
            from = player.Id,
            to = target.Id,
            item,
            sender = new { id = player.Id, nickname = player.Nickname, avatar = player.Avatar },
            target = new { id = target.Id, nickname = target.Nickname, avatar = target.Avatar }
        });
    }

    private async Task DisconnectAsync(WebSocket socket, string playerId)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_connections.TryGetValue(playerId, out var current) || current != socket) return;
            _connections.Remove(playerId);
            var room = FindRoomByPlayer(playerId);
            if (room is not null && room.Players.TryGetValue(playerId, out var player))
            {
                player.Connected = false;
                await BroadcastRoomUpdateAsync(room, $"{player.Nickname}连接已断开，等待重连");
                if (room.Status == "playing")
                {
                    if (room.EndVote is not null && HasEveryOnlineEndVoteApproval(room))
                        await FinishGameAsync(room, "vote");
                    else if (room.RoundResolution is not null)
                    {
                        room.RoundResolution.WaitingPlayerIds.Remove(playerId);
                        if (room.RoundResolution.WaitingPlayerIds.Count == 0)
                            await BeginNextRoundAsync(room);
                        else
                            await BroadcastGameStateAsync(room);
                    }
                    else
                        await BroadcastGameStateAsync(room);
                }
                else if (room.Rematch is not null)
                {
                    await CancelRematchAsync(room, $"{player.Nickname}连接已断开，再来一局已取消");
                }
            }
            if (_disconnectTimers.Remove(playerId, out var previousTimer))
            {
                previousTimer.Cancel();
                previousTimer.Dispose();
            }
            var timer = new CancellationTokenSource();
            _disconnectTimers[playerId] = timer;
            _ = RemoveDisconnectedPlayerLaterAsync(playerId, timer);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RemoveDisconnectedPlayerLaterAsync(string playerId, CancellationTokenSource timer)
    {
        try
        {
            while (!timer.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(RealtimePolicy.ReconnectGraceSeconds), timer.Token);
                await _gate.WaitAsync(timer.Token);
                try
                {
                    if (_connections.ContainsKey(playerId) ||
                        !_disconnectTimers.TryGetValue(playerId, out var current) || current != timer) return;
                    var room = FindRoomByPlayer(playerId);
                    if (room?.Status == "playing" &&
                        room.Players.TryGetValue(playerId, out var player) && !player.Spectator)
                    {
                        if (room.Phase == "choosing")
                        {
                            await AutoSubmitPlayerUnsafeAsync(room, player);
                            await BroadcastGameStateAsync(room);
                            if (room.Pending.Count == ActivePlayers(room).Count)
                                await RevealAndResolveAsync(room);
                        }
                        else if (room.Phase == "row_choice" && room.AwaitingChoice?.PlayerId == player.Id)
                        {
                            await AutoChooseRowUnsafeAsync(room, player);
                        }
                        continue;
                    }
                    _disconnectTimers.Remove(playerId);
                    await RemovePlayerAsync(playerId, false);
                    return;
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            timer.Dispose();
        }
    }

    private async Task RemovePlayerAsync(string playerId, bool explicitExit)
    {
        var room = FindRoomByPlayer(playerId);
        if (room is null || !room.Players.Remove(playerId, out var leaving)) return;
        if (room.Rematch is not null)
            await CancelRematchAsync(room, $"{leaving.Nickname}离开了房间，再来一局已取消");
        if (room.Players.Count == 0)
        {
            room.Timer?.Dispose();
            room.RowChoiceTimer?.Dispose();
            ClearRematch(room);
            ClearEndVote(room);
            ClearRoundResolution(room);
            _rooms.Remove(room.Code);
            _roomCodes.Release(room.Code, GameTypeIds.WhoIsBullKing);
            return;
        }
        if (room.HostId == playerId) room.HostId = ActivePlayers(room).FirstOrDefault()?.Id ?? room.Players.Values.First().Id;
        var notice = $"{leaving.Nickname}{(explicitExit ? "已退出房间" : "连接已断开")}";
        await BroadcastRoomUpdateAsync(room, notice);
        if (room.Status == "playing") await BroadcastGameStateAsync(room);
    }

    private void ResetGame(BullRoom room)
    {
        room.Timer?.Dispose();
        room.RowChoiceTimer?.Dispose();
        room.Timer = null;
        room.RowChoiceTimer = null;
        ClearRematch(room);
        ClearEndVote(room);
        ClearRoundResolution(room);
        room.Status = "lobby";
        room.Phase = "lobby";
        room.Deck.Clear();
        room.Rows.Clear();
        room.Pending.Clear();
        room.ResolutionQueue.Clear();
        room.AwaitingChoice = null;
        room.Revealed.Clear();
        room.PlacementEvents.Clear();
        room.Round = 0;
        room.TurnDeadline = null;
        room.RowChoiceDeadline = null;
        foreach (var player in room.Players.Values)
        {
            player.Ready = false;
            player.Hand.Clear();
            player.Score = 0;
            player.Spectator = false;
            player.EndRequestCooldownUntil = null;
        }
    }

    private async Task BroadcastRoomUpdateAsync(BullRoom room, string notice = "") =>
        await BroadcastAsync(room, "room_update", new
        {
            room = new
            {
                code = room.Code,
                hasPassword = false,
                status = room.Status,
                hostId = room.HostId,
                players = PublicPlayers(room),
                canStart = CanStart(room),
                roomSettings = room.Settings
            },
            notice
        });

    private async Task BroadcastGameStateAsync(BullRoom room)
    {
        foreach (var player in room.Players.Values)
            await SendToPlayerAsync(player.Id, "game_state", new { game = GameState(room, player) });
    }

    private async Task BroadcastAsync(BullRoom room, string type, object payload)
    {
        foreach (var player in room.Players.Values)
            await SendToPlayerAsync(player.Id, type, payload);
    }

    private async Task SendToPlayerAsync(string playerId, string type, object payload)
    {
        if (_connections.TryGetValue(playerId, out var socket))
            await SendAsync(socket, type, payload, CancellationToken.None);
    }

    private static async Task SendAsync(WebSocket socket, string type, object payload, CancellationToken cancellationToken)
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

    private static Task SendErrorAsync(WebSocket socket, string message, CancellationToken cancellationToken) =>
        SendAsync(socket, "error", new { message }, cancellationToken);

    private static Dictionary<string, object?> MergeEnvelope(string type, object payload)
    {
        var result = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["serverTimeUtc"] = DateTimeOffset.UtcNow
        };
        var element = JsonSerializer.SerializeToElement(payload, JsonDefaults.Options);
        foreach (var property in element.EnumerateObject()) result[property.Name] = property.Value.Clone();
        return result;
    }

    private static async Task<string?> ReceiveTextAsync(WebSocket socket, byte[] buffer, CancellationToken cancellationToken)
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
                await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "连接已被新页面替代", CancellationToken.None);
        }
        catch (WebSocketException)
        {
        }
    }

    private BullRoom? FindRoomByPlayer(string playerId) =>
        _rooms.Values.FirstOrDefault(room => room.Players.ContainsKey(playerId));

    private static BullPlayer NewPlayer(GuestIdentity identity) => new()
    {
        Id = identity.PlayerId,
        Nickname = identity.Name,
        Avatar = identity.AvatarId,
        Connected = true
    };

    private static List<BullPlayer> ActivePlayers(BullRoom room) => room.Players.Values.Where(player => !player.Spectator).ToList();

    private static bool CanStart(BullRoom room)
    {
        var players = ActivePlayers(room);
        return room.Status == "lobby" && players.Count >= MinPlayers &&
               players.All(player => player.Connected && player.Ready) &&
               room.Settings.InitialRows + players.Count * room.Settings.CardsPerPlayer <= TotalCards;
    }

    private static object[] PublicPlayers(BullRoom room) => room.Players.Values.Select(player => (object)new
    {
        id = player.Id,
        nickname = player.Nickname,
        avatar = player.Avatar,
        ready = player.Ready,
        score = player.Score,
        submitted = room.Pending.ContainsKey(player.Id),
        handCount = player.Hand.Count,
        isHost = player.Id == room.HostId,
        isSpectator = player.Spectator,
        connected = player.Connected
    }).ToArray();

    private static object GameState(BullRoom room, BullPlayer player) => new
    {
        roomCode = room.Code,
        status = room.Status,
        phase = room.Phase,
        round = room.Round,
        turnDeadline = room.TurnDeadline?.ToUnixTimeMilliseconds(),
        rowChoiceDeadline = room.RowChoiceDeadline?.ToUnixTimeMilliseconds(),
        rows = room.Rows,
        players = PublicPlayers(room),
        ownHand = player.Hand,
        ownPendingCard = room.Pending.GetValueOrDefault(player.Id)?.Card,
        choicePlayerId = room.AwaitingChoice?.PlayerId,
        revealedPlays = room.Revealed,
        placementEvents = room.PlacementEvents,
        endVote = EndVoteView(room)
    };

    private static object ClientConfig() => new
    {
        totalCards = TotalCards,
        cardsPerPlayer = 10,
        initialRows = 4,
        rowMaxCards = 5,
        minPlayers = MinPlayers,
        maxPlayers = MaxPlayers,
        turnTimeLimit = 60,
        rowChoiceTime = 30,
        soundEnabled = true,
        enableParticles = true,
        bullsByNumber = new
        {
            @default = 1,
            multiples = new[] { new { divisor = 11, bulls = 5 }, new { divisor = 10, bulls = 3 }, new { divisor = 5, bulls = 2 } },
            overrides = new Dictionary<string, int> { ["55"] = 7 }
        },
        roomCodeLength = 6,
        nicknameMaxLength = 20,
        passwordMaxLength = 0,
        rematchResponseTimeout = 60,
        endVoteSeconds = RealtimePolicy.EndVoteSeconds,
        reconnectGraceSeconds = RealtimePolicy.ReconnectGraceSeconds,
        heartbeatSeconds = RealtimePolicy.HeartbeatSeconds,
        connectionTimeoutSeconds = RealtimePolicy.ConnectionTimeoutSeconds,
        maximumReconnectDelaySeconds = RealtimePolicy.MaximumReconnectDelaySeconds
    };

    private static object BullsConfiguration() => new
    {
        @default = 1,
        multiples = new[] { new { divisor = 11, bulls = 5 }, new { divisor = 10, bulls = 3 }, new { divisor = 5, bulls = 2 } },
        overrides = new Dictionary<string, int> { ["55"] = 7 }
    };

    private static object GameConfig(BullRoom room) => new
    {
        totalCards = TotalCards,
        minPlayers = MinPlayers,
        maxPlayers = MaxPlayers,
        bullsByNumber = BullsConfiguration(),
        room.Settings.CardsPerPlayer,
        room.Settings.InitialRows,
        room.Settings.RowMaxCards,
        room.Settings.TurnTimeLimit,
        room.Settings.RowChoiceTime,
        room.Settings.AllowSpectators
    };

    private static BullCard Draw(BullRoom room)
    {
        var card = room.Deck[0];
        room.Deck.RemoveAt(0);
        return card;
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var result) ? result : int.MinValue;
    private static bool GetBoolean(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}

public sealed record BullSettings(
    int CardsPerPlayer = 10,
    int InitialRows = 4,
    int RowMaxCards = 5,
    int TurnTimeLimit = 60,
    int RowChoiceTime = 30,
    bool AllowSpectators = true);
public sealed record BullPlay(string PlayerId, BullCard Card);
public sealed record RevealedPlay(string PlayerId, string Nickname, string Avatar, BullCard Card);
public sealed record PlacementEvent(
    string Kind,
    string PlayerId,
    string Nickname,
    string Avatar,
    BullCard Card,
    int RowIndex,
    IReadOnlyList<BullCard> TakenCards,
    int Penalty);
public sealed record RematchParticipant(string Id, string Nickname, string Avatar);

public sealed class RematchRequest
{
    public required string InitiatorId { get; init; }
    public required List<RematchParticipant> Participants { get; init; }
    public required DateTimeOffset Deadline { get; init; }
    public Dictionary<string, bool> Responses { get; } = [];
    public Timer? Timer { get; set; }
}

public sealed class BullPlayer
{
    public required string Id { get; init; }
    public required string Nickname { get; set; }
    public required string Avatar { get; set; }
    public bool Ready { get; set; }
    public bool Connected { get; set; }
    public int Score { get; set; }
    public bool Spectator { get; set; }
    public DateTimeOffset? EndRequestCooldownUntil { get; set; }
    public List<BullCard> Hand { get; set; } = [];
}

public sealed class BullRoom
{
    public required string Code { get; init; }
    public required string HostId { get; set; }
    public required Dictionary<string, BullPlayer> Players { get; init; }
    public string Status { get; set; } = "lobby";
    public string Phase { get; set; } = "lobby";
    public BullSettings Settings { get; set; } = new();
    public List<BullCard> Deck { get; set; } = [];
    public List<List<BullCard>> Rows { get; set; } = [];
    public Dictionary<string, BullPlay> Pending { get; } = [];
    public Queue<BullPlay> ResolutionQueue { get; set; } = [];
    public BullPlay? AwaitingChoice { get; set; }
    public List<RevealedPlay> Revealed { get; set; } = [];
    public List<PlacementEvent> PlacementEvents { get; } = [];
    public int Round { get; set; }
    public DateTimeOffset? TurnDeadline { get; set; }
    public DateTimeOffset? RowChoiceDeadline { get; set; }
    public Timer? Timer { get; set; }
    public Timer? RowChoiceTimer { get; set; }
    public RematchRequest? Rematch { get; set; }
    public BullEndVote? EndVote { get; set; }
    public BullRoundResolution? RoundResolution { get; set; }
}

public sealed class BullEndVote
{
    public required string InitiatorId { get; init; }
    public required DateTimeOffset Deadline { get; init; }
    public HashSet<string> ApprovedPlayerIds { get; } = new(StringComparer.Ordinal);
    public Timer? Timer { get; set; }
}

public sealed class BullRoundResolution
{
    public required int Round { get; init; }
    public HashSet<string> WaitingPlayerIds { get; } = new(StringComparer.Ordinal);
    public Timer? Timer { get; set; }
}
