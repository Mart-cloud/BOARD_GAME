using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

internal static class JiJiKillIntegration
{
    public static async Task RunAsync(HttpClient http, string baseUrl, string suffix)
    {
        var identities = new List<JiJiTestIdentity>();
        var avatars = new[] { "cat", "shark", "rabbit", "penguin" };
        for (var index = 0; index < 4; index++)
            identities.Add(await CreateGuestAsync(http, $"吉吉-{index + 1}-{suffix}", avatars[index]));

        var clients = new List<JiJiTestClient>();
        try
        {
            foreach (var identity in identities)
            {
                var client = await JiJiTestClient.ConnectAsync(baseUrl, identity);
                clients.Add(client);
                await client.ExpectAsync(root => TypeOf(root) == "hello", "JiJi Kill hello");
            }

            var host = clients[0];
            await host.SendAsync("create_room", new { maxPlayers = 4 });
            var created = await host.ExpectAsync(root => TypeOf(root) == "room_created", "JiJi Kill room_created");
            var roomCode = created.GetProperty("roomCode").GetString()
                ?? throw new InvalidOperationException("JiJi Kill room code missing.");
            await host.ExpectStateAsync(
                state => state.GetProperty("room").GetProperty("players").GetArrayLength() == 1,
                "JiJi Kill host room state");

            using (var lookupResponse = await http.GetAsync($"/api/rooms/{roomCode}"))
            {
                lookupResponse.EnsureSuccessStatusCode();
                using var lookup = JsonDocument.Parse(await lookupResponse.Content.ReadAsStringAsync());
                if (lookup.RootElement.GetProperty("gameType").GetString() != "jiji-kill" ||
                    lookup.RootElement.GetProperty("gamePath").GetString() != "/jiji-kill")
                    throw new InvalidOperationException("Global room lookup did not resolve JiJi Kill.");
            }

            for (var index = 1; index < clients.Count; index++)
            {
                await clients[index].SendAsync("join_room", new { roomCode });
                await clients[index].ExpectAsync(root => TypeOf(root) == "room_joined", "JiJi Kill room_joined");
                await clients[index].ExpectStateAsync(
                    state => state.GetProperty("room").GetProperty("players").GetArrayLength() == index + 1,
                    "JiJi Kill joined state");
            }

            foreach (var client in clients) await client.SendAsync("set_ready", new { ready = true });
            await host.ExpectStateAsync(
                state => state.GetProperty("room").GetProperty("canStart").GetBoolean(),
                "JiJi Kill can start");
            await host.SendAsync("start_game", new { });

            var selectionStates = new JsonElement[clients.Count];
            for (var index = 0; index < clients.Count; index++)
            {
                selectionStates[index] = await clients[index].ExpectStateAsync(
                    state => HasGame(state, game => game.GetProperty("phase").GetString() == "characterSelection"),
                    "JiJi Kill character selection");
                var game = Game(selectionStates[index]);
                if (game.GetProperty("myCharacterOptions").GetArrayLength() < 2)
                    throw new InvalidOperationException("JiJi Kill did not provide private character options.");
            }

            for (var index = 0; index < clients.Count; index++)
            {
                var option = Game(selectionStates[index])
                    .GetProperty("myCharacterOptions")[0]
                    .GetProperty("id")
                    .GetString();
                await clients[index].SendAsync("select_character", new { characterId = option });
                var selectedPlayerId = identities[index].PlayerId;
                await clients[index].ExpectStateAsync(
                    state => HasGame(state, game => game.GetProperty("players").EnumerateArray().Any(player =>
                        player.GetProperty("playerId").GetString() == selectedPlayerId &&
                        player.TryGetProperty("character", out var character) &&
                        character.ValueKind == JsonValueKind.Object)),
                    "JiJi Kill character selected");
            }

            var playingState = await host.ExpectStateAsync(
                state =>
                {
                    return HasGame(state, game =>
                        game.GetProperty("phase").GetString() != "characterSelection" &&
                        game.GetProperty("myHand").GetArrayLength() >= 4);
                },
                "JiJi Kill started game");
            var playingGame = Game(playingState);
            var visibleRoles = playingGame.GetProperty("players").EnumerateArray()
                .Count(player => player.TryGetProperty("role", out var role) && role.ValueKind == JsonValueKind.String);
            if (visibleRoles is < 1 or > 2)
                throw new InvalidOperationException("JiJi Kill leaked hidden roles in a private snapshot.");
            if (playingGame.GetProperty("players").EnumerateArray().Any(player => player.TryGetProperty("hand", out _)))
                throw new InvalidOperationException("JiJi Kill leaked another player's hand.");

            var currentPlayerId = playingGame.GetProperty("currentPlayerId").GetString();
            var currentIndex = identities.FindIndex(identity => identity.PlayerId == currentPlayerId);
            var currentClient = clients[currentIndex];
            var currentState = currentIndex == 0
                ? playingState
                : await currentClient.ExpectStateAsync(
                    state => HasGame(state, game => game.GetProperty("phase").GetString() != "characterSelection"),
                    "JiJi Kill current player state");
            var currentGame = Game(currentState);
            if (currentGame.TryGetProperty("prompt", out var drawPrompt) &&
                drawPrompt.ValueKind == JsonValueKind.Object &&
                drawPrompt.GetProperty("kind").GetString() == "drawChoice")
            {
                await currentClient.SendAsync("respond", new { option = "normal" });
                currentState = await currentClient.ExpectStateAsync(
                    state => HasGame(state, game => game.GetProperty("phase").GetString() == "action"),
                    "JiJi Kill draw choice resolved");
            }
            var actionDeadline = Game(currentState).GetProperty("actionDeadlineUtc").GetDateTimeOffset();
            if (actionDeadline <= DateTimeOffset.UtcNow.AddSeconds(80))
                throw new InvalidOperationException("JiJi Kill action phase did not receive a fresh 90-second deadline.");

            await currentClient.SendAsync("end_action", new { });
            var afterEnd = await currentClient.ExpectStateAsync(
                state => HasGame(state, game => game.GetProperty("version").GetInt64() > Game(currentState).GetProperty("version").GetInt64()),
                "JiJi Kill end action");
            var afterEndGame = Game(afterEnd);
            if (afterEndGame.TryGetProperty("prompt", out var discardPrompt) &&
                discardPrompt.ValueKind == JsonValueKind.Object &&
                discardPrompt.GetProperty("kind").GetString() == "discard")
            {
                var required = discardPrompt.GetProperty("requiredCount").GetInt32();
                var cardIds = discardPrompt.GetProperty("candidateCardIds").EnumerateArray()
                    .Take(required)
                    .Select(card => card.GetString())
                    .ToArray();
                await currentClient.SendAsync("discard_cards", new { cardIds });
                await currentClient.ExpectStateAsync(
                    state => HasGame(state, game => game.GetProperty("currentPlayerId").GetString() != currentPlayerId),
                    "JiJi Kill discard and advance");
            }

            await host.SendAsync("request_end_game", new { });
            await host.ExpectStateAsync(
                state => HasGame(state, game => game.TryGetProperty("endVote", out var vote) && vote.ValueKind == JsonValueKind.Object),
                "JiJi Kill end vote started");
            for (var index = 1; index < clients.Count; index++)
                await clients[index].SendAsync("vote_end_game", new { approve = true });
            await host.ExpectStateAsync(
                state => state.GetProperty("room").GetProperty("status").GetString() == "finished" &&
                    HasGame(state, game => game.GetProperty("endedByVote").GetBoolean()),
                "JiJi Kill unanimous end vote");

            Console.WriteLine("PASS  JiJi Kill room, private state, turn advance and end vote");
        }
        finally
        {
            foreach (var client in clients) await client.DisposeAsync();
        }
    }

