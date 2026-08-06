using BoardGame.Domain;

namespace BoardGame.Server;

public sealed record TestCardSpec(string Kind, string? Color, int? Number);
public sealed record TestRoomCreateRequest(int PlayerCount);
public sealed record TestRoomPlayRequest(string PlayerId, string CardId, string? ChosenColor, bool DeclareUno);
public sealed record TestRoomPlayerRequest(string PlayerId);
public sealed record TestRoomChallengeRequest(string ChallengerPlayerId, string TargetPlayerId);
public sealed record TestRoomSocialRequest(string SenderPlayerId, string TargetPlayerId, string Kind);
public sealed record TestRoomCardRequest(string PlayerId, TestCardSpec Card, int Count = 1);
public sealed record TestRoomRemoveCardRequest(string PlayerId, string CardId);
public sealed record TestRoomQueueRequest(TestCardSpec Card, int Count = 1);
public sealed record TestRoomTopCardRequest(TestCardSpec Card, string? ActiveColor);
public sealed record TestRoomVoteRequest(string PlayerId, bool Approve);
public sealed record TestRoomCountdownRequest(int Seconds);

public sealed record TestRoomEndVoteView(
    string InitiatorPlayerId,
    string InitiatorName,
    DateTimeOffset DeadlineUtc,
    IReadOnlyList<string> ApprovedPlayerIds);

public sealed record TestRoomPlayerView(
    string PlayerId,
    string Name,
    string AvatarId,
    int SeatIndex,
    bool IsCurrent,
    IReadOnlyList<CardView> Hand);

public sealed record TestRoomSnapshot(
    string MatchId,
    long Version,
    long TurnSequence,
    long ShuffleCount,
    string? LastPlayedByPlayerId,
    string Status,
    string? WinnerId,
    string? EndReason,
    string CurrentPlayerId,
    string CurrentPlayerName,
    string Direction,
    string ActiveColor,
    CardView TopCard,
    int DrawPileCount,
    int PendingDrawCount,
    bool MustPlayAfterPenalty,
    string? DrawnCardId,
    IReadOnlyList<string> PlayableCardIds,
    IReadOnlyList<string> UnoChallengeTargetPlayerIds,
    DateTimeOffset TurnDeadlineUtc,
    TestRoomEndVoteView? EndVote,
    IReadOnlyDictionary<string, DateTimeOffset> EndRequestCooldownUntilUtc,
    IReadOnlyList<CardView> QueuedDrawCards,
    IReadOnlyList<TestRoomPlayerView> Players);

public sealed record TestRoomResponse(
    bool Success,
    TestRoomSnapshot State,
    string? ErrorCode = null,
    string? Message = null,
    IReadOnlyList<string>? PublicEvents = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? PrivateEvents = null);

public sealed class TestRoomService
{
    private static readonly string[] AvatarIds =
    [
        "cat", "shark", "snake", "crab", "horse", "donkey", "camel", "crocodile", "dog", "tiger"
    ];

    private readonly object _gate = new();
    private readonly List<UnoCard> _queuedDrawCards = [];
    private readonly SocialInteractionRateLimiter _socialInteractionRateLimiter = new();
    private UnoGame _game;
    private int _cardSequence;
    private int _matchSequence;

    public TestRoomService()
    {
        _game = CreateGame(4);
    }

    public TestRoomResponse GetState()
    {
        lock (_gate)
        {
            return Ok();
        }
    }

    public TestRoomResponse Reset(int playerCount)
    {
        lock (_gate)
        {
            _queuedDrawCards.Clear();
            _socialInteractionRateLimiter.Clear();
            _game = CreateGame(Math.Clamp(playerCount, 2, 10));
            return Ok(["test_match_reset"]);
        }
    }

    public TestRoomResponse Play(TestRoomPlayRequest request)
    {
        lock (_gate)
        {
            CardColor? chosenColor = null;
            if (!string.IsNullOrWhiteSpace(request.ChosenColor) && !TryColor(request.ChosenColor, out chosenColor))
            {
                return Fail("invalid_color", "选择的颜色无效。");
            }

            var result = _game.PlayCard(
                request.PlayerId,
                request.CardId,
                chosenColor,
                request.DeclareUno,
                DateTimeOffset.UtcNow,
                new Random(_cardSequence + 17));
            return FromAction(result, request.PlayerId);
        }
    }

