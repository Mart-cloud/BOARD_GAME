using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using BoardGame.Server;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

RoomIdleMaintenanceClosesRoom();
Console.WriteLine("PASS  idle room closed after ten minutes");
TestRoomHarnessControlsCards();
Console.WriteLine("PASS  local test room controls cards and turns");
GameEventsRemainPublicWithoutDrawPlayabilityHints();
Console.WriteLine("PASS  public game events include UNO without draw playability hints");
SocialInteractionsValidateKindsAndCooldown();
Console.WriteLine("PASS  social interactions validate kinds without changing game state");
DisconnectedPlayersDoNotBlockEndVote();
Console.WriteLine("PASS  disconnected players do not block end-match votes");
NewAvatarIdsAreAccepted();
Console.WriteLine("PASS  new animal avatars are accepted by the server catalog");

var baseUrl = args.FirstOrDefault() ?? "http://127.0.0.1:5080";
var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
var suffix = Guid.NewGuid().ToString("N")[..6];

using (var shellResponse = await http.GetAsync("/"))
{
    shellResponse.EnsureSuccessStatusCode();
    var shell = await shellResponse.Content.ReadAsStringAsync();
    if (shellResponse.Headers.CacheControl?.NoStore != true ||
        !shell.Contains("/styles.css?v=20260807.1", StringComparison.Ordinal) ||
        !shell.Contains("/app.js?v=20260807.1", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("The Web shell was cacheable or referenced unversioned assets.");
    }
}
Console.WriteLine("PASS  Web shell disables stale caches and references versioned assets");

var hostIdentity = await CreateGuestAsync(http, $"房主-{suffix}", "cat");
var guestIdentity = await CreateGuestAsync(http, $"玩家-{suffix}", "shark");
await using var host = await TestClient.ConnectAsync(baseUrl, hostIdentity);
await using var guest = await TestClient.ConnectAsync(baseUrl, guestIdentity);

var hostReady = await host.ExpectAsync(root => TypeOf(root) == "connection.ready", "host connection.ready");
var guestReady = await guest.ExpectAsync(root => TypeOf(root) == "connection.ready", "guest connection.ready");
if (!HasClockMetadata(hostReady) || !HasClockMetadata(guestReady))
{
    throw new InvalidOperationException("Connection metadata did not include the server clock and Web client version.");
}
Console.WriteLine("PASS  connections receive server clock and Web client version metadata");

await host.SendAsync("room.create", new { maxPlayers = 10 });
var hostRoom = await host.ExpectAsync(
    root => TypeOf(root) == "room.snapshot",
    "host room snapshot after create");
var roomCode = hostRoom.GetProperty("payload").GetProperty("code").GetString()
    ?? throw new InvalidOperationException("Room code was missing.");
if (hostRoom.GetProperty("payload").GetProperty("maxPlayers").GetInt32() != 10 ||
    AvatarOf(hostRoom, hostIdentity.PlayerId) != "cat" ||
    !HasClockMetadata(hostRoom))
{
    throw new InvalidOperationException("Ten-player capacity or host avatar was not preserved.");
}
Console.WriteLine($"PASS  created room {roomCode}");

await guest.SendAsync("room.join", new { code = roomCode });
var joined = await guest.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" && PlayerCount(root) == 2,
    "guest room snapshot after join");
await host.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" && PlayerCount(root) == 2,
    "host sees joined guest");
if (AvatarOf(joined, guestIdentity.PlayerId) != "shark")
{
    throw new InvalidOperationException("Guest avatar was not propagated to the room.");
}
Console.WriteLine("PASS  second player joined");

var hostSeat = SeatOf(joined, hostIdentity.PlayerId);
var guestSeat = SeatOf(joined, guestIdentity.PlayerId);
await guest.SendAsync("room.changeSeat", new { seatIndex = hostSeat });
await guest.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            SeatOf(root, guestIdentity.PlayerId) == hostSeat &&
            SeatOf(root, hostIdentity.PlayerId) == guestSeat,
    "players swapped seats");
Console.WriteLine("PASS  waiting players swapped seats");

await host.SendAsync("room.ready", new { ready = true });
await guest.SendAsync("room.ready", new { ready = true });
await host.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" && ReadyCount(root) == 2,
    "both players ready");
Console.WriteLine("PASS  both players ready");

await host.SendAsync("room.start", new { });
var started = await host.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            root.GetProperty("payload").GetProperty("status").GetString() == "playing",
    "match started");
