namespace BoardGame.Games.JiJiKill;

public sealed partial class JiJiKillGame
{
    private readonly Random _random;
    private readonly List<SchoolCard> _openingDelayedCards = [];
    private PendingResolution? _pending;
    private DyingResolution? _dying;

    public required string MatchId { get; init; }
    public long Version { get; private set; }
    public SchoolPhase Phase { get; private set; } = SchoolPhase.CharacterSelection;
    public List<SchoolPlayer> Players { get; private set; } = [];
    public List<SchoolCard> DrawPile { get; set; } = [];
    public List<SchoolCard> DiscardPile { get; set; } = [];
    public List<SchoolCard> OpenBookPool { get; private set; } = [];
    public int CurrentPlayerIndex { get; private set; }
    public string CurrentPlayerId => Players[CurrentPlayerIndex].PlayerId;
    public int Week { get; private set; } = 1;
    public int Semester { get; private set; } = 1;
    public bool AttendanceDisabledThisTurn { get; private set; }
    public SchoolPrompt? Prompt { get; private set; }
    public SchoolWinner? Winner { get; private set; }
    public List<string> Log { get; private set; } = [];

    private JiJiKillGame(Random random)
    {
        _random = random;
    }

    public static JiJiKillGame Create(
        string matchId,
        IReadOnlyList<(string PlayerId, string Name)> players,
        Random? random = null)
    {
        if (players.Count is < JiJiKillCatalog.MinIdentityPlayers or > JiJiKillCatalog.MaxIdentityPlayers)
            throw new ArgumentOutOfRangeException(nameof(players), "吉吉杀身份局仅支持4至8人。 ");
        if (players.Select(player => player.PlayerId).Distinct(StringComparer.Ordinal).Count() != players.Count)
            throw new ArgumentException("玩家ID不能重复。", nameof(players));

        random ??= Random.Shared;
        var game = new JiJiKillGame(random)
        {
            MatchId = matchId,
            DrawPile = JiJiKillCatalog.CreateStandardDeck()
        };
        Shuffle(game.DrawPile, random);

        var roles = JiJiKillCatalog.RolesForPlayerCount(players.Count).ToList();
        Shuffle(roles, random);
        var characterPool = JiJiKillCatalog.Characters.Select(character => character.Id).ToList();
        Shuffle(characterPool, random);
        var optionCount = players.Count <= 6 ? 3 : 2;

        for (var index = 0; index < players.Count; index++)
        {
            var source = players[index];
            var role = roles[index];
            game.Players.Add(new SchoolPlayer
            {
                PlayerId = source.PlayerId,
                Name = source.Name,
                SeatIndex = index,
                Role = role,
                RoleRevealed = role == SchoolRole.Principal,
                CharacterOptions = characterPool
                    .Skip(index * optionCount)
                    .Take(optionCount)
                    .ToList()
            });
        }

        game.CurrentPlayerIndex = game.Players.FindIndex(player => player.Role == SchoolRole.Principal);
        game.Log.Add("身份已分配，等待所有玩家选择角色。");
        return game;
    }

    public SchoolActionResult SelectCharacter(string playerId, string characterId)
    {
        if (Phase != SchoolPhase.CharacterSelection)
            return SchoolActionResult.Fail("character_selection_closed", "角色选择已经结束。");
        var player = FindPlayer(playerId);
        if (player is null)
            return SchoolActionResult.Fail("player_not_found", "没有找到该玩家。");
        if (player.CharacterId is not null)
            return SchoolActionResult.Fail("character_already_selected", "你已经选择过角色。");
        if (!player.CharacterOptions.Contains(characterId, StringComparer.Ordinal) ||
            !JiJiKillCatalog.CharacterById.TryGetValue(characterId, out var character))
            return SchoolActionResult.Fail("character_not_offered", "该角色不在你的候选列表中。");
        if (Players.Any(candidate => candidate.CharacterId == characterId))
            return SchoolActionResult.Fail("character_taken", "该角色已被其他玩家选择。");

        player.CharacterId = characterId;
        player.Gpa = character.InitialGpa;
        player.MaxGpa = character.InitialGpa;
        Version++;
        Log.Add($"{player.Name}已选择角色。");

        if (Players.All(candidate => candidate.CharacterId is not null))
            StartMatch();
        return SchoolActionResult.Ok("character_selected");
    }