    private static JsonElement Game(JsonElement state) => state.GetProperty("game");

    private static bool HasGame(JsonElement state, Func<JsonElement, bool> predicate)
    {
        return state.TryGetProperty("game", out var game) &&
            game.ValueKind == JsonValueKind.Object &&
            predicate(game);
    }

    private static string? TypeOf(JsonElement root) =>
        root.TryGetProperty("type", out var value) ? value.GetString() : null;

    private static async Task<JiJiTestIdentity> CreateGuestAsync(HttpClient http, string name, string avatarId)
    {
        using var response = await http.PostAsync(
            "/api/guest",
            new StringContent(JsonSerializer.Serialize(new { name, avatarId }), Encoding.UTF8, "application/json"));
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return new JiJiTestIdentity(
            json.RootElement.GetProperty("playerId").GetString()!,
            json.RootElement.GetProperty("token").GetString()!);
    }
}

internal sealed record JiJiTestIdentity(string PlayerId, string Token);

internal sealed class JiJiTestClient : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly byte[] _buffer = new byte[64 * 1024];

    public static async Task<JiJiTestClient> ConnectAsync(string baseUrl, JiJiTestIdentity identity)
    {
        var client = new JiJiTestClient();
        var uri = new Uri(baseUrl.Replace("http://", "ws://", StringComparison.Ordinal)
            .Replace("https://", "wss://", StringComparison.Ordinal) +
            $"/games/jiji-kill/ws?token={Uri.EscapeDataString(identity.Token)}");
        await client._socket.ConnectAsync(uri, CancellationToken.None);
        return client;
    }

    public async Task SendAsync(string type, object payload)
    {
        var body = JsonSerializer.SerializeToElement(payload);
        var message = new Dictionary<string, object?> { ["type"] = type };
        foreach (var property in body.EnumerateObject()) message[property.Name] = property.Value.Clone();
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    public async Task<JsonElement> ExpectStateAsync(Func<JsonElement, bool> predicate, string description)
    {
        var root = await ExpectAsync(message =>
        {
            var type = message.TryGetProperty("type", out var typeValue) ? typeValue.GetString() : null;
            if (type == "error")
                throw new InvalidOperationException($"JiJi Kill server error: {message.GetProperty("message").GetString()}");
            return type == "state" && predicate(message.GetProperty("state"));
        }, description);
        return root.GetProperty("state").Clone();
    }

    public async Task<JsonElement> ExpectAsync(Func<JsonElement, bool> predicate, string description)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!timeout.IsCancellationRequested)
        {
            var root = await ReceiveAsync(timeout.Token);
            if (predicate(root)) return root;
        }
        throw new TimeoutException($"Timed out waiting for {description}.");
    }

    private async Task<JsonElement> ReceiveAsync(CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(_buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException("JiJi Kill socket closed unexpectedly.");
            stream.Write(_buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        using var document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    public async ValueTask DisposeAsync()
    {
        if (_socket.State == WebSocketState.Open)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "test complete", timeout.Token);
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
            {
                _socket.Abort();
            }
        }
        _socket.Dispose();
    }
}