var game = started.GetProperty("payload").GetProperty("game");
if (game.GetProperty("pendingDrawCount").GetInt32() != 0 ||
    game.GetProperty("mustPlayAfterPenalty").GetBoolean() ||
    game.GetProperty("hasDrawnThisTurn").GetBoolean() ||
    game.GetProperty("unoAnnouncementMilliseconds").GetInt32() != 2304 ||
    game.GetProperty("turnSeconds").GetInt32() <= 0 ||
    game.GetProperty("turnStartsUtc").GetDateTimeOffset() >
        game.GetProperty("turnDeadlineUtc").GetDateTimeOffset())
{
    throw new InvalidOperationException("A new match returned invalid draw or timing state.");
}
var currentPlayerId = game.GetProperty("currentPlayerId").GetString();
var startingVersion = game.GetProperty("version").GetInt64();
Console.WriteLine("PASS  match started with private hands");

await host.SendAsync("game.socialInteraction", new
{
    targetPlayerId = guestIdentity.PlayerId,
    kind = "tomato"
});
var hostInteraction = await host.ExpectAsync(
    root => TypeOf(root) == "game.socialInteraction",
    "host receives social interaction broadcast");
var guestInteraction = await guest.ExpectAsync(
    root => TypeOf(root) == "game.socialInteraction",
    "guest receives social interaction broadcast");
foreach (var interactionMessage in new[] { hostInteraction, guestInteraction })
{
    var interaction = interactionMessage.GetProperty("payload");
    if (interaction.GetProperty("kind").GetString() != "tomato" ||
        interaction.GetProperty("senderPlayerId").GetString() != hostIdentity.PlayerId ||
        interaction.GetProperty("targetPlayerId").GetString() != guestIdentity.PlayerId)
    {
        throw new InvalidOperationException("Social interaction payload was not broadcast intact.");
    }
}
Console.WriteLine("PASS  social interaction broadcast reached every player");

await host.SendAsync("game.socialInteraction", new
{
    targetPlayerId = hostIdentity.PlayerId,
    kind = "egg"
});
await host.ExpectAsync(
    root => TypeOf(root) == "command.error" &&
            root.GetProperty("payload").GetProperty("code").GetString() == "interaction_self_target",
    "self-targeted social interaction rejected");
Console.WriteLine("PASS  social interaction rejected self targeting");

var currentClient = currentPlayerId == hostIdentity.PlayerId ? host : guest;
await currentClient.SendAsync("game.draw", new { expectedVersion = startingVersion });
var advanced = await currentClient.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            root.GetProperty("payload").TryGetProperty("game", out var drawnGame) &&
            drawnGame.ValueKind == JsonValueKind.Object &&
            drawnGame.GetProperty("version").GetInt64() > startingVersion &&
            drawnGame.GetProperty("currentPlayerId").GetString() == currentPlayerId &&
            drawnGame.GetProperty("hasDrawnThisTurn").GetBoolean(),
    "game version advanced after draw");
var newVersion = advanced.GetProperty("payload").GetProperty("game").GetProperty("version").GetInt64();
var otherClient = ReferenceEquals(currentClient, host) ? guest : host;
var otherDrawSnapshot = await otherClient.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            root.GetProperty("payload").GetProperty("game").GetProperty("version").GetInt64() == newVersion,
    "other player snapshot after draw");
var currentEvents = EventNames(advanced);
var otherEvents = EventNames(otherDrawSnapshot);
if (!currentEvents.Contains("card_drawn") || !otherEvents.Contains("card_drawn") ||
    currentEvents.Contains("drawn_card_playable") || currentEvents.Contains("drawn_card_unplayable") ||
    otherEvents.Contains("drawn_card_playable") || otherEvents.Contains("drawn_card_unplayable"))
{
    throw new InvalidOperationException("Obsolete drawn-card playability hints were still sent.");
}
Console.WriteLine("PASS  normal draw sent no drawn-card playability hint");
Console.WriteLine($"PASS  normal draw kept the turn with all legal cards available ({startingVersion} -> {newVersion})");

await currentClient.SendAsync("game.pass", new { expectedVersion = newVersion });
var passed = await currentClient.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            root.GetProperty("payload").TryGetProperty("game", out var passedGame) &&
            passedGame.ValueKind == JsonValueKind.Object &&
            passedGame.GetProperty("version").GetInt64() > newVersion &&
            passedGame.GetProperty("currentPlayerId").GetString() != currentPlayerId &&
            !passedGame.GetProperty("hasDrawnThisTurn").GetBoolean(),
    "pass after drawing advanced the turn");