    public SchoolActionResult EndActionPhase(string playerId)
    {
        var validation = ValidateCurrentActionPlayer(playerId);
        if (validation is not null) return validation;

        var player = CurrentPlayer;
        Phase = player.Hand.Count > player.HandLimit ? SchoolPhase.Discard : SchoolPhase.Preparation;
        Version++;
        if (Phase == SchoolPhase.Discard)
        {
            Prompt = new SchoolPrompt(
                SchoolPromptKind.Discard,
                player.PlayerId,
                $"请弃置{player.Hand.Count - player.HandLimit}张牌，使手牌不超过当前绩点。",
                RequiredCount: player.Hand.Count - player.HandLimit,
                CandidateCardIds: player.Hand.Select(card => card.Id).ToArray());
            return SchoolActionResult.Ok("discard_phase_started");
        }

        FinishTurn();
        return SchoolActionResult.Ok("turn_ended");
    }

    public SchoolActionResult DiscardCards(string playerId, IReadOnlyList<string> cardIds)
    {
        if (Prompt?.Kind != SchoolPromptKind.Discard || Prompt.PlayerId != playerId)
            return SchoolActionResult.Fail("discard_not_expected", "当前不需要你弃牌。");
        if (cardIds.Count != Prompt.RequiredCount || cardIds.Distinct(StringComparer.Ordinal).Count() != cardIds.Count)
            return SchoolActionResult.Fail("discard_count_invalid", $"必须选择{Prompt.RequiredCount}张不同的牌。");
        var player = FindPlayer(playerId)!;
        var cards = cardIds.Select(id => player.Hand.FirstOrDefault(card => card.Id == id)).ToList();
        if (cards.Any(card => card is null))
            return SchoolActionResult.Fail("card_not_in_hand", "选择的牌不在你的手牌中。");

        foreach (var card in cards.OfType<SchoolCard>())
        {
            player.Hand.Remove(card);
            DiscardPile.Add(card);
        }
        Prompt = null;
        Version++;

        if (_pending?.Kind == ResolutionKind.OpeningDiscard)
        {
            _pending = null;
            ContinueTurnOpening();
        }
        else if (_pending?.Kind == ResolutionKind.InspectionDiscard)
        {
            _pending = null;
            CompletePendingResolution();
        }
        else if (_pending?.Kind == ResolutionKind.SkillDiscard)
        {
            _pending = null;
            CompletePendingResolution();
        }
        else
        {
            Phase = SchoolPhase.Preparation;
            FinishTurn();
        }
        return SchoolActionResult.Ok("cards_discarded");
    }

    public int DistanceBetween(string sourcePlayerId, string targetPlayerId)
    {
        var source = FindPlayer(sourcePlayerId) ?? throw new ArgumentException("没有找到来源玩家。", nameof(sourcePlayerId));
        var target = FindPlayer(targetPlayerId) ?? throw new ArgumentException("没有找到目标玩家。", nameof(targetPlayerId));
        if (source == target) return 0;

        var alive = Players.Where(player => player.Alive).OrderBy(player => player.SeatIndex).ToList();
        var sourceIndex = alive.IndexOf(source);
        var targetIndex = alive.IndexOf(target);
        var clockwise = (targetIndex - sourceIndex + alive.Count) % alive.Count;
        var counterClockwise = (sourceIndex - targetIndex + alive.Count) % alive.Count;
        var distance = Math.Min(clockwise, counterClockwise);

        if (source.CharacterId == "laoma") distance--;
        if (source.Equipment.GetValueOrDefault(EquipmentSlot.Transport)?.Kind is SchoolCardKind.ElectricBike or SchoolCardKind.SchoolBus or SchoolCardKind.PrivateCar)
            distance--;
        if (target.Equipment.GetValueOrDefault(EquipmentSlot.Transport)?.Kind is SchoolCardKind.Bicycle or SchoolCardKind.PrivateCar)
            distance++;
        return Math.Max(1, distance);
    }

    public int AttackRange(string playerId)
    {
        var player = FindPlayer(playerId) ?? throw new ArgumentException("没有找到玩家。", nameof(playerId));
        return player.Equipment.GetValueOrDefault(EquipmentSlot.Dormitory)?.AttackRange ?? 1;
    }

    public bool IsInAttackRange(string sourcePlayerId, string targetPlayerId) =>
        DistanceBetween(sourcePlayerId, targetPlayerId) <= AttackRange(sourcePlayerId);

    public SchoolPlayer? FindPlayer(string playerId) =>
        Players.FirstOrDefault(player => player.PlayerId == playerId);

    private SchoolPlayer CurrentPlayer => Players[CurrentPlayerIndex];

    private void StartMatch()
    {
        foreach (var player in Players)
            DrawCards(player, 4);
        Log.Add($"对局开始，校长是{CurrentPlayer.Name}。");
        BeginTurn();
    }