    public TestRoomResponse Draw(TestRoomPlayerRequest request)
    {
        lock (_gate)
        {
            PrepareQueuedCards();
            var result = _game.DrawCard(
                request.PlayerId,
                DateTimeOffset.UtcNow,
                new Random(_cardSequence + 31));
            SyncQueuedCards();
            return FromAction(result, request.PlayerId);
        }
    }

    public TestRoomResponse Pass(TestRoomPlayerRequest request)
    {
        lock (_gate)
        {
            return FromAction(_game.PassDrawnCard(request.PlayerId, DateTimeOffset.UtcNow), request.PlayerId);
        }
    }

    public TestRoomResponse Challenge(TestRoomChallengeRequest request)
    {
        lock (_gate)
        {
            PrepareQueuedCards();
            var result = _game.ChallengeUno(
                request.ChallengerPlayerId,
                request.TargetPlayerId,
                new Random(_cardSequence + 47));
            SyncQueuedCards();
            return FromAction(result, request.ChallengerPlayerId);
        }
    }

    public TestRoomResponse SocialInteraction(TestRoomSocialRequest request)
    {
        lock (_gate)
        {
            var sender = FindPlayer(request.SenderPlayerId);
            var target = FindPlayer(request.TargetPlayerId);
            if (sender is null || target is null || sender.PlayerId == target.PlayerId)
            {
                return Fail("interaction_target_invalid", "请选择另一名测试玩家进行互动。");
            }

            if (!SocialInteractionRules.IsSupportedKind(request.Kind))
            {
                return Fail("interaction_kind_invalid", "不支持这种互动方式。");
            }

            if (!_socialInteractionRateLimiter.TryAcquire(
                    sender.PlayerId,
                    target.PlayerId,
                    DateTimeOffset.UtcNow))
            {
                return Fail("interaction_too_fast", "操作过于频繁，请 3 秒后再试。");
            }

            return Ok(["test_social_interaction"]);
        }
    }

    public TestRoomResponse RequestEnd(TestRoomPlayerRequest request)
    {
        lock (_gate)
        {
            return FromAction(
                _game.RequestEndMatch(request.PlayerId, DateTimeOffset.UtcNow),
                request.PlayerId);
        }
    }

    public TestRoomResponse VoteEnd(TestRoomVoteRequest request)
    {
        lock (_gate)
        {
            return FromAction(
                _game.VoteToEndMatch(request.PlayerId, request.Approve, DateTimeOffset.UtcNow),
                request.PlayerId);
        }
    }

    public TestRoomResponse QueueDraw(TestRoomQueueRequest request)
    {
        lock (_gate)
        {
            if (!TryCreateCards(request.Card, request.Count, out var cards, out var error))
            {
                return Fail("invalid_card", error!);
            }

            _queuedDrawCards.AddRange(cards);
            _game.Version++;
            return Ok(["test_draw_queued"]);
        }
    }

    public TestRoomResponse ClearQueue()
    {
        lock (_gate)
        {
            var queuedIds = _queuedDrawCards.Select(card => card.Id).ToHashSet(StringComparer.Ordinal);
            _game.DrawPile.RemoveAll(card => queuedIds.Contains(card.Id));
            _queuedDrawCards.Clear();
            _game.Version++;
            return Ok(["test_draw_queue_cleared"]);
        }
    }

    public TestRoomResponse AddCards(TestRoomCardRequest request)
    {
        lock (_gate)
        {
            var player = FindPlayer(request.PlayerId);
            if (player is null)
            {
                return Fail("player_not_found", "没有找到该测试玩家。");
            }
            if (!TryCreateCards(request.Card, request.Count, out var cards, out var error))
            {
                return Fail("invalid_card", error!);
            }

            player.Hand.AddRange(cards);
            _game.Version++;
            return Ok(["test_cards_added"]);
        }
    }

    public TestRoomResponse RemoveCard(TestRoomRemoveCardRequest request)
    {
        lock (_gate)
        {
            var player = FindPlayer(request.PlayerId);
            var removed = player?.Hand.RemoveAll(card => card.Id == request.CardId) ?? 0;
            if (removed == 0)
            {
                return Fail("card_not_found", "没有找到这张测试手牌。");
            }

            if (_game.DrawnCardId == request.CardId)
            {
                _game.DrawnCardId = null;
            }
            _game.Version++;
            return Ok(["test_card_removed"]);
        }
    }