Console.WriteLine("PASS  passing after a normal draw advanced the turn");

var passedGame = passed.GetProperty("payload").GetProperty("game");
var passedVersion = passedGame.GetProperty("version").GetInt64();
var voter = ReferenceEquals(currentClient, host) ? guest : host;
await currentClient.SendAsync("game.requestEnd", new { expectedVersion = passedVersion });
var voteStarted = await currentClient.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            root.GetProperty("payload").GetProperty("game").TryGetProperty("endVote", out var vote) &&
            vote.ValueKind == JsonValueKind.Object &&
            vote.GetProperty("approvedPlayerIds").GetArrayLength() == 1,
    "end-match vote started with initiator approval");
var voteVersion = voteStarted.GetProperty("payload").GetProperty("game").GetProperty("version").GetInt64();
Console.WriteLine("PASS  end-match vote started with initiator approval");

await voter.SendAsync("game.voteEnd", new { approve = true, expectedVersion = voteVersion });
var finished = await voter.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            root.GetProperty("payload").GetProperty("status").GetString() == "finished" &&
            root.GetProperty("payload").GetProperty("game").GetProperty("endReason").GetString() == "vote" &&
            IsNullOrMissing(root.GetProperty("payload").GetProperty("game"), "winnerId"),
    "unanimous end vote finished without a winner");
Console.WriteLine("PASS  unanimous end vote finished without a winner");

if (ReadyCount(finished) != 0)
{
    throw new InvalidOperationException("Players remained ready after the match finished.");
}
var finishedMatchId = finished.GetProperty("payload").GetProperty("game").GetProperty("matchId").GetString();
Console.WriteLine("PASS  finished match reset every player's ready state");

await host.SendAsync("room.ready", new { ready = true });
await host.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" && ReadyCount(root) == 1,
    "host ready after match");
await host.SendAsync("room.start", new { });
await host.ExpectAsync(
    root => TypeOf(root) == "command.error" &&
            root.GetProperty("payload").GetProperty("code").GetString() == "players_not_ready",
    "start rejected until every player is ready");
Console.WriteLine("PASS  host cannot restart until every player is ready");

await guest.SendAsync("room.ready", new { ready = true });
await host.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" && ReadyCount(root) == 2,
    "both players ready after match");
await host.SendAsync("room.start", new { });
await host.ExpectAsync(
    root => TypeOf(root) == "room.snapshot" &&
            root.GetProperty("payload").GetProperty("status").GetString() == "playing" &&
            root.GetProperty("payload").GetProperty("game").GetProperty("matchId").GetString() != finishedMatchId,
    "new match started after every player readied again");
Console.WriteLine("PASS  host started a new match after every player readied again");

Console.WriteLine("\n20/20 integration checks passed.");
return 0;

static async Task<GuestIdentity> CreateGuestAsync(HttpClient http, string name, string avatarId)
{
    using var response = await http.PostAsync(
        "/api/guest",
        new StringContent(JsonSerializer.Serialize(new { name, avatarId }), Encoding.UTF8, "application/json"));
    response.EnsureSuccessStatusCode();
    var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    return new GuestIdentity(
        json.RootElement.GetProperty("playerId").GetString()!,
        json.RootElement.GetProperty("token").GetString()!,
        json.RootElement.GetProperty("avatarId").GetString()!);
}

static string? TypeOf(JsonElement root) => root.TryGetProperty("type", out var value) ? value.GetString() : null;

static bool HasClockMetadata(JsonElement root) =>
    root.TryGetProperty("serverTimeUtc", out var serverTime) &&
    serverTime.ValueKind == JsonValueKind.String &&
    DateTimeOffset.TryParse(serverTime.GetString(), out _) &&
    root.TryGetProperty("webClientVersion", out var version) &&
    version.GetString() == "20260807.1";

static HashSet<string> EventNames(JsonElement root) =>
    root.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array
        ? events.EnumerateArray()
            .Where(eventName => eventName.ValueKind == JsonValueKind.String)
            .Select(eventName => eventName.GetString()!)
            .ToHashSet(StringComparer.Ordinal)
        : [];

static int PlayerCount(JsonElement root) =>
    root.GetProperty("payload").GetProperty("players").GetArrayLength();

