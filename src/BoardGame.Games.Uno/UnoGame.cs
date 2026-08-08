using System.Text.Json.Serialization;
using BoardGame.Common;

namespace BoardGame.Games.Uno;

public enum MatchStatus
{
    Playing,
    Finished
}

public sealed class UnoPlayer
{
    public required string PlayerId { get; set; }
    public required string Name { get; set; }
    public List<UnoCard> Hand { get; set; } = [];
}

public sealed class EndMatchVote
{
    public required string InitiatorPlayerId { get; set; }
    public List<string> ApprovedPlayerIds { get; set; } = [];
    public DateTimeOffset DeadlineUtc { get; set; }
}

public sealed record GameActionResult(
    bool Success,
    string? ErrorCode = null,
    string? Message = null,
    IReadOnlyList<string>? Events = null)
{
    public static GameActionResult Fail(string code, string message) =>
        new(false, code, message, []);

    public static GameActionResult Ok(params string[] events) =>
        new(true, Events: events);
}

public sealed class UnoGame
{
    public const int EndVoteSeconds = RealtimePolicy.EndVoteSeconds;
    public const int UnoAnnouncementMilliseconds = 2304;

    public string MatchId { get; set; } = string.Empty;
    public List<UnoPlayer> Players { get; set; } = [];
    public List<UnoCard> DrawPile { get; set; } = [];
    public List<UnoCard> DiscardPile { get; set; } = [];
    public int CurrentPlayerIndex { get; set; }
    public int Direction { get; set; } = 1;
    public CardColor ActiveColor { get; set; }
    public long Version { get; set; } = 1;
    public long TurnSequence { get; set; } = 1;
    public long ShuffleCount { get; set; }
    public string? LastPlayedByPlayerId { get; set; }
    public MatchStatus Status { get; set; } = MatchStatus.Playing;
    public string? WinnerId { get; set; }
    public string? EndReason { get; set; }
    public DateTimeOffset TurnDeadlineUtc { get; set; }
    public int TurnSeconds { get; set; } = 45;
    [JsonIgnore]
    public DateTimeOffset TurnStartsUtc => TurnDeadlineUtc.AddSeconds(-TurnSeconds);
    public int PendingDrawCount { get; set; }
    public bool MustPlayAfterPenalty { get; set; }
    public bool HasDrawnThisTurn { get; set; }
    [JsonPropertyName("drawnCardId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyDrawnCardId { get; set; }
    public List<string> UnoChallengeTargetPlayerIds { get; set; } = [];
    public EndMatchVote? EndVote { get; set; }
    public Dictionary<string, DateTimeOffset> EndRequestCooldownUntilUtc { get; set; } = [];

    public UnoCard TopCard => DiscardPile[^1];
    public string CurrentPlayerId => Players[CurrentPlayerIndex].PlayerId;

    public static UnoGame Create(
        string matchId,
        IReadOnlyList<(string PlayerId, string Name)> players,
        Random? random = null,
        DateTimeOffset? now = null,
        int turnSeconds = 45)
    {
        if (players.Count is < 2 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(players), "UNO requires two to ten players.");
        }

        var rng = random ?? Random.Shared;
        var deck = UnoDeck.Create();
        Shuffle(deck, rng);

        var game = new UnoGame
        {
            MatchId = matchId,
            Players = players.Select(player => new UnoPlayer
            {
                PlayerId = player.PlayerId,
                Name = player.Name
            }).ToList(),
            DrawPile = deck,
            TurnSeconds = turnSeconds
        };

        for (var round = 0; round < 7; round++)
        {
            foreach (var player in game.Players)
            {
                player.Hand.Add(game.PopDrawCard(rng));
            }
        }

        var openingIndex = game.DrawPile.FindLastIndex(card => card.Kind == CardKind.Number);
        if (openingIndex < 0)
        {
            throw new InvalidOperationException("The deck does not contain an opening number card.");
        }

        (game.DrawPile[openingIndex], game.DrawPile[^1]) =
            (game.DrawPile[^1], game.DrawPile[openingIndex]);
        var openingCard = game.PopDrawCard(rng);
        game.DiscardPile.Add(openingCard);
        game.ActiveColor = openingCard.Color!.Value;
        game.TurnDeadlineUtc = (now ?? DateTimeOffset.UtcNow).AddSeconds(turnSeconds);
        return game;
    }

    public bool CanPlay(UnoCard card, UnoPlayer player)
    {
        if (player.Hand.Count == 1 && card.Kind != CardKind.Number)
        {
            return false;
        }

        if (PendingDrawCount > 0)
        {
            return TopCard.Kind switch
            {
                CardKind.DrawTwo => card.Kind is CardKind.DrawTwo or CardKind.WildDrawFour,
                CardKind.WildDrawFour => card.Kind == CardKind.WildDrawFour,
                _ => false
            };
        }

        if (card.Kind is CardKind.Wild or CardKind.WildDrawFour)
        {
            return true;
        }

        return card.Color == ActiveColor ||
               (card.Kind == CardKind.Number &&
                TopCard.Kind == CardKind.Number &&
                card.Number == TopCard.Number) ||
               (card.Kind != CardKind.Number && card.Kind == TopCard.Kind);
    }

    public GameActionResult PlayCard(
        string playerId,
        string cardId,
        CardColor? chosenColor,
        bool declareUno,
        DateTimeOffset? now = null,
        Random? random = null)
    {
        var turnError = ValidateTurn(playerId, now);
        if (turnError is not null)
        {
            return turnError;
        }

        var player = Players[CurrentPlayerIndex];
        var card = player.Hand.FirstOrDefault(candidate => candidate.Id == cardId);
        if (card is null)
        {
            return GameActionResult.Fail("card_not_owned", "You do not own that card.");
        }

        if (player.Hand.Count == 1 && card.Kind != CardKind.Number)
        {
            return GameActionResult.Fail(
                "last_card_must_be_number",
                "The final card must be a number card.");
        }

        if (!CanPlay(card, player))
        {
            return GameActionResult.Fail("card_not_playable", "That card cannot be played now.");
        }

        var isWild = card.Kind is CardKind.Wild or CardKind.WildDrawFour;
        if (isWild && chosenColor is null)
        {
            return GameActionResult.Fail("color_required", "Choose a color for the wild card.");
        }

        var continuedAfterPenalty = MustPlayAfterPenalty;
        var playedAfterNormalDraw = HasDrawnThisTurn;
        MustPlayAfterPenalty = false;
        HasDrawnThisTurn = false;
        LegacyDrawnCardId = null;
        player.Hand.Remove(card);
        DiscardPile.Add(card);
        LastPlayedByPlayerId = player.PlayerId;
        ActiveColor = chosenColor ?? card.Color!.Value;

        var events = new List<string> { "card_played" };
        if (continuedAfterPenalty)
        {
            events.Add("post_penalty_card_played");
        }
        if (playedAfterNormalDraw)
        {
            events.Add("post_draw_card_played");
        }

        UnoChallengeTargetPlayerIds.RemoveAll(candidate => candidate == player.PlayerId);
        var announcedUno = false;
        if (player.Hand.Count == 1)
        {
            if (declareUno)
            {
                announcedUno = true;
                events.Add("uno_declared");
            }
            else
            {
                UnoChallengeTargetPlayerIds.Add(player.PlayerId);
                events.Add("uno_challenge_opened");
            }
        }

        if (player.Hand.Count == 0)
        {
            Status = MatchStatus.Finished;
            WinnerId = player.PlayerId;
            EndReason = "winner";
            PendingDrawCount = 0;
            HasDrawnThisTurn = false;
            LegacyDrawnCardId = null;
            UnoChallengeTargetPlayerIds.Clear();
            EndVote = null;
            Version++;
            events.Add("match_finished");
            return new GameActionResult(true, Events: events);
        }

        switch (card.Kind)
        {
            case CardKind.Skip:
                AdvanceCurrentPlayer(2);
                events.Add("player_skipped");
                break;
            case CardKind.Reverse:
                Direction *= -1;
                AdvanceCurrentPlayer(Players.Count == 2 ? 2 : 1);
                events.Add("direction_reversed");
                break;
            case CardKind.DrawTwo:
            {
                var wasStacked = PendingDrawCount > 0;
                PendingDrawCount += 2;
                AdvanceCurrentPlayer(1);
                events.Add(wasStacked ? "draw_penalty_stacked" : "draw_penalty_started");
                break;
            }
            case CardKind.WildDrawFour:
            {
                var wasStacked = PendingDrawCount > 0;
                PendingDrawCount += 4;
                AdvanceCurrentPlayer(1);
                events.Add(wasStacked ? "draw_penalty_stacked" : "draw_penalty_started");
                break;
            }
            default:
                AdvanceCurrentPlayer(1);
                break;
        }

        CompleteTurn(now, announcedUno ? UnoAnnouncementMilliseconds : 0);
        return new GameActionResult(true, Events: events);
    }

    public GameActionResult ChallengeUno(
        string challengerPlayerId,
        string targetPlayerId,
        Random? random = null)
    {
        if (Status != MatchStatus.Playing)
        {
            return GameActionResult.Fail("match_finished", "This match has already finished.");
        }

        var challenger = Players.FirstOrDefault(player => player.PlayerId == challengerPlayerId);
        var target = Players.FirstOrDefault(player => player.PlayerId == targetPlayerId);
        if (challenger is null || target is null)
        {
            return GameActionResult.Fail("player_not_found", "That player is not in this match.");
        }

        if (challenger.PlayerId == target.PlayerId)
        {
            return GameActionResult.Fail("cannot_challenge_self", "You cannot challenge yourself.");
        }

        if (!UnoChallengeTargetPlayerIds.Contains(target.PlayerId) || target.Hand.Count != 1)
        {
            UnoChallengeTargetPlayerIds.RemoveAll(candidate => candidate == target.PlayerId);
            return GameActionResult.Fail(
                "uno_challenge_unavailable",
                "That player can no longer be challenged.");
        }

        var rng = random ?? Random.Shared;
        var challengeSucceeded = target.Hand[0].Kind == CardKind.Number;
        var penaltyCardDrawn = DrawOneCard(challengeSucceeded ? target : challenger, rng);
        // A challenge resolves only the target's UNO window. Other players
        // who are down to one card remain independently challengeable.
        UnoChallengeTargetPlayerIds.RemoveAll(candidate => candidate == target.PlayerId);
        Version++;

        var challengeEvent = challengeSucceeded
            ? "uno_challenge_succeeded"
            : "uno_challenge_failed";
        return penaltyCardDrawn
            ? GameActionResult.Ok(challengeEvent)
            : GameActionResult.Ok(challengeEvent, "draw_pile_exhausted");
    }

    public GameActionResult RequestEndMatch(
        string playerId,
        DateTimeOffset? now = null,
        IReadOnlyCollection<string>? requiredPlayerIds = null)
    {
        if (Status != MatchStatus.Playing)
        {
            return GameActionResult.Fail("match_finished", "This match has already finished.");
        }

        if (Players.All(player => player.PlayerId != playerId))
        {
            return GameActionResult.Fail("player_not_found", "That player is not in this match.");
        }

        var currentTime = now ?? DateTimeOffset.UtcNow;
        if (EndVote is not null && EndVote.DeadlineUtc > currentTime)
        {
            return GameActionResult.Fail("end_vote_active", "An end-match vote is already active.");
        }

        if (EndRequestCooldownUntilUtc.TryGetValue(playerId, out var cooldownUntil) &&
            cooldownUntil > currentTime)
        {
            return GameActionResult.Fail(
                "end_request_cooldown",
                "You must wait before requesting another end-match vote.");
        }

        var deadline = currentTime.AddSeconds(EndVoteSeconds);
        EndVote = new EndMatchVote
        {
            InitiatorPlayerId = playerId,
            ApprovedPlayerIds = [playerId],
            DeadlineUtc = deadline
        };
        EndRequestCooldownUntilUtc[playerId] = deadline;

        if (HasEveryRequiredEndVoteApproval(playerId, requiredPlayerIds))
        {
            FinishByEndVote();
            Version++;
            return GameActionResult.Ok("end_vote_started", "match_ended_by_vote");
        }

        Version++;
        return GameActionResult.Ok("end_vote_started");
    }

    public GameActionResult VoteToEndMatch(
        string playerId,
        bool approve,
        DateTimeOffset? now = null,
        IReadOnlyCollection<string>? requiredPlayerIds = null)
    {
        if (Status != MatchStatus.Playing)
        {
            return GameActionResult.Fail("match_finished", "This match has already finished.");
        }

        if (Players.All(player => player.PlayerId != playerId))
        {
            return GameActionResult.Fail("player_not_found", "That player is not in this match.");
        }

        var currentTime = now ?? DateTimeOffset.UtcNow;
        if (EndVote is null || EndVote.DeadlineUtc <= currentTime)
        {
            return GameActionResult.Fail("end_vote_unavailable", "There is no active end-match vote.");
        }

        if (EndVote.ApprovedPlayerIds.Contains(playerId))
        {
            return GameActionResult.Fail("end_vote_already_approved", "You already approved this vote.");
        }

        if (!approve)
        {
            EndVote = null;
            Version++;
            return GameActionResult.Ok("end_vote_rejected");
        }

        EndVote.ApprovedPlayerIds.Add(playerId);
        if (HasEveryRequiredEndVoteApproval(playerId, requiredPlayerIds))
        {
            FinishByEndVote();
            Version++;
            return GameActionResult.Ok("end_vote_approved", "match_ended_by_vote");
        }

        Version++;
        return GameActionResult.Ok("end_vote_approved");
    }

    public GameActionResult ReevaluateEndVote(IReadOnlyCollection<string> requiredPlayerIds)
    {
        if (Status != MatchStatus.Playing || EndVote is null)
        {
            return GameActionResult.Fail("end_vote_unavailable", "There is no active end-match vote.");
        }

        if (!HasEveryRequiredEndVoteApproval(null, requiredPlayerIds))
        {
            return GameActionResult.Fail("end_vote_pending", "Online players still need to vote.");
        }

        FinishByEndVote();
        Version++;
        return GameActionResult.Ok("match_ended_by_vote");
    }

    public GameActionResult ExpireEndVote(DateTimeOffset now)
    {
        if (Status != MatchStatus.Playing || EndVote is null || EndVote.DeadlineUtc > now)
        {
            return GameActionResult.Fail("end_vote_not_expired", "The end-match vote has not expired.");
        }

        EndVote = null;
        Version++;
        return GameActionResult.Ok("end_vote_expired");
    }

    public GameActionResult EndByAdministrator()
    {
        if (Status != MatchStatus.Playing)
        {
            return GameActionResult.Fail("match_finished", "This match has already finished.");
        }

        Status = MatchStatus.Finished;
        WinnerId = null;
        EndReason = "admin";
        PendingDrawCount = 0;
        MustPlayAfterPenalty = false;
        HasDrawnThisTurn = false;
        LegacyDrawnCardId = null;
        UnoChallengeTargetPlayerIds.Clear();
        EndVote = null;
        Version++;
        return GameActionResult.Ok("match_ended_by_admin");
    }

    private bool HasEveryRequiredEndVoteApproval(
        string? actingPlayerId,
        IReadOnlyCollection<string>? requiredPlayerIds)
    {
        var required = requiredPlayerIds is null
            ? Players.Select(player => player.PlayerId)
            : requiredPlayerIds.Where(playerId => Players.Any(player => player.PlayerId == playerId));
        if (actingPlayerId is not null)
        {
            required = required.Append(actingPlayerId);
        }

        return RealtimePolicy.HasUnanimousApproval(required, EndVote!.ApprovedPlayerIds);
    }

    private void FinishByEndVote()
    {
        Status = MatchStatus.Finished;
        WinnerId = null;
        EndReason = "vote";
        PendingDrawCount = 0;
        MustPlayAfterPenalty = false;
        HasDrawnThisTurn = false;
        LegacyDrawnCardId = null;
        UnoChallengeTargetPlayerIds.Clear();
        EndVote = null;
    }

    public GameActionResult DrawCard(
        string playerId,
        DateTimeOffset? now = null,
        Random? random = null,
        bool timedOut = false)
    {
        var turnError = ValidateTurn(playerId, now);
        if (turnError is not null)
        {
            return turnError;
        }

        var player = Players[CurrentPlayerIndex];
        var rng = random ?? Random.Shared;

        if (PendingDrawCount > 0)
        {
            var requestedDrawCount = PendingDrawCount;
            var drawnCount = DrawCards(player, requestedDrawCount, rng);
            PendingDrawCount = 0;
            var penaltyEvents = new List<string>();

            if (timedOut)
            {
                AdvanceCurrentPlayer(1);
                CompleteTurn(now);
                penaltyEvents.Add("turn_timed_out");
                penaltyEvents.Add("draw_penalty_taken");
                if (drawnCount < requestedDrawCount) penaltyEvents.Add("draw_pile_exhausted");
                return new GameActionResult(true, Events: penaltyEvents);
            }

            MustPlayAfterPenalty = true;
            CompleteTurn(now);
            penaltyEvents.Add("draw_penalty_taken");
            penaltyEvents.Add("post_penalty_play_available");
            if (drawnCount < requestedDrawCount) penaltyEvents.Add("draw_pile_exhausted");
            return new GameActionResult(true, Events: penaltyEvents);
        }

        if (timedOut)
        {
            var events = new List<string> { "turn_timed_out" };
            if (MustPlayAfterPenalty)
            {
                var cardDrawn = DrawOneCard(player, rng);
                MustPlayAfterPenalty = false;
                events.Add("post_penalty_play_declined");
                events.Add(cardDrawn ? "card_drawn" : "draw_pile_exhausted");
            }
            else if (HasDrawnThisTurn)
            {
                HasDrawnThisTurn = false;
                events.Add("post_draw_passed");
            }
            else
            {
                events.Add(DrawOneCard(player, rng) ? "card_drawn" : "draw_pile_exhausted");
            }

            AdvanceCurrentPlayer(1);
            CompleteTurn(now);
            return new GameActionResult(true, Events: events);
        }

        if (HasDrawnThisTurn)
        {
            return GameActionResult.Fail("post_draw_action_pending", "Play a legal card or pass this turn.");
        }

        var drawEvents = new List<string>();
        if (MustPlayAfterPenalty)
        {
            MustPlayAfterPenalty = false;
            drawEvents.Add("post_penalty_play_declined");
        }

        if (!DrawOneCard(player, rng))
        {
            AdvanceCurrentPlayer(1);
            CompleteTurn(now);
            drawEvents.Add("draw_pile_exhausted");
            return new GameActionResult(true, Events: drawEvents);
        }

        HasDrawnThisTurn = true;
        drawEvents.Add("card_drawn");
        CompleteTurn(now);
        return new GameActionResult(true, Events: drawEvents);
    }

    public GameActionResult PassAfterDraw(string playerId, DateTimeOffset? now = null)
    {
        var turnError = ValidateTurn(playerId, now);
        if (turnError is not null)
        {
            return turnError;
        }

        if (!HasDrawnThisTurn)
        {
            return GameActionResult.Fail("nothing_to_pass", "You have not drawn a card this turn.");
        }

        HasDrawnThisTurn = false;
        AdvanceCurrentPlayer(1);
        CompleteTurn(now);
        return GameActionResult.Ok("post_draw_passed");
    }

    public GameActionResult HandleTimeout(DateTimeOffset now, Random? random = null)
    {
        if (Status != MatchStatus.Playing || now < TurnDeadlineUtc)
        {
            return GameActionResult.Fail("not_timed_out", "The current turn has not timed out.");
        }

        return DrawCard(CurrentPlayerId, now, random, timedOut: true);
    }

    private GameActionResult? ValidateTurn(string playerId, DateTimeOffset? now = null)
    {
        if (Status != MatchStatus.Playing)
        {
            return GameActionResult.Fail("match_finished", "This match has already finished.");
        }

        if (CurrentPlayerId != playerId)
        {
            return GameActionResult.Fail("not_your_turn", "It is not your turn.");
        }

        return (now ?? DateTimeOffset.UtcNow) < TurnStartsUtc
            ? GameActionResult.Fail("turn_not_started", "The next turn starts after the UNO announcement.")
            : null;
    }

    private int DrawCards(UnoPlayer player, int count, Random random)
    {
        var drawnCount = 0;
        while (drawnCount < count && TryPopDrawCard(random, out var card))
        {
            player.Hand.Add(card);
            drawnCount++;
        }

        return drawnCount;
    }

    private bool DrawOneCard(UnoPlayer player, Random random)
    {
        if (!TryPopDrawCard(random, out var card)) return false;
        player.Hand.Add(card);
        return true;
    }

    private UnoCard PopDrawCard(Random random)
    {
        return TryPopDrawCard(random, out var card)
            ? card
            : throw new InvalidOperationException("No cards remain to draw.");
    }

    private bool TryPopDrawCard(
        Random random,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out UnoCard? card)
    {
        if (DrawPile.Count == 0)
        {
            TryRebuildDrawPile(random);
        }

        if (DrawPile.Count == 0)
        {
            card = null;
            return false;
        }

        var index = DrawPile.Count - 1;
        card = DrawPile[index];
        DrawPile.RemoveAt(index);
        if (DrawPile.Count == 0)
        {
            TryRebuildDrawPile(random);
        }
        return true;
    }

    private bool TryRebuildDrawPile(Random random)
    {
        if (DiscardPile.Count <= 1)
        {
            return false;
        }

        var topCard = DiscardPile[^1];
        DrawPile = DiscardPile.Take(DiscardPile.Count - 1).ToList();
        DiscardPile = [topCard];
        Shuffle(DrawPile, random);
        ShuffleCount++;
        return true;
    }

    private int AdvanceIndex(int start, int steps)
    {
        var value = (start + (Direction * steps)) % Players.Count;
        return value < 0 ? value + Players.Count : value;
    }

    private void AdvanceCurrentPlayer(int steps)
    {
        CurrentPlayerIndex = AdvanceIndex(CurrentPlayerIndex, steps);
        TurnSequence++;
    }

    private void CompleteTurn(DateTimeOffset? now, int startDelayMilliseconds = 0)
    {
        UnoChallengeTargetPlayerIds.RemoveAll(playerId => playerId == CurrentPlayerId);
        Version++;
        TurnDeadlineUtc = (now ?? DateTimeOffset.UtcNow)
            .AddMilliseconds(startDelayMilliseconds)
            .AddSeconds(TurnSeconds);
    }

    private static void Shuffle<T>(IList<T> items, Random random)
    {
        for (var index = items.Count - 1; index > 0; index--)
        {
            var swapIndex = random.Next(index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }
}