    public TestRoomResponse SetTopCard(TestRoomTopCardRequest request)
    {
        lock (_gate)
        {
            if (!TryCreateCards(request.Card, 1, out var cards, out var error))
            {
                return Fail("invalid_card", error!);
            }

            var card = cards[0];
            CardColor? activeColor = card.Color;
            if (card.Color is null &&
                !string.IsNullOrWhiteSpace(request.ActiveColor) &&
                !TryColor(request.ActiveColor, out activeColor))
            {
                return Fail("invalid_color", "当前颜色无效。");
            }
            if (activeColor is null)
            {
                return Fail("color_required", "万能牌作为顶牌时必须指定当前颜色。");
            }

            _game.DiscardPile.Add(card);
            _game.ActiveColor = activeColor.Value;
            _game.PendingDrawCount = 0;
            _game.MustPlayAfterPenalty = false;
            _game.DrawnCardId = null;
            _game.Version++;
            return Ok(["test_top_card_changed"]);
        }
    }

    public TestRoomResponse ForceTurn(TestRoomPlayerRequest request)
    {
        lock (_gate)
        {
            var index = _game.Players.FindIndex(player => player.PlayerId == request.PlayerId);
            if (index < 0)
            {
                return Fail("player_not_found", "没有找到该测试玩家。");
            }

            _game.CurrentPlayerIndex = index;
            _game.PendingDrawCount = 0;
            _game.MustPlayAfterPenalty = false;
            _game.DrawnCardId = null;
            _game.UnoChallengeTargetPlayerIds.Clear();
            _game.TurnSequence++;
            _game.Version++;
            _game.TurnDeadlineUtc = DateTimeOffset.UtcNow.AddHours(1);
            return Ok(["test_turn_forced"]);
        }
    }