static int ReadyCount(JsonElement root) =>
    root.GetProperty("payload").GetProperty("players").EnumerateArray().Count(player => player.GetProperty("ready").GetBoolean());

static int SeatOf(JsonElement root, string playerId) =>
    root.GetProperty("payload").GetProperty("players").EnumerateArray()
        .Single(player => player.GetProperty("playerId").GetString() == playerId)
        .GetProperty("seatIndex").GetInt32();

static string? AvatarOf(JsonElement root, string playerId) =>
    root.GetProperty("payload").GetProperty("players").EnumerateArray()
        .Single(player => player.GetProperty("playerId").GetString() == playerId)
        .GetProperty("avatarId").GetString();

static bool IsNullOrMissing(JsonElement element, string propertyName) =>
    !element.TryGetProperty(propertyName, out var value) || value.ValueKind == JsonValueKind.Null;

static void NewAvatarIdsAreAccepted()
{
    foreach (var avatarId in new[] { "capybara", "penguin", "rabbit", "cockroach" })
    {
        if (AvatarCatalog.Normalize(avatarId) != avatarId)
        {
            throw new InvalidOperationException($"Avatar {avatarId} was not accepted by the server catalog.");
        }
    }
}

static void RoomIdleMaintenanceClosesRoom()
{
    var contentRoot = Path.Combine(AppContext.BaseDirectory, $"idle-room-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(contentRoot);
    try
    {
        var environment = new TestWebHostEnvironment(contentRoot);
        var store = new FileStore(environment);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Game:RoomIdleMinutes"] = "10"
            })
            .Build();
        var rooms = new RoomService(store, configuration, NullLogger<RoomService>.Instance);
        var guest = new BoardGame.Server.GuestIdentity
        {
            PlayerId = "idle-player",
            Token = "idle-token",
            Name = "Idle Player",
            LastSeenUtc = DateTimeOffset.UtcNow
        };

        var created = rooms.CreateRoom(guest, 4);
        if (!created.Success || created.RoomCode is null)
        {
            throw new InvalidOperationException("Failed to create idle-room test fixture.");
        }

        var activity = DateTimeOffset.UtcNow;
        var early = rooms.ProcessMaintenance(activity.AddMinutes(9));
        if (early.ClosedRooms.Count != 0 || rooms.GetRoomCode(guest.PlayerId) != created.RoomCode)
        {
            throw new InvalidOperationException("Room closed before the ten-minute idle limit.");
        }

        var expired = rooms.ProcessMaintenance(activity.AddMinutes(11));
        if (expired.ClosedRooms.Count != 1 ||
            expired.ClosedRooms[0].RoomCode != created.RoomCode ||
            rooms.GetRoomCode(guest.PlayerId) is not null)
        {
            throw new InvalidOperationException("Idle room was not closed after ten minutes.");
        }
    }
    finally
    {
        Directory.Delete(contentRoot, recursive: true);
    }
}