    private void BeginTurn()
    {
        var player = CurrentPlayer;
        Phase = SchoolPhase.Preparation;
        Prompt = null;
        _pending = null;
        _dying = null;
        AttendanceDisabledThisTurn = false;
        player.HandLimitBonus = 0;
        player.RollCallsUsedThisTurn = 0;
        player.DamageTakenThisTurn = 0;
        player.SkillsUsedThisTurn.Clear();
        player.RollCallImmuneThisTurn = false;
        player.SkipActionPhase = player.SkipActionNextTurn;
        player.SkipActionNextTurn = false;
        if (player.SchoolBusCards.Count > 0)
        {
            player.Hand.AddRange(player.SchoolBusCards);
            player.SchoolBusCards.Clear();
        }

        Log.Add($"第{Semester}学期第{Week}周，{player.Name}的回合开始。");
        _openingDelayedCards.Clear();
        _openingDelayedCards.AddRange(player.DelayedCards);
        ContinueTurnOpening();
    }

    private void ContinueTurnOpening()
    {
        if (Phase == SchoolPhase.Finished || Prompt is not null || _dying is not null) return;
        Phase = SchoolPhase.Judgment;
        if (_openingDelayedCards.Count > 0)
        {
            var delayed = _openingDelayedCards[0];
            _openingDelayedCards.RemoveAt(0);
            ResolveDelayedCard(CurrentPlayer, delayed);
            return;
        }

        Phase = SchoolPhase.Draw;
        if (CurrentPlayer.CharacterId == "pingge")
        {
            Prompt = new SchoolPrompt(
                SchoolPromptKind.DrawChoice,
                CurrentPlayer.PlayerId,
                "是否发动“躺平”：本回合少摸1张且不能成为点名目标？");
            return;
        }
        CompleteDrawPhase(false);
    }

    private void CompleteDrawPhase(bool useLyingFlat)
    {
        var player = CurrentPlayer;
        if (useLyingFlat)
        {
            player.RollCallImmuneThisTurn = true;
            DrawCards(player, 1);
            Log.Add($"{player.Name}发动躺平，本回合不能成为点名目标。");
        }
        else
        {
            var drawCount = player.CharacterId == "yishen" && player.AwakenedSkills.Contains("gpa-overflow") ? 3 : 2;
            DrawCards(player, drawCount);
        }
        Phase = player.SkipActionPhase ? SchoolPhase.Discard : SchoolPhase.Action;
        Version++;

        if (Phase == SchoolPhase.Discard)
        {
            Log.Add($"{player.Name}跳过出牌阶段。");
            if (player.Hand.Count > player.HandLimit)
            {
                Prompt = new SchoolPrompt(
                    SchoolPromptKind.Discard,
                    player.PlayerId,
                    $"请弃置{player.Hand.Count - player.HandLimit}张牌。",
                    RequiredCount: player.Hand.Count - player.HandLimit,
                    CandidateCardIds: player.Hand.Select(card => card.Id).ToArray());
            }
            else
            {
                Phase = SchoolPhase.Preparation;
                FinishTurn();
            }
        }
    }

    private void FinishTurn()
    {
        if (Phase == SchoolPhase.Finished) return;
        var player = CurrentPlayer;
        if (player.Equipment.GetValueOrDefault(EquipmentSlot.Clothing)?.Kind == SchoolCardKind.Pajamas &&
            player.DamageTakenThisTurn == 0)
            Heal(player, 1, "睡衣");
        if (player.CharacterId == "daxiong" && player.DamageTakenThisTurn == 0)
            DrawCards(player, 1);
        if (player.CharacterId == "laozhuo" && player.Hand.Count == 0)
            DrawCards(player, 2);
        if (player.SchoolBusCards.Count > 0)
        {
            player.Hand.AddRange(player.SchoolBusCards);
            player.SchoolBusCards.Clear();
        }

        var endedLastSeat = NextAliveIndex(CurrentPlayerIndex) <= CurrentPlayerIndex;
        if (endedLastSeat)
        {
            foreach (var candidate in Players.Where(candidate => candidate.Alive && candidate.CharacterId == "binbin"))
                Heal(candidate, 1, "认真");
        }

        AdvanceTimeline();
        CurrentPlayerIndex = NextAliveIndex(CurrentPlayerIndex);
        Version++;
        BeginTurn();
    }

    private void AdvanceTimeline()
    {
        Week++;
        if (Week == 8)
        {
            ResolveEventByKind(SchoolCardKind.ClubRecruitment, "期中周");
        }
        else if (Week > 16)
        {
            ResolveEventByKind(SchoolCardKind.CafeteriaBonus, "期末周");
            Semester++;
            Week = 1;
            foreach (var player in Players.Where(player => player.Alive))
            {
                player.MaxGpa++;
                player.Gpa++;
            }
            Log.Add("全员撑过一个学期，绩点上限与当前绩点各增加1点。");
        }
    }