    public TestRoomResponse SetTurnCountdown(TestRoomCountdownRequest request)
    {
        lock (_gate)
        {
            if (_game.Status != MatchStatus.Playing)
            {
                return Fail("match_finished", "测试牌局已经结束，请重置牌局。");
            }

            _game.TurnDeadlineUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(request.Seconds, 1, 3600));
            _game.Version++;
            return Ok(["test_countdown_changed"]);
        }
    }

    private UnoGame CreateGame(int playerCount)
    {
        _matchSequence++;
        return UnoGame.Create(
            $"test-match-{_matchSequence}",
            Enumerable.Range(1, playerCount)
                .Select(index => ($"test-player-{index}", $"玩家 {index}"))
                .ToList(),
            new Random(1000 + _matchSequence),
            DateTimeOffset.UtcNow,
            3600);
    }

    private UnoPlayer? FindPlayer(string playerId) =>
        _game.Players.FirstOrDefault(player => player.PlayerId == playerId);

    private void PrepareQueuedCards()
    {
        var queuedIds = _queuedDrawCards.Select(card => card.Id).ToHashSet(StringComparer.Ordinal);
        _game.DrawPile.RemoveAll(card => queuedIds.Contains(card.Id));
        for (var index = _queuedDrawCards.Count - 1; index >= 0; index--)
        {
            _game.DrawPile.Add(_queuedDrawCards[index]);
        }
    }

    private void SyncQueuedCards()
    {
        var drawPileIds = _game.DrawPile.Select(card => card.Id).ToHashSet(StringComparer.Ordinal);
        _queuedDrawCards.RemoveAll(card => !drawPileIds.Contains(card.Id));
    }

    private bool TryCreateCards(
        TestCardSpec spec,
        int requestedCount,
        out List<UnoCard> cards,
        out string? error)
    {
        cards = [];
        error = null;
        if (!Enum.TryParse<CardKind>(spec.Kind, true, out var kind))
        {
            error = "牌类型无效。";
            return false;
        }

        CardColor? color = null;
        if (kind is not CardKind.Wild and not CardKind.WildDrawFour)
        {
            if (!TryColor(spec.Color, out color))
            {
                error = "该牌必须指定颜色。";
                return false;
            }
        }

        int? number = null;
        if (kind == CardKind.Number)
        {
            if (spec.Number is < 0 or > 9 or null)
            {
                error = "数字牌必须使用 0 到 9。";
                return false;
            }
            number = spec.Number;
        }

        var count = Math.Clamp(requestedCount, 1, 20);
        for (var index = 0; index < count; index++)
        {
            cards.Add(new UnoCard($"test-card-{++_cardSequence}", kind, color, number));
        }
        return true;
    }

    private static bool TryColor(string? value, out CardColor? color)
    {
        if (Enum.TryParse<CardColor>(value, true, out var parsed))
        {
            color = parsed;
            return true;
        }
        color = null;
        return false;
    }

    private TestRoomResponse FromAction(GameActionResult result, string actingPlayerId)
    {
        if (!result.Success)
        {
            return Fail(result.ErrorCode ?? "action_failed", TranslateError(result));
        }

        var distribution = GameEventVisibility.Split(result.Events, actingPlayerId);
        return new TestRoomResponse(
            true,
            BuildSnapshot(),
            PublicEvents: distribution.PublicEvents,
            PrivateEvents: distribution.PrivateEvents);
    }

    private TestRoomResponse Ok(IReadOnlyList<string>? events = null) =>
        new(true, BuildSnapshot(), PublicEvents: events ?? []);

    private TestRoomResponse Fail(string code, string message) =>
        new(false, BuildSnapshot(), code, message, [], new Dictionary<string, IReadOnlyList<string>>());

    private TestRoomSnapshot BuildSnapshot()
    {
        var players = _game.Players.Select((player, index) => new TestRoomPlayerView(
            player.PlayerId,
            player.Name,
            AvatarIds[index % AvatarIds.Length],
            index,
            index == _game.CurrentPlayerIndex,
            player.Hand.Select(ToCardView).ToList())).ToList();
        var current = _game.Players[_game.CurrentPlayerIndex];
        var endVote = _game.EndVote is null
            ? null
            : new TestRoomEndVoteView(
                _game.EndVote.InitiatorPlayerId,
                _game.Players.Single(player => player.PlayerId == _game.EndVote.InitiatorPlayerId).Name,
                _game.EndVote.DeadlineUtc,
                _game.EndVote.ApprovedPlayerIds.ToList());
        return new TestRoomSnapshot(
            _game.MatchId,
            _game.Version,
            _game.TurnSequence,
            _game.ShuffleCount,
            _game.LastPlayedByPlayerId,
            _game.Status.ToString().ToLowerInvariant(),
            _game.WinnerId,
            _game.EndReason,
            _game.CurrentPlayerId,
            current.Name,
            _game.Direction > 0 ? "clockwise" : "counterclockwise",
            _game.ActiveColor.ToString().ToLowerInvariant(),
            ToCardView(_game.TopCard),
            _game.DrawPile.Count,
            _game.PendingDrawCount,
            _game.MustPlayAfterPenalty,
            _game.DrawnCardId,
            current.Hand.Where(card => _game.CanPlay(card, current)).Select(card => card.Id).ToList(),
            _game.UnoChallengeTargetPlayerIds.ToList(),
            _game.TurnDeadlineUtc,
            endVote,
            new Dictionary<string, DateTimeOffset>(_game.EndRequestCooldownUntilUtc),
            _queuedDrawCards.Select(ToCardView).ToList(),
            players);
    }

    private static CardView ToCardView(UnoCard card) => new(
        card.Id,
        char.ToLowerInvariant(card.Kind.ToString()[0]) + card.Kind.ToString()[1..],
        card.Color?.ToString().ToLowerInvariant(),
        card.Number);

    private static string TranslateError(GameActionResult result) => result.ErrorCode switch
    {
        "not_your_turn" => "现在不是该玩家的回合。",
        "card_not_owned" => "该玩家手中没有这张牌。",
        "card_not_playable" => "这张牌现在不能打出。",
        "last_card_must_be_number" => "最后一张牌必须是数字牌。",
        "color_required" => "万能牌必须选择一种颜色。",
        "drawn_card_pending" => "请打出刚摸到的牌，或选择过牌。",
        "nothing_to_pass" => "当前没有可以放弃的新摸牌。",
        "match_finished" => "测试牌局已经结束，请重置牌局。",
        _ => result.Message ?? "操作失败。"
    };
}