static void SocialInteractionsValidateKindsAndCooldown()
{
    var contentRoot = Path.Combine(AppContext.BaseDirectory, $"social-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(contentRoot);
    try
    {
        var rooms = new RoomService(
            new FileStore(new TestWebHostEnvironment(contentRoot)),
            new ConfigurationBuilder().Build(),
            NullLogger<RoomService>.Instance);
        var host = new BoardGame.Server.GuestIdentity
        {
            PlayerId = "social-host",
            Token = "social-host-token",
            Name = "Social Host",
            LastSeenUtc = DateTimeOffset.UtcNow
        };
        var guest = new BoardGame.Server.GuestIdentity
        {
            PlayerId = "social-guest",
            Token = "social-guest-token",
            Name = "Social Guest",
            LastSeenUtc = DateTimeOffset.UtcNow
        };
        var roomCode = rooms.CreateRoom(host, 2).RoomCode
            ?? throw new InvalidOperationException("Failed to create social interaction fixture.");
        rooms.JoinRoom(guest, roomCode);
        rooms.SetReady(host.PlayerId, true);
        rooms.SetReady(guest.PlayerId, true);
        rooms.StartMatch(host.PlayerId);
        var startingVersion = rooms.GetView(roomCode, host.PlayerId)!.Game!.Version;
        var now = DateTimeOffset.UtcNow;

        var kinds = new[] { "egg", "tomato", "rose" };
        var firstBurst = Enumerable.Range(0, 10)
            .Select(index => rooms.SendSocialInteraction(
                host.PlayerId,
                guest.PlayerId,
                kinds[index % kinds.Length],
                now.AddMilliseconds(index * 90)))
            .ToList();
        var eleventh = rooms.SendSocialInteraction(
            host.PlayerId,
            guest.PlayerId,
            "egg",
            now.AddMilliseconds(900));
        var duringBlock = rooms.SendSocialInteraction(
            host.PlayerId,
            guest.PlayerId,
            "rose",
            now.AddMilliseconds(3899));
        var afterBlock = rooms.SendSocialInteraction(
            host.PlayerId,
            guest.PlayerId,
            "rose",
            now.AddMilliseconds(3900));

        var nineInteractions = Enumerable.Range(0, 9)
            .Select(index => rooms.SendSocialInteraction(
                guest.PlayerId,
                host.PlayerId,
                "tomato",
                now.AddMilliseconds(index * 100)))
            .ToList();
        var nextWindow = Enumerable.Range(0, 10)
            .Select(index => rooms.SendSocialInteraction(
                guest.PlayerId,
                host.PlayerId,
                "egg",
                now.AddMilliseconds(3900 + index * 5)))
            .ToList();
        var invalid = rooms.SendSocialInteraction(guest.PlayerId, host.PlayerId, "confetti", now.AddSeconds(5));
        var endingVersion = rooms.GetView(roomCode, host.PlayerId)!.Game!.Version;

        if (firstBurst.Any(result => !result.Success) ||
            eleventh.Success || eleventh.ErrorCode != "interaction_too_fast" ||
            duringBlock.Success || duringBlock.ErrorCode != "interaction_too_fast" ||
            !afterBlock.Success || afterBlock.Interaction?.Kind != "rose" ||
            nineInteractions.Any(result => !result.Success) ||
            nextWindow.Any(result => !result.Success) ||
            invalid.Success || invalid.ErrorCode != "interaction_kind_invalid" ||
            endingVersion != startingVersion)
        {
            throw new InvalidOperationException("Social interaction validation or game-version isolation failed.");
        }
    }
    finally
    {
        Directory.Delete(contentRoot, true);
    }
}

static void DisconnectedPlayersDoNotBlockEndVote()
{
    var contentRoot = Path.Combine(AppContext.BaseDirectory, $"offline-vote-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(contentRoot);
    try
    {
        var rooms = new RoomService(
            new FileStore(new TestWebHostEnvironment(contentRoot)),
            new ConfigurationBuilder().Build(),
            NullLogger<RoomService>.Instance);

        var players = Enumerable.Range(1, 6)
            .Select(index => new BoardGame.Server.GuestIdentity
            {
                PlayerId = $"vote-player-{index}",
                Token = $"vote-token-{index}",
                Name = $"Vote Player {index}",
                LastSeenUtc = DateTimeOffset.UtcNow
            })
            .ToList();

        var firstRoomCode = CreateStartedRoom(rooms, players.Take(3).ToList());
        rooms.SetConnected(players[2].PlayerId, false);
        var firstVersion = rooms.GetView(firstRoomCode, players[0].PlayerId)!.Game!.Version;
        var request = rooms.RequestEndMatch(players[0].PlayerId, firstVersion);
        var voteVersion = rooms.GetView(firstRoomCode, players[0].PlayerId)!.Game!.Version;
        var vote = rooms.VoteToEndMatch(players[1].PlayerId, true, voteVersion);
        var firstFinished = rooms.GetView(firstRoomCode, players[0].PlayerId)!;
        if (!request.Success || !vote.Success ||
            firstFinished.Status != "finished" ||
            firstFinished.Game?.EndReason != "vote" ||
            firstFinished.Game.WinnerId is not null)
        {
            throw new InvalidOperationException("A player who was already offline blocked the end-match vote.");
        }

        var secondRoomPlayers = players.Skip(3).Take(3).ToList();
        var secondRoomCode = CreateStartedRoom(rooms, secondRoomPlayers);
        var secondVersion = rooms.GetView(secondRoomCode, secondRoomPlayers[0].PlayerId)!.Game!.Version;
        rooms.RequestEndMatch(secondRoomPlayers[0].PlayerId, secondVersion);
        var secondVoteVersion = rooms.GetView(secondRoomCode, secondRoomPlayers[0].PlayerId)!.Game!.Version;
        rooms.VoteToEndMatch(secondRoomPlayers[1].PlayerId, true, secondVoteVersion);
        var pending = rooms.GetView(secondRoomCode, secondRoomPlayers[0].PlayerId)!;
        if (pending.Status != "playing" || pending.Game?.EndVote is null)
        {
            throw new InvalidOperationException("The vote ended before the remaining online player disconnected.");
        }

        rooms.SetConnected(secondRoomPlayers[2].PlayerId, false);
        var secondFinished = rooms.GetView(secondRoomCode, secondRoomPlayers[0].PlayerId)!;
        if (secondFinished.Status != "finished" ||
            secondFinished.Game?.EndReason != "vote" ||
            secondFinished.Game.WinnerId is not null)
        {
            throw new InvalidOperationException("A player disconnecting during a vote continued to block it.");
        }

        var leavePlayers = Enumerable.Range(7, 3)
            .Select(index => new BoardGame.Server.GuestIdentity
            {
                PlayerId = $"vote-player-{index}",
                Token = $"vote-token-{index}",
                Name = $"Vote Player {index}",
                LastSeenUtc = DateTimeOffset.UtcNow
            })
            .ToList();
        var leaveRoomCode = CreateStartedRoom(rooms, leavePlayers);
        var leaveVersion = rooms.GetView(leaveRoomCode, leavePlayers[0].PlayerId)!.Game!.Version;
        rooms.RequestEndMatch(leavePlayers[0].PlayerId, leaveVersion);
        var leaveVoteVersion = rooms.GetView(leaveRoomCode, leavePlayers[0].PlayerId)!.Game!.Version;
        rooms.VoteToEndMatch(leavePlayers[1].PlayerId, true, leaveVoteVersion);
        rooms.LeaveRoom(leavePlayers[2].PlayerId);
        var leaveFinished = rooms.GetView(leaveRoomCode, leavePlayers[0].PlayerId)!;
        if (leaveFinished.Status != "finished" || leaveFinished.Game?.EndReason != "vote")
        {
            throw new InvalidOperationException("A player leaving during a vote continued to block it.");
        }
    }
    finally
    {
        Directory.Delete(contentRoot, true);
    }
}

static string CreateStartedRoom(RoomService rooms, IReadOnlyList<BoardGame.Server.GuestIdentity> players)
{
    var roomCode = rooms.CreateRoom(players[0], players.Count).RoomCode
        ?? throw new InvalidOperationException("Failed to create end-vote test room.");
    foreach (var player in players.Skip(1))
    {
        rooms.JoinRoom(player, roomCode);
    }
    foreach (var player in players)
    {
        rooms.SetReady(player.PlayerId, true);
    }
    var started = rooms.StartMatch(players[0].PlayerId);
    if (!started.Success)
    {
        throw new InvalidOperationException("Failed to start end-vote test match.");
    }
    return roomCode;
}

static void TestRoomHarnessControlsCards()
{
    var testRoom = new TestRoomService();
    var reset = testRoom.Reset(10);
    if (!reset.Success || reset.State.Players.Count != 10)
    {
        throw new InvalidOperationException("Test room did not reset to ten players.");
    }

    var drawingPlayer = reset.State.CurrentPlayerId;
    var handBeforeDraw = reset.State.Players.Single(player => player.PlayerId == drawingPlayer).Hand
        .Select(card => card.Id)
        .ToHashSet(StringComparer.Ordinal);
    var queued = testRoom.QueueDraw(new TestRoomQueueRequest(
        new TestCardSpec("number", "blue", 9),
        2));
    if (!queued.Success || queued.State.QueuedDrawCards.Count != 2)
    {
        throw new InvalidOperationException("Test room did not queue the requested draw cards.");
    }

    var drawn = testRoom.Draw(new TestRoomPlayerRequest(drawingPlayer));
    var playerAfterDraw = drawn.State.Players.Single(player => player.PlayerId == drawingPlayer);
    var drawnCard = playerAfterDraw.Hand.SingleOrDefault(card => !handBeforeDraw.Contains(card.Id));
    if (!drawn.Success || drawnCard is not { Kind: "number", Color: "blue", Number: 9 } ||
        !drawn.State.HasDrawnThisTurn || drawn.State.QueuedDrawCards.Count != 1)
    {
        throw new InvalidOperationException("The next forced draw card was not delivered in order.");
    }

    var target = reset.State.Players[7].PlayerId;
    var added = testRoom.AddCards(new TestRoomCardRequest(
        target,
        new TestCardSpec("skip", "red", null),
        1));
    var addedCard = added.State.Players.Single(player => player.PlayerId == target).Hand
        .SingleOrDefault(card => card.Kind == "skip" && card.Color == "red");
    if (!added.Success || addedCard is null)
    {
        throw new InvalidOperationException("Test room did not add a card to the selected hand.");
    }

    var removed = testRoom.RemoveCard(new TestRoomRemoveCardRequest(target, addedCard.Id));
    if (!removed.Success || removed.State.Players.Single(player => player.PlayerId == target).Hand
        .Any(card => card.Id == addedCard.Id))
    {
        throw new InvalidOperationException("Test room did not remove the selected hand card.");
    }

    var topChanged = testRoom.SetTopCard(new TestRoomTopCardRequest(
        new TestCardSpec("number", "green", 4),
        "red"));
    if (!topChanged.Success || topChanged.State.TopCard is not { Kind: "number", Color: "green", Number: 4 } ||
        topChanged.State.ActiveColor != "green")
    {
        throw new InvalidOperationException("Test room did not set the requested top card and its natural color.");
    }

    var currentPlayer = topChanged.State.Players.Single(player => player.IsCurrent);
    var expectedPlayableCardIds = currentPlayer.Hand
        .Where(card => card.Color == "green" || card.Kind is "wild" or "wildDrawFour" ||
                       (card.Kind == "number" && card.Number == 4))
        .Select(card => card.Id)
        .ToHashSet(StringComparer.Ordinal);
    if (!topChanged.State.PlayableCardIds.ToHashSet(StringComparer.Ordinal).SetEquals(expectedPlayableCardIds))
    {
        throw new InvalidOperationException("Test room did not expose the game core's playable cards.");
    }

    var turnChanged = testRoom.ForceTurn(new TestRoomPlayerRequest(target));
    if (!turnChanged.Success || turnChanged.State.CurrentPlayerId != target)
    {
        throw new InvalidOperationException("Test room did not switch control to the selected player.");
    }
}

static void GameEventsRemainPublicWithoutDrawPlayabilityHints()
{
    var distribution = GameEventVisibility.Split(
        ["card_drawn", "post_draw_card_played", "uno_declared"]);
    if (!distribution.PublicEvents.SequenceEqual(["card_drawn", "post_draw_card_played", "uno_declared"]) ||
        distribution.PrivateEvents.Count != 0)
    {
        throw new InvalidOperationException("Public game events were distributed incorrectly.");
    }
}

internal sealed record GuestIdentity(string PlayerId, string Token, string AvatarId);

internal sealed class TestWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "BoardGame.IntegrationTests";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = contentRootPath;
    public string EnvironmentName { get; set; } = "Testing";
    public string ContentRootPath { get; set; } = contentRootPath;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

internal sealed class TestClient : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly byte[] _buffer = new byte[32 * 1024];

    private TestClient()
    {
    }

    public static async Task<TestClient> ConnectAsync(string baseUrl, GuestIdentity identity)
    {
        var client = new TestClient();
        var uri = new Uri(baseUrl.Replace("http://", "ws://", StringComparison.OrdinalIgnoreCase)
            .Replace("https://", "wss://", StringComparison.OrdinalIgnoreCase) + $"/ws?token={identity.Token}");
        await client._socket.ConnectAsync(uri, CancellationToken.None);
        return client;
    }

    public Task SendAsync(string type, object payload)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            type,
            requestId = Guid.NewGuid().ToString("N"),
            payload
        }));
        return _socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    public async Task<JsonElement> ExpectAsync(Func<JsonElement, bool> predicate, string description)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!timeout.IsCancellationRequested)
        {
            var json = await ReceiveAsync(timeout.Token);
            if (predicate(json.RootElement))
            {
                return json.RootElement.Clone();
            }
        }

        throw new TimeoutException($"Timed out waiting for {description}.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_socket.State == WebSocketState.Open)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Test complete", timeout.Token);
            }
            catch (WebSocketException)
            {
                _socket.Abort();
            }
            catch (OperationCanceledException)
            {
                _socket.Abort();
            }
        }
        _socket.Dispose();
    }

    private async Task<JsonDocument> ReceiveAsync(CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(_buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new WebSocketException("Server closed the test connection.");
            }
            stream.Write(_buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        return JsonDocument.Parse(stream.ToArray());
    }
}