    private void DrawCards(SchoolPlayer player, int count)
    {
        var drawn = 0;
        while (drawn < count && Phase != SchoolPhase.Finished)
        {
            if (!TryDrawTopCard(out var card)) break;
            if (card.Category == SchoolCardCategory.Event)
            {
                ResolveEvent(card);
                DiscardPile.Add(card);
                continue;
            }
            player.Hand.Add(card);
            drawn++;
            CheckAwakening(player);
        }
        if (drawn > 0) Log.Add($"{player.Name}摸了{drawn}张牌。");
    }

    private SchoolCard DrawJudgmentCard()
    {
        if (!TryDrawTopCard(out var card))
            throw new InvalidOperationException("没有可用于判定的牌。 ");
        DiscardPile.Add(card);
        Log.Add($"判定牌为{card.Name}（{SuitName(card.Suit)}{card.Rank}）。");
        if (card.Category == SchoolCardCategory.Event)
            ResolveEvent(card);
        return card;
    }

    private bool TryDrawTopCard(out SchoolCard card)
    {
        if (DrawPile.Count == 0)
        {
            if (DiscardPile.Count == 0)
            {
                card = null!;
                return false;
            }
            DrawPile.AddRange(DiscardPile);
            DiscardPile.Clear();
            Shuffle(DrawPile, _random);
            Log.Add("摸牌堆已用尽，弃牌堆重新洗入。");
        }
        card = DrawPile[^1];
        DrawPile.RemoveAt(DrawPile.Count - 1);
        return true;
    }

    private void ResolveEvent(SchoolCard card) => ResolveEventByKind(card.Kind, card.Name);

    private void ResolveEventByKind(SchoolCardKind kind, string source)
    {
        Log.Add($"校园事件“{source}”触发。");
        switch (kind)
        {
            case SchoolCardKind.CafeteriaBonus:
                foreach (var player in Players.Where(player => player.Alive)) Heal(player, 1, source);
                break;
            case SchoolCardKind.PowerOutage:
                foreach (var player in Players.Where(player => player.Alive && player.Hand.Count > 0))
                    DiscardRandomHandCard(player, source);
                break;
            case SchoolCardKind.ClubRecruitment:
                foreach (var player in Players.Where(player => player.Alive)) DrawCards(player, 1);
                break;
            case SchoolCardKind.PrincipalInspection:
                AttendanceDisabledThisTurn = true;
                break;
        }
    }

    private void Heal(SchoolPlayer player, int amount, string source)
    {
        var before = player.Gpa;
        player.Gpa = Math.Min(player.MaxGpa, player.Gpa + amount);
        if (player.Gpa > before) Log.Add($"{player.Name}因{source}回复{player.Gpa - before}点绩点。");
    }

    private int NextAliveIndex(int index)
    {
        for (var step = 1; step <= Players.Count; step++)
        {
            var candidate = (index + step) % Players.Count;
            if (Players[candidate].Alive) return candidate;
        }
        return index;
    }

    private SchoolActionResult? ValidateCurrentActionPlayer(string playerId)
    {
        if (Phase != SchoolPhase.Action)
            return SchoolActionResult.Fail("not_action_phase", "当前不是出牌阶段。");
        if (Prompt is not null || _dying is not null)
            return SchoolActionResult.Fail("response_pending", "请先完成当前响应。");
        if (CurrentPlayerId != playerId)
            return SchoolActionResult.Fail("not_your_turn", "现在不是你的回合。");
        return null;
    }

    private void DiscardRandomHandCard(SchoolPlayer player, string source)
    {
        if (player.Hand.Count == 0) return;
        var index = _random.Next(player.Hand.Count);
        var card = player.Hand[index];
        player.Hand.RemoveAt(index);
        DiscardPile.Add(card);
        Log.Add($"{player.Name}因{source}弃置1张手牌。");
    }

    private void CheckAwakening(SchoolPlayer player)
    {
        if (player.CharacterId == "tutu" && player.Hand.Count >= 10 && player.AwakenedSkills.Add("never-short-of-capsules"))
        {
            player.SkillsUsedThisTurn.Remove("dagiao");
            Log.Add($"{player.Name}觉醒“胶多不愁”，本回合可再次发动打胶。");
        }
    }

    private static string SuitName(SchoolSuit suit) => suit switch
    {
        SchoolSuit.Hearts => "红桃",
        SchoolSuit.Diamonds => "方块",
        SchoolSuit.Clubs => "梅花",
        SchoolSuit.Spades => "黑桃",
        _ => suit.ToString()
    };

    private static void Shuffle<T>(IList<T> items, Random random)
    {
        for (var index = items.Count - 1; index > 0; index--)
        {
            var swapIndex = random.Next(index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }
}
