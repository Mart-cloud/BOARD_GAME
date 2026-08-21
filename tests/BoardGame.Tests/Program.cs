using BoardGame.Common;
using BoardGame.Games.JiJiKill;
using BoardGame.Games.Uno;

var tests = new (string Name, Action Run)[]
{
    ("JiJi Kill standard deck contains the documented 108 cards", JiJiKillDeckMatchesRules),
    ("JiJi Kill identity roles match four through eight players", JiJiKillRoleDistributionsMatchRules),
    ("JiJi Kill starts after every player selects a character", JiJiKillStartsAfterCharacterSelection),
    ("JiJi Kill roll call waits for attendance and deals GPA loss on pass", JiJiKillRollCallResponseWorks),
    ("JiJi Kill distance applies transport equipment", JiJiKillDistanceAppliesTransport),
    ("JiJi Kill clothes pole follows an answered roll call", JiJiKillClothesPoleFollowsRollCall),
    ("JiJi Kill folding chair converts attendance into a forced hit", JiJiKillFoldingChairForcesHit),
    ("JiJi Kill cheat sheet lets the target discard a hand card", JiJiKillCheatSheetChoiceWorks),
    ("JiJi Kill student union card lets the source choose equipment", JiJiKillStudentUnionCardChoosesEquipment),
    ("JiJi Kill Aqiang combo deals one additional GPA loss", JiJiKillAqiangComboWorks),
    ("deck contains 108 unique cards", DeckContains108UniqueCards),
    ("game deals seven cards and opens with a number", GameDealsCorrectly),
    ("ten-player game deals safely", TenPlayerGameDealsSafely),
    ("empty draw pile is rebuilt immediately from discarded cards", DrawPileRebuildsImmediately),
    ("a twelve-card penalty crosses the draw-pile boundary without changing the deck", PenaltyDrawCrossesPileBoundary),
    ("an insufficient deck draws only real cards without duplication", InsufficientDeckDrawsOnlyAvailableCards),
    ("an entirely exhausted deck passes safely", ExhaustedDeckPassesSafely),
    ("non-current player cannot act", NonCurrentPlayerCannotAct),
    ("normal draw allows any playable card in hand", NormalDrawAllowsAnyPlayableCard),
    ("a turn waits for play or pass after an unplayable draw", UnplayableDrawWaitsForPass),
    ("wild card requires a selected color", WildRequiresColor),
    ("wild draw four is always playable on a normal turn", WildDrawFourIsAlwaysPlayable),
    ("opening color allows wilds and matching action cards", OpeningColorAllowsWildsAndMatchingActions),
    ("passing after a draw restores every normal option for the next player", PassRestoresNextPlayerOptions),
    ("draw two stacks across colors", DrawTwoStacksAcrossColors),
    ("wild draw four stacks on draw two", WildDrawFourStacksOnDrawTwo),
    ("wild draw four blocks draw two but accepts another four", WildDrawFourStackRules),
    ("taking a draw penalty keeps the turn for one play", PenaltyDrawKeepsTurn),
    ("declining post-penalty play starts a normal draw choice", PostPenaltyDrawWaitsForChoice),
    ("timing out on a draw penalty draws only the accumulated penalty", PenaltyTimeoutEndsTurn),
    ("timing out after a normal draw passes without drawing again", NormalDrawTimeoutEndsTurn),
    ("an action card cannot be played as the final card", ActionCardCannotFinish),
    ("a number card can be played as the final card", NumberCardCanFinish),
    ("missing UNO opens a challenge without automatic penalty", MissingUnoOpensChallenge),
    ("declaring UNO prevents a challenge", DeclaredUnoPreventsChallenge),
    ("UNO announcement delays the next turn countdown", UnoAnnouncementDelaysNextTurn),
    ("challenging a remaining number card succeeds", NumberCardChallengeSucceeds),
    ("challenging a remaining action card fails", ActionCardChallengeFails),
    ("an UNO challenge closes only the target window", ChallengeClosesOnlyTargetWindow),
    ("a failed UNO challenge closes only the target window", FailedChallengeClosesOnlyTargetWindow),
    ("UNO challenge expires when the target turn begins", ChallengeExpiresOnTargetTurn),
    ("end-match request cooldown is per player", EndRequestCooldownIsPerPlayer),
    ("all players must approve an early end", UnanimousEndVoteFinishesWithoutWinner),
    ("rejecting an end vote keeps the match running", RejectingEndVoteKeepsMatchRunning),
    ("an end vote expires after thirty seconds", EndVoteExpiresAfterThirtySeconds),
    ("shared realtime policy requires at least one approval", SharedRealtimePolicyRequiresApproval),
    ("two-player reverse gives the same player another turn", ReverseInTwoPlayerGame),
    ("automated match reaches a winner", AutomatedMatchFinishes)
};

var failures = new List<string>();
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS  {test.Name}");
    }
    catch (Exception exception)
    {
        failures.Add(test.Name);
        Console.WriteLine($"FAIL  {test.Name}: {exception.Message}");
    }
}

Console.WriteLine($"\n{tests.Length - failures.Count}/{tests.Length} tests passed.");
return failures.Count == 0 ? 0 : 1;

static void JiJiKillDeckMatchesRules()
{
    var deck = JiJiKillCatalog.CreateStandardDeck();
    Equal(108, deck.Count);
    Equal(108, deck.Select(card => card.Id).Distinct().Count());
    Equal(30, deck.Count(card => card.Kind == SchoolCardKind.RollCall));
    Equal(9, deck.Count(card => card.Kind == SchoolCardKind.RollCall && card.IsRed));
    Equal(15, deck.Count(card => card.Kind == SchoolCardKind.Attendance));
    True(deck.Where(card => card.Kind == SchoolCardKind.Attendance).All(card => card.IsRed));
    Equal(8, deck.Count(card => card.Kind == SchoolCardKind.Capsule));
    Equal(23, deck.Count(card => card.Category == SchoolCardCategory.Equipment));
    Equal(4, deck.Count(card => card.Category == SchoolCardCategory.Event));
    Equal(18, JiJiKillCatalog.Characters.Count);
}

static void JiJiKillRoleDistributionsMatchRules()
{
    for (var playerCount = 4; playerCount <= 8; playerCount++)
    {
        var roles = JiJiKillCatalog.RolesForPlayerCount(playerCount);
        Equal(playerCount, roles.Count);
        Equal(1, roles.Count(role => role == SchoolRole.Principal));
        Equal(1, roles.Count(role => role == SchoolRole.Grinder));
        True(roles.Any(role => role == SchoolRole.Monitor));
        True(roles.Any(role => role == SchoolRole.Truant));
    }
}

static void JiJiKillStartsAfterCharacterSelection()
{
    var game = NewJiJiKillGame();
    Equal(SchoolPhase.Action, game.Phase);
    True(game.Players.All(player => player.CharacterId is not null));
    True(game.Players.All(player => player.Hand.Count >= 4));
    Equal(SchoolRole.Principal, game.FindPlayer(game.CurrentPlayerId)!.Role);
    True(game.FindPlayer(game.CurrentPlayerId)!.RoleRevealed);
    Equal(1, game.Week);
}

static void JiJiKillRollCallResponseWorks()
{
    var game = NewJiJiKillGame(41);
    var source = game.FindPlayer(game.CurrentPlayerId)!;
    var target = game.Players
        .Where(player => player.Alive && player != source)
        .OrderBy(player => game.DistanceBetween(source.PlayerId, player.PlayerId))
        .First();
    var rollCall = TakeSchoolCard(game, SchoolCardKind.RollCall, card => card.IsBlack);
    source.Hand.Add(rollCall);
    var before = target.Gpa;

    var played = game.PlayCard(source.PlayerId, rollCall.Id, [target.PlayerId]);
    True(played.Success);
    Equal(SchoolPromptKind.Attendance, game.Prompt!.Kind);
    Equal(target.PlayerId, game.Prompt.PlayerId);

    var passed = game.Respond(target.PlayerId, option: "pass");
    True(passed.Success);
    Equal(before - 1, target.Gpa);
    True(game.Prompt is null || game.Prompt.Kind == SchoolPromptKind.DyingRescue);
}

static void JiJiKillDistanceAppliesTransport()
{
    var game = NewJiJiKillGame(67);
    var source = game.Players[0];
    var target = game.Players[2];
    Equal(2, game.DistanceBetween(source.PlayerId, target.PlayerId));

    var electricBike = TakeSchoolCard(game, SchoolCardKind.ElectricBike);
    source.Equipment[EquipmentSlot.Transport] = electricBike;
    Equal(1, game.DistanceBetween(source.PlayerId, target.PlayerId));

    source.Equipment.Clear();
    var bicycle = TakeSchoolCard(game, SchoolCardKind.Bicycle);
    target.Equipment[EquipmentSlot.Transport] = bicycle;
    Equal(3, game.DistanceBetween(source.PlayerId, target.PlayerId));
}

static void JiJiKillClothesPoleFollowsRollCall()
{
    var game = NewJiJiKillGame(71);
    var (source, target) = NearestJiJiKillPlayers(game);
    source.CharacterId = "binbin";
    target.CharacterId = "binbin";
    source.Equipment[EquipmentSlot.Dormitory] = TakeSchoolCard(game, SchoolCardKind.ClothesPole);
    var first = TakeSchoolCard(game, SchoolCardKind.RollCall);
    var followUp = TakeSchoolCard(game, SchoolCardKind.RollCall);
    var attendance = TakeSchoolCard(game, SchoolCardKind.Attendance);
    source.Hand.AddRange([first, followUp]);
    target.Hand.Add(attendance);
    var before = target.Gpa;

    True(game.PlayCard(source.PlayerId, first.Id, [target.PlayerId]).Success);
    True(game.Respond(target.PlayerId, [attendance.Id]).Success);
    Equal(SchoolPromptKind.RollCallAfterAttendance, game.Prompt!.Kind);
    True(game.Respond(source.PlayerId, [followUp.Id], "follow_up").Success);
    Equal(SchoolPromptKind.Attendance, game.Prompt!.Kind);
    True(game.Respond(target.PlayerId, option: "pass").Success);
    Equal(before - 1, target.Gpa);
}

static void JiJiKillFoldingChairForcesHit()
{
    var game = NewJiJiKillGame(73);
    var (source, target) = NearestJiJiKillPlayers(game);
    source.CharacterId = "binbin";
    target.CharacterId = "binbin";
    source.Equipment[EquipmentSlot.Dormitory] = TakeSchoolCard(game, SchoolCardKind.FoldingChair);
    var rollCall = TakeSchoolCard(game, SchoolCardKind.RollCall);
    var attendance = TakeSchoolCard(game, SchoolCardKind.Attendance);
    var paymentOne = TakeSchoolCard(game, SchoolCardKind.Scholarship);
    var paymentTwo = TakeSchoolCard(game, SchoolCardKind.SurpriseInspection);
    source.Hand.AddRange([rollCall, paymentOne, paymentTwo]);
    target.Hand.Add(attendance);
    var before = target.Gpa;

    var played = game.PlayCard(source.PlayerId, rollCall.Id, [target.PlayerId]);
    if (!played.Success) throw new InvalidOperationException(played.Message);
    var answered = game.Respond(target.PlayerId, [attendance.Id]);
    if (!answered.Success) throw new InvalidOperationException(answered.Message);
    Equal(SchoolPromptKind.RollCallAfterAttendance, game.Prompt!.Kind);
    var forced = game.Respond(source.PlayerId, [paymentOne.Id, paymentTwo.Id], "force_hit");
    if (!forced.Success) throw new InvalidOperationException(forced.Message);
    Equal(before - 1, target.Gpa);
}

static void JiJiKillCheatSheetChoiceWorks()
{
    var game = NewJiJiKillGame(79);
    var (source, target) = NearestJiJiKillPlayers(game);
    source.CharacterId = "binbin";
    target.CharacterId = "binbin";
    source.Equipment[EquipmentSlot.Book] = TakeSchoolCard(game, SchoolCardKind.CheatSheet);
    var rollCall = TakeSchoolCard(game, SchoolCardKind.RollCall);
    source.Hand.Add(rollCall);
    var discarded = target.Hand[0];

    True(game.PlayCard(source.PlayerId, rollCall.Id, [target.PlayerId]).Success);
    Equal(SchoolPromptKind.CheatSheetChoice, game.Prompt!.Kind);
    True(game.Respond(target.PlayerId, [discarded.Id], "discard").Success);
    True(target.Hand.All(card => card.Id != discarded.Id));
    Equal(SchoolPromptKind.Attendance, game.Prompt!.Kind);
}

static void JiJiKillAqiangComboWorks()
{
    var game = NewJiJiKillGame(83);
    var (source, target) = NearestJiJiKillPlayers(game);
    source.CharacterId = "aqiang";
    target.CharacterId = "binbin";
    var rollCall = TakeSchoolCard(game, SchoolCardKind.RollCall);
    var payment = TakeSchoolCard(game, SchoolCardKind.Scholarship);
    source.Hand.AddRange([rollCall, payment]);
    var before = target.Gpa;

    True(game.PlayCard(source.PlayerId, rollCall.Id, [target.PlayerId]).Success);
    True(game.Respond(target.PlayerId, option: "pass").Success);
    Equal(SchoolPromptKind.ComboChoice, game.Prompt!.Kind);
    True(game.Respond(source.PlayerId, [payment.Id], "combo").Success);
    Equal(before - 2, target.Gpa);
    True(source.SkillsUsedThisTurn.Contains("combo"));
}

static void JiJiKillStudentUnionCardChoosesEquipment()
{
    var game = NewJiJiKillGame(89);
    var (source, target) = NearestJiJiKillPlayers(game);
    source.CharacterId = "binbin";
    target.CharacterId = "binbin";
    source.Equipment[EquipmentSlot.Book] = TakeSchoolCard(game, SchoolCardKind.StudentUnionCard);
    var targetEquipment = TakeSchoolCard(game, SchoolCardKind.OrdinaryDormitory);
    target.Equipment[EquipmentSlot.Dormitory] = targetEquipment;
    var rollCall = TakeSchoolCard(game, SchoolCardKind.RollCall);
    source.Hand.Add(rollCall);

    True(game.PlayCard(source.PlayerId, rollCall.Id, [target.PlayerId]).Success);
    True(game.Respond(target.PlayerId, option: "pass").Success);
    Equal(SchoolPromptKind.ConfiscateChoice, game.Prompt!.Kind);
    True(game.Respond(source.PlayerId, [targetEquipment.Id], "confiscate").Success);
    True(!target.Equipment.ContainsKey(EquipmentSlot.Dormitory));
    True(game.DiscardPile.Any(card => card.Id == targetEquipment.Id));
}

static (SchoolPlayer Source, SchoolPlayer Target) NearestJiJiKillPlayers(JiJiKillGame game)
{
    var source = game.FindPlayer(game.CurrentPlayerId)!;
    var target = game.Players
        .Where(player => player.Alive && player != source)
        .OrderBy(player => game.DistanceBetween(source.PlayerId, player.PlayerId))
        .First();
    return (source, target);
}

static JiJiKillGame NewJiJiKillGame(int seed = 23)
{
    var game = JiJiKillGame.Create(
        "school-match-test",
        Enumerable.Range(1, 4).Select(index => ($"school-{index}", $"Student {index}")).ToList(),
        new Random(seed));
    foreach (var player in game.Players)
    {
        var result = game.SelectCharacter(player.PlayerId, player.CharacterOptions[0]);
        if (!result.Success) throw new InvalidOperationException(result.Message);
    }
    if (game.Prompt?.Kind == SchoolPromptKind.DrawChoice)
    {
        var result = game.Respond(game.CurrentPlayerId, option: "normal");
        if (!result.Success) throw new InvalidOperationException(result.Message);
    }
    return game;
}

static SchoolCard TakeSchoolCard(
    JiJiKillGame game,
    SchoolCardKind kind,
    Func<SchoolCard, bool>? predicate = null)
{
    predicate ??= _ => true;
    foreach (var player in game.Players)
    {
        var handCard = player.Hand.FirstOrDefault(card => card.Kind == kind && predicate(card));
        if (handCard is not null)
        {
            player.Hand.Remove(handCard);
            return handCard;
        }
    }
    var drawCard = game.DrawPile.FirstOrDefault(card => card.Kind == kind && predicate(card));
    if (drawCard is not null)
    {
        game.DrawPile.Remove(drawCard);
        return drawCard;
    }
    var discardCard = game.DiscardPile.First(card => card.Kind == kind && predicate(card));
    game.DiscardPile.Remove(discardCard);
    return discardCard;
}

static UnoGame NewGame(int players = 2, int seed = 7) => UnoGame.Create(
    "match-test",
    Enumerable.Range(1, players).Select(i => ($"player-{i}", $"Player {i}")).ToList(),
    new Random(seed),
    DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

static void DeckContains108UniqueCards()
{
    var deck = UnoDeck.Create();
    Equal(108, deck.Count);
    Equal(108, deck.Select(card => card.Id).Distinct().Count());
}

static void GameDealsCorrectly()
{
    var game = NewGame(4);
    True(game.Players.All(player => player.Hand.Count == 7));
    Equal(CardKind.Number, game.TopCard.Kind);
    Equal(79, game.DrawPile.Count);
}

static void TenPlayerGameDealsSafely()
{
    var game = NewGame(10, 19);
    Equal(10, game.Players.Count);
    True(game.Players.All(player => player.Hand.Count == 7));
    Equal(37, game.DrawPile.Count);
}

static void DrawPileRebuildsImmediately()
{
    var game = ControlledGame();
    game.DrawPile = [new UnoCard("last-draw", CardKind.Number, CardColor.Blue, 2)];
    game.DiscardPile =
    [
        new UnoCard("old-red", CardKind.Number, CardColor.Red, 1),
        new UnoCard("old-green", CardKind.Number, CardColor.Green, 4),
        new UnoCard("top", CardKind.Number, CardColor.Red, 5)
    ];

    var result = game.DrawCard(game.CurrentPlayerId, random: new Random(31));

    True(result.Success);
    Equal(1L, game.ShuffleCount);
    Equal(2, game.DrawPile.Count);
    Equal(1, game.DiscardPile.Count);
    Equal("top", game.TopCard.Id);
}

static void PenaltyDrawCrossesPileBoundary()
{
    var game = ControlledGame();
    var player = game.Players[game.CurrentPlayerIndex];
    game.DrawPile = Enumerable.Range(1, 4)
        .Select(index => new UnoCard($"draw-{index}", CardKind.Number, CardColor.Blue, index))
        .ToList();
    game.DiscardPile = Enumerable.Range(1, 8)
        .Select(index => new UnoCard($"discard-{index}", CardKind.Number, CardColor.Green, index))
        .Append(new UnoCard("top", CardKind.Number, CardColor.Red, 5))
        .ToList();
    game.PendingDrawCount = 12;
    var beforeHandCount = player.Hand.Count;
    var beforeIds = AllCardIds(game).Order().ToList();

    var result = game.DrawCard(player.PlayerId, random: new Random(41));

    True(result.Success);
    Equal(beforeHandCount + 12, player.Hand.Count);
    Equal(0, game.DrawPile.Count);
    Equal(1, game.DiscardPile.Count);
    Equal("top", game.TopCard.Id);
    Equal(1L, game.ShuffleCount);
    Equal(0, game.PendingDrawCount);
    True(game.MustPlayAfterPenalty);
    EqualCardCollections(beforeIds, AllCardIds(game));
}

static void InsufficientDeckDrawsOnlyAvailableCards()
{
    var game = NewGame(10, 23);
    var player = game.Players[game.CurrentPlayerIndex];
    var availableCardCount = game.DrawPile.Count;
    game.PendingDrawCount = availableCardCount + 3;
    var beforeHandCount = player.Hand.Count;
    var beforeIds = AllCardIds(game).Order().ToList();

    var result = game.DrawCard(player.PlayerId, random: new Random(42));

    True(result.Success);
    True(result.Events!.Contains("draw_pile_exhausted"));
    Equal(beforeHandCount + availableCardCount, player.Hand.Count);
    Equal(0, game.DrawPile.Count);
    Equal(1, game.DiscardPile.Count);
    Equal(0, game.PendingDrawCount);
    True(game.MustPlayAfterPenalty);
    Equal(108, AllCardIds(game).Count);
    EqualCardCollections(beforeIds, AllCardIds(game));
}

static void ExhaustedDeckPassesSafely()
{
    var game = ControlledGame();
    game.DrawPile.Clear();
    game.DiscardPile = [new UnoCard("top", CardKind.Number, CardColor.Red, 5)];
    var currentPlayerId = game.CurrentPlayerId;
    var beforeIds = AllCardIds(game).Order().ToList();

    var result = game.DrawCard(currentPlayerId, random: new Random(43));

    True(result.Success);
    True(result.Events!.Contains("draw_pile_exhausted"));
    Equal("player-2", game.CurrentPlayerId);
    False(game.HasDrawnThisTurn);
    EqualCardCollections(beforeIds, AllCardIds(game));
}

static void NonCurrentPlayerCannotAct()
{
    var game = NewGame();
    var result = game.DrawCard("player-2");
    False(result.Success);
    Equal("not_your_turn", result.ErrorCode);
}

static void NormalDrawAllowsAnyPlayableCard()
{
    var game = ControlledGame();
    var player = game.Players[0];
    var playableInHand = new UnoCard("existing-red", CardKind.Number, CardColor.Red, 7);
    var drawn = new UnoCard("drawn-blue", CardKind.Number, CardColor.Blue, 8);
    player.Hand = [playableInHand, new UnoCard("filler", CardKind.Number, CardColor.Green, 1)];
    game.DrawPile.Add(drawn);
    var before = player.Hand.Count;

    var result = game.DrawCard(player.PlayerId, random: new Random(3));
    True(result.Success);
    Equal(before + 1, player.Hand.Count);
    Equal(player.PlayerId, game.CurrentPlayerId);
    True(game.HasDrawnThisTurn);
    True(game.CanPlay(playableInHand, player));
    False(game.CanPlay(drawn, player));

    var play = game.PlayCard(player.PlayerId, playableInHand.Id, null, true);
    True(play.Success);
    True(play.Events!.Contains("post_draw_card_played"));
    Equal("player-2", game.CurrentPlayerId);
    False(game.HasDrawnThisTurn);
}

static void UnplayableDrawWaitsForPass()
{
    var game = ControlledGame();
    var player = game.Players[0];
    var drawn = new UnoCard("drawn-blue", CardKind.Number, CardColor.Blue, 8);
    game.DrawPile.Add(drawn);

    True(game.DrawCard(player.PlayerId, random: new Random(3)).Success);
    Equal(player.PlayerId, game.CurrentPlayerId);
    True(game.HasDrawnThisTurn);
    False(game.CanPlay(drawn, player));
    False(game.DrawCard(player.PlayerId).Success);
    True(game.PassAfterDraw(player.PlayerId).Success);
    Equal("player-2", game.CurrentPlayerId);
}

static void WildRequiresColor()
{
    var game = NewGame();
    var player = game.Players[0];
    var wild = new UnoCard("test-wild", CardKind.Wild);
    player.Hand.Add(wild);
    var result = game.PlayCard(player.PlayerId, wild.Id, null, true);
    False(result.Success);
    Equal("color_required", result.ErrorCode);
}

static void WildDrawFourIsAlwaysPlayable()
{
    var game = NewGame();
    var player = game.Players[0];
    player.Hand.Clear();
    player.Hand.Add(new UnoCard("matching", CardKind.Number, game.ActiveColor, 8));
    var wildFour = new UnoCard("wild-four", CardKind.WildDrawFour);
    player.Hand.Add(wildFour);
    True(game.CanPlay(wildFour, player));
}

static void OpeningColorAllowsWildsAndMatchingActions()
{
    var game = NewGame(3, 31);
    var player = game.Players[0];
    var color = game.ActiveColor;
    var otherColor = color == CardColor.Blue ? CardColor.Red : CardColor.Blue;
    var wild = new UnoCard("opening-wild", CardKind.Wild);
    var wildFour = new UnoCard("opening-wild-four", CardKind.WildDrawFour);
    var drawTwo = new UnoCard("opening-draw-two", CardKind.DrawTwo, color);
    var skip = new UnoCard("opening-skip", CardKind.Skip, color);
    var reverse = new UnoCard("opening-reverse", CardKind.Reverse, color);
    var offColor = new UnoCard("opening-off-color", CardKind.Number, otherColor, 8);
    player.Hand = [wild, wildFour, drawTwo, skip, reverse, offColor];

    True(game.CanPlay(wild, player));
    True(game.CanPlay(wildFour, player));
    True(game.CanPlay(drawTwo, player));
    True(game.CanPlay(skip, player));
    True(game.CanPlay(reverse, player));
    False(game.CanPlay(offColor, player));
}

static void PassRestoresNextPlayerOptions()
{
    var game = ControlledGame();
    game.DiscardPile = [new UnoCard("blue-opening", CardKind.Number, CardColor.Blue, 5)];
    game.ActiveColor = CardColor.Blue;
    var first = game.Players[0];
    var second = game.Players[1];
    first.Hand =
    [
        new UnoCard("first-wild", CardKind.Wild),
        new UnoCard("first-wild-four", CardKind.WildDrawFour),
        new UnoCard("first-filler", CardKind.Number, CardColor.Red, 1)
    ];
    var nextOptions = new[]
    {
        new UnoCard("next-wild", CardKind.Wild),
        new UnoCard("next-wild-four", CardKind.WildDrawFour),
        new UnoCard("next-draw-two", CardKind.DrawTwo, CardColor.Blue),
        new UnoCard("next-skip", CardKind.Skip, CardColor.Blue),
        new UnoCard("next-reverse", CardKind.Reverse, CardColor.Blue)
    };
    second.Hand = [.. nextOptions, new UnoCard("next-filler", CardKind.Number, CardColor.Red, 2)];
    game.DrawPile.Add(new UnoCard("unplayable-draw", CardKind.Number, CardColor.Red, 8));

    True(game.DrawCard(first.PlayerId, random: new Random(32)).Success);
    True(game.PassAfterDraw(first.PlayerId).Success);
    Equal(second.PlayerId, game.CurrentPlayerId);
    False(game.HasDrawnThisTurn);
    True(nextOptions.All(card => game.CanPlay(card, second)));
}

static void DrawTwoStacksAcrossColors()
{
    var game = ControlledGame();
    var first = new UnoCard("red-plus-two", CardKind.DrawTwo, CardColor.Red);
    var second = new UnoCard("blue-plus-two", CardKind.DrawTwo, CardColor.Blue);
    game.Players[0].Hand = [first, new UnoCard("first-filler", CardKind.Number, CardColor.Green, 1)];
    game.Players[1].Hand = [second, new UnoCard("second-filler", CardKind.Number, CardColor.Green, 2)];

    True(game.PlayCard("player-1", first.Id, null, true).Success);
    Equal(2, game.PendingDrawCount);
    Equal("player-2", game.CurrentPlayerId);
    Equal(2, game.Players[1].Hand.Count);
    True(game.CanPlay(second, game.Players[1]));

    True(game.PlayCard("player-2", second.Id, null, true, game.TurnStartsUtc).Success);
    Equal(4, game.PendingDrawCount);
    Equal("player-3", game.CurrentPlayerId);
}

static void WildDrawFourStacksOnDrawTwo()
{
    var game = ControlledGame();
    var plusTwo = new UnoCard("plus-two", CardKind.DrawTwo, CardColor.Red);
    var plusFour = new UnoCard("plus-four", CardKind.WildDrawFour);
    game.Players[0].Hand = [plusTwo, new UnoCard("first-filler", CardKind.Number, CardColor.Green, 1)];
    game.Players[1].Hand =
    [
        plusFour,
        new UnoCard("matching-color", CardKind.Number, CardColor.Red, 8)
    ];

    True(game.PlayCard("player-1", plusTwo.Id, null, true).Success);
    True(game.CanPlay(plusFour, game.Players[1]));
    True(game.PlayCard("player-2", plusFour.Id, CardColor.Blue, true, game.TurnStartsUtc).Success);
    Equal(6, game.PendingDrawCount);
    Equal(CardColor.Blue, game.ActiveColor);
}

static void WildDrawFourStackRules()
{
    var game = ControlledGame();
    var firstFour = new UnoCard("first-four", CardKind.WildDrawFour);
    var plusTwo = new UnoCard("blue-plus-two", CardKind.DrawTwo, CardColor.Blue);
    var secondFour = new UnoCard("second-four", CardKind.WildDrawFour);
    game.Players[0].Hand = [firstFour, new UnoCard("first-filler", CardKind.Number, CardColor.Green, 1)];
    game.Players[1].Hand = [plusTwo, secondFour, new UnoCard("second-filler", CardKind.Number, CardColor.Blue, 3)];

    True(game.PlayCard("player-1", firstFour.Id, CardColor.Blue, true).Success);
    Equal(4, game.PendingDrawCount);
    False(game.CanPlay(plusTwo, game.Players[1]));
    True(game.CanPlay(secondFour, game.Players[1]));
    True(game.PlayCard("player-2", secondFour.Id, CardColor.Yellow, true, game.TurnStartsUtc).Success);
    Equal(8, game.PendingDrawCount);
}

static void PenaltyDrawKeepsTurn()
{
    var game = ControlledGame();
    var plusTwo = new UnoCard("plus-two", CardKind.DrawTwo, CardColor.Red);
    var plusFour = new UnoCard("post-draw-four", CardKind.WildDrawFour);
    game.Players[0].Hand = [plusTwo, new UnoCard("first-filler", CardKind.Number, CardColor.Green, 1)];
    game.Players[1].Hand =
    [
        plusFour,
        new UnoCard("matching-color", CardKind.Number, CardColor.Red, 7)
    ];

    True(game.PlayCard("player-1", plusTwo.Id, null, true).Success);
    var before = game.Players[1].Hand.Count;
    var turnStarted = game.TurnStartsUtc;
    True(game.DrawCard("player-2", turnStarted, new Random(4)).Success);
    Equal(before + 2, game.Players[1].Hand.Count);
    Equal(0, game.PendingDrawCount);
    True(game.MustPlayAfterPenalty);
    Equal("player-2", game.CurrentPlayerId);
    True(game.CanPlay(plusFour, game.Players[1]));

    True(game.PlayCard("player-2", plusFour.Id, CardColor.Green, true, turnStarted).Success);
    False(game.MustPlayAfterPenalty);
    Equal(4, game.PendingDrawCount);
    Equal("player-3", game.CurrentPlayerId);
}

static void PostPenaltyDrawWaitsForChoice()
{
    var game = ControlledGame();
    var plusTwo = new UnoCard("plus-two", CardKind.DrawTwo, CardColor.Red);
    game.Players[0].Hand = [plusTwo, new UnoCard("first-filler", CardKind.Number, CardColor.Green, 1)];
    var existingPlayable = new UnoCard("existing-red", CardKind.Number, CardColor.Red, 7);
    game.Players[1].Hand = [existingPlayable];

    True(game.PlayCard("player-1", plusTwo.Id, null, true).Success);
    var before = game.Players[1].Hand.Count;
    var turnStarted = game.TurnStartsUtc;
    True(game.DrawCard("player-2", turnStarted, new Random(5)).Success);
    Equal(before + 2, game.Players[1].Hand.Count);
    True(game.MustPlayAfterPenalty);

    var ordinaryDraw = new UnoCard("ordinary-draw", CardKind.Number, CardColor.Blue, 4);
    game.DrawPile.Add(ordinaryDraw);
    True(game.DrawCard("player-2", turnStarted, new Random(6)).Success);
    Equal(before + 3, game.Players[1].Hand.Count);
    False(game.MustPlayAfterPenalty);
    True(game.HasDrawnThisTurn);
    Equal("player-2", game.CurrentPlayerId);
    True(game.CanPlay(existingPlayable, game.Players[1]));
    False(game.CanPlay(ordinaryDraw, game.Players[1]));

    True(game.PassAfterDraw("player-2", turnStarted).Success);
    Equal("player-3", game.CurrentPlayerId);
}

static void PenaltyTimeoutEndsTurn()
{
    var game = ControlledGame();
    var plusTwo = new UnoCard("plus-two", CardKind.DrawTwo, CardColor.Red);
    game.Players[0].Hand = [plusTwo, new UnoCard("first-filler", CardKind.Number, CardColor.Green, 1)];
    game.Players[1].Hand = [new UnoCard("second-filler", CardKind.Number, CardColor.Blue, 7)];

    var now = DateTimeOffset.Parse("2026-01-01T00:01:00Z");
    True(game.PlayCard("player-1", plusTwo.Id, null, true, now.AddSeconds(-60)).Success);
    var before = game.Players[1].Hand.Count;
    True(game.HandleTimeout(now, new Random(7)).Success);
    Equal(before + 2, game.Players[1].Hand.Count);
    Equal(0, game.PendingDrawCount);
    False(game.MustPlayAfterPenalty);
    Equal("player-3", game.CurrentPlayerId);
}

static void NormalDrawTimeoutEndsTurn()
{
    var game = ControlledGame();
    var now = DateTimeOffset.Parse("2026-01-01T00:01:00Z");
    var drawn = new UnoCard("drawn-for-timeout", CardKind.Number, CardColor.Blue, 4);
    game.DrawPile.Add(drawn);

    True(game.DrawCard("player-1", now.AddSeconds(-60), new Random(8)).Success);
    var afterDraw = game.Players[0].Hand.Count;
    True(game.HandleTimeout(now, new Random(9)).Success);
    Equal(afterDraw, game.Players[0].Hand.Count);
    False(game.HasDrawnThisTurn);
    Equal("player-2", game.CurrentPlayerId);
}

static UnoGame ControlledGame()
{
    var game = NewGame(3);
    game.DiscardPile = [new UnoCard("top", CardKind.Number, CardColor.Red, 5)];
    game.ActiveColor = CardColor.Red;
    game.CurrentPlayerIndex = 0;
    game.PendingDrawCount = 0;
    game.MustPlayAfterPenalty = false;
    game.HasDrawnThisTurn = false;
    foreach (var player in game.Players)
    {
        player.Hand.Clear();
        player.Hand.Add(new UnoCard($"{player.PlayerId}-fallback", CardKind.Number, CardColor.Green, 9));
    }

    return game;
}

static void ActionCardCannotFinish()
{
    var cards = new[]
    {
        new UnoCard("skip", CardKind.Skip, CardColor.Red),
        new UnoCard("reverse", CardKind.Reverse, CardColor.Red),
        new UnoCard("draw-two", CardKind.DrawTwo, CardColor.Red),
        new UnoCard("wild", CardKind.Wild),
        new UnoCard("wild-four", CardKind.WildDrawFour)
    };

    foreach (var card in cards)
    {
        var game = ControlledGame();
        var player = game.Players[0];
        player.Hand = [card];
        False(game.CanPlay(card, player));
        var chosenColor = card.Kind is CardKind.Wild or CardKind.WildDrawFour
            ? CardColor.Blue
            : (CardColor?)null;
        var result = game.PlayCard(player.PlayerId, card.Id, chosenColor, true);
        False(result.Success);
        Equal("last_card_must_be_number", result.ErrorCode);
        Equal(MatchStatus.Playing, game.Status);
    }
}

static void NumberCardCanFinish()
{
    var game = ControlledGame();
    var player = game.Players[0];
    var number = new UnoCard("last-number", CardKind.Number, CardColor.Red, 6);
    player.Hand = [number];

    True(game.PlayCard(player.PlayerId, number.Id, null, false).Success);
    Equal(MatchStatus.Finished, game.Status);
    Equal(player.PlayerId, game.WinnerId);
}

static void MissingUnoOpensChallenge()
{
    var game = ControlledGame();
    var player = game.Players[0];
    var playable = new UnoCard("playable", CardKind.Number, CardColor.Red, 6);
    player.Hand = [playable, new UnoCard("remaining", CardKind.Number, CardColor.Green, 3)];

    var result = game.PlayCard(player.PlayerId, playable.Id, null, false);

    True(result.Success);
    Equal(1, player.Hand.Count);
    True(result.Events!.Contains("uno_challenge_opened"));
    True(game.UnoChallengeTargetPlayerIds.Contains(player.PlayerId));
}

static void DeclaredUnoPreventsChallenge()
{
    var game = ControlledGame();
    var player = game.Players[0];
    var playable = new UnoCard("playable", CardKind.Number, CardColor.Red, 6);
    player.Hand = [playable, new UnoCard("remaining", CardKind.Number, CardColor.Green, 3)];

    var result = game.PlayCard(player.PlayerId, playable.Id, null, true);

    True(result.Success);
    True(result.Events!.Contains("uno_declared"));
    False(game.UnoChallengeTargetPlayerIds.Contains(player.PlayerId));
    Equal(1, player.Hand.Count);
}

static void UnoAnnouncementDelaysNextTurn()
{
    var game = ControlledGame();
    var player = game.Players[0];
    var nextPlayer = game.Players[1];
    var playable = new UnoCard("uno-delay-playable", CardKind.Number, CardColor.Red, 6);
    player.Hand = [playable, new UnoCard("uno-delay-remaining", CardKind.Number, CardColor.Green, 3)];
    var playedAt = DateTimeOffset.Parse("2026-08-06T12:00:00Z");

    var result = game.PlayCard(player.PlayerId, playable.Id, null, true, playedAt);

    True(result.Success);
    Equal(nextPlayer.PlayerId, game.CurrentPlayerId);
    Equal(playedAt.AddMilliseconds(UnoGame.UnoAnnouncementMilliseconds), game.TurnStartsUtc);
    Equal(game.TurnStartsUtc.AddSeconds(game.TurnSeconds), game.TurnDeadlineUtc);

    var early = game.DrawCard(
        nextPlayer.PlayerId,
        game.TurnStartsUtc.AddMilliseconds(-1),
        new Random(15));
    False(early.Success);
    Equal("turn_not_started", early.ErrorCode);

    var started = game.DrawCard(nextPlayer.PlayerId, game.TurnStartsUtc, new Random(16));
    True(started.Success);
}

static void NumberCardChallengeSucceeds()
{
    var game = ControlledGame();
    var target = game.Players[0];
    var currentPlayer = game.Players[1];
    var challenger = game.Players[2];
    var playable = new UnoCard("playable", CardKind.Number, CardColor.Red, 6);
    target.Hand = [playable, new UnoCard("remaining-number", CardKind.Number, CardColor.Green, 3)];
    True(game.PlayCard(target.PlayerId, playable.Id, null, false).Success);
    Equal(currentPlayer.PlayerId, game.CurrentPlayerId);
    var challengerCount = challenger.Hand.Count;

    var result = game.ChallengeUno(challenger.PlayerId, target.PlayerId, new Random(11));

    True(result.Success);
    True(result.Events!.Contains("uno_challenge_succeeded"));
    Equal(currentPlayer.PlayerId, game.CurrentPlayerId);
    Equal(2, target.Hand.Count);
    Equal(challengerCount, challenger.Hand.Count);
    False(game.UnoChallengeTargetPlayerIds.Contains(target.PlayerId));
}

static void ActionCardChallengeFails()
{
    var game = ControlledGame();
    var target = game.Players[0];
    var challenger = game.Players[1];
    var playable = new UnoCard("playable", CardKind.Number, CardColor.Red, 6);
    target.Hand = [playable, new UnoCard("remaining-skip", CardKind.Skip, CardColor.Green)];
    True(game.PlayCard(target.PlayerId, playable.Id, null, false).Success);
    var challengerCount = challenger.Hand.Count;

    var result = game.ChallengeUno(challenger.PlayerId, target.PlayerId, new Random(12));

    True(result.Success);
    True(result.Events!.Contains("uno_challenge_failed"));
    Equal(1, target.Hand.Count);
    Equal(challengerCount + 1, challenger.Hand.Count);
    False(game.UnoChallengeTargetPlayerIds.Contains(target.PlayerId));
}

static void ChallengeClosesOnlyTargetWindow()
{
    var game = ControlledGame();
    var first = game.Players[0];
    var second = game.Players[1];
    var challenger = game.Players[2];
    first.Hand =
    [
        new UnoCard("first-play", CardKind.Number, CardColor.Red, 6),
        new UnoCard("first-remain", CardKind.Number, CardColor.Green, 2)
    ];
    second.Hand =
    [
        new UnoCard("second-play", CardKind.Number, CardColor.Red, 7),
        new UnoCard("second-remain", CardKind.Number, CardColor.Blue, 5)
    ];

    True(game.PlayCard(first.PlayerId, "first-play", null, false).Success);
    True(game.PlayCard(second.PlayerId, "second-play", null, false).Success);
    True(game.UnoChallengeTargetPlayerIds.Contains(first.PlayerId));
    True(game.UnoChallengeTargetPlayerIds.Contains(second.PlayerId));

    // Player i challenges player j. Only j's window closes; i remains
    // challengeable because i also has one card.
    True(game.ChallengeUno(first.PlayerId, second.PlayerId, new Random(13)).Success);
    True(game.UnoChallengeTargetPlayerIds.Contains(first.PlayerId));
    False(game.UnoChallengeTargetPlayerIds.Contains(second.PlayerId));

    // j cannot be challenged again after its window has been resolved.
    var repeatedTargetChallenge = game.ChallengeUno(challenger.PlayerId, second.PlayerId, new Random(14));
    False(repeatedTargetChallenge.Success);
    Equal("uno_challenge_unavailable", repeatedTargetChallenge.ErrorCode);

    // Another player can still challenge i's independent window.
    var firstCount = first.Hand.Count;
    var remainingTargetChallenge = game.ChallengeUno(challenger.PlayerId, first.PlayerId, new Random(15));
    True(remainingTargetChallenge.Success);
    True(remainingTargetChallenge.Events!.Contains("uno_challenge_succeeded"));
    Equal(firstCount + 1, first.Hand.Count);
    False(game.UnoChallengeTargetPlayerIds.Contains(first.PlayerId));
}

static void FailedChallengeClosesOnlyTargetWindow()
{
    var game = ControlledGame();
    var numberTarget = game.Players[0];
    var actionTarget = game.Players[1];
    var challenger = game.Players[2];
    numberTarget.Hand =
    [
        new UnoCard("number-play", CardKind.Number, CardColor.Red, 6),
        new UnoCard("number-remain", CardKind.Number, CardColor.Green, 2)
    ];
    actionTarget.Hand =
    [
        new UnoCard("action-play", CardKind.Number, CardColor.Red, 7),
        new UnoCard("action-remain", CardKind.Skip, CardColor.Blue)
    ];

    True(game.PlayCard(numberTarget.PlayerId, "number-play", null, false).Success);
    True(game.PlayCard(actionTarget.PlayerId, "action-play", null, false).Success);
    True(game.UnoChallengeTargetPlayerIds.Contains(numberTarget.PlayerId));
    True(game.UnoChallengeTargetPlayerIds.Contains(actionTarget.PlayerId));

    var result = game.ChallengeUno(challenger.PlayerId, actionTarget.PlayerId, new Random(16));

    True(result.Success);
    True(result.Events!.Contains("uno_challenge_failed"));
    False(game.UnoChallengeTargetPlayerIds.Contains(actionTarget.PlayerId));
    True(game.UnoChallengeTargetPlayerIds.Contains(numberTarget.PlayerId));
}

static void ChallengeExpiresOnTargetTurn()
{
    var game = ControlledGame();
    var first = game.Players[0];
    var second = game.Players[1];
    var third = game.Players[2];
    first.Hand =
    [
        new UnoCard("first-play", CardKind.Number, CardColor.Red, 6),
        new UnoCard("first-remain", CardKind.Number, CardColor.Green, 2)
    ];
    second.Hand =
    [
        new UnoCard("second-play", CardKind.Number, CardColor.Red, 7),
        new UnoCard("second-remain", CardKind.Number, CardColor.Green, 3)
    ];
    third.Hand =
    [
        new UnoCard("third-play", CardKind.Number, CardColor.Red, 8),
        new UnoCard("third-remain", CardKind.Number, CardColor.Green, 4)
    ];

    True(game.PlayCard(first.PlayerId, "first-play", null, false).Success);
    True(game.UnoChallengeTargetPlayerIds.Contains(first.PlayerId));
    True(game.PlayCard(second.PlayerId, "second-play", null, true).Success);
    True(game.PlayCard(third.PlayerId, "third-play", null, true, game.TurnStartsUtc).Success);

    Equal(first.PlayerId, game.CurrentPlayerId);
    False(game.UnoChallengeTargetPlayerIds.Contains(first.PlayerId));
    var result = game.ChallengeUno(second.PlayerId, first.PlayerId, new Random(14));
    False(result.Success);
    Equal("uno_challenge_unavailable", result.ErrorCode);
}

static void ReverseInTwoPlayerGame()
{
    var game = NewGame();
    var player = game.Players[0];
    var reverse = new UnoCard("reverse", CardKind.Reverse, game.ActiveColor);
    player.Hand.Add(reverse);
    var result = game.PlayCard(player.PlayerId, reverse.Id, null, true);
    True(result.Success);
    Equal(player.PlayerId, game.CurrentPlayerId);
}

static void EndRequestCooldownIsPerPlayer()
{
    var game = ControlledGame();
    var now = DateTimeOffset.Parse("2026-01-01T00:02:00Z");

    True(game.RequestEndMatch("player-1", now).Success);
    Equal("player-1", game.EndVote?.InitiatorPlayerId);
    True(game.EndVote!.ApprovedPlayerIds.Contains("player-1"));
    var active = game.RequestEndMatch("player-2", now.AddSeconds(1));
    False(active.Success);
    Equal("end_vote_active", active.ErrorCode);

    True(game.VoteToEndMatch("player-2", false, now.AddSeconds(2)).Success);
    var coolingDown = game.RequestEndMatch("player-1", now.AddSeconds(10));
    False(coolingDown.Success);
    Equal("end_request_cooldown", coolingDown.ErrorCode);
    True(game.RequestEndMatch("player-2", now.AddSeconds(10)).Success);
}

static void UnanimousEndVoteFinishesWithoutWinner()
{
    var game = ControlledGame();
    var now = DateTimeOffset.Parse("2026-01-01T00:02:00Z");
    var currentPlayerId = game.CurrentPlayerId;

    True(game.RequestEndMatch("player-1", now).Success);
    True(game.VoteToEndMatch("player-2", true, now.AddSeconds(1)).Success);
    Equal(MatchStatus.Playing, game.Status);
    var result = game.VoteToEndMatch("player-3", true, now.AddSeconds(2));

    True(result.Success);
    True(result.Events!.Contains("match_ended_by_vote"));
    Equal(MatchStatus.Finished, game.Status);
    True(game.WinnerId is null);
    Equal("vote", game.EndReason);
    True(game.EndVote is null);
    Equal(currentPlayerId, game.CurrentPlayerId);
}

static void RejectingEndVoteKeepsMatchRunning()
{
    var game = ControlledGame();
    var now = DateTimeOffset.Parse("2026-01-01T00:02:00Z");
    True(game.RequestEndMatch("player-1", now).Success);

    var result = game.VoteToEndMatch("player-3", false, now.AddSeconds(1));

    True(result.Success);
    True(result.Events!.Contains("end_vote_rejected"));
    Equal(MatchStatus.Playing, game.Status);
    True(game.EndVote is null);
}

static void EndVoteExpiresAfterThirtySeconds()
{
    var game = ControlledGame();
    var now = DateTimeOffset.Parse("2026-01-01T00:02:00Z");
    True(game.RequestEndMatch("player-1", now).Success);

    False(game.ExpireEndVote(now.AddSeconds(29)).Success);
    var result = game.ExpireEndVote(now.AddSeconds(30));

    True(result.Success);
    True(result.Events!.Contains("end_vote_expired"));
    Equal(MatchStatus.Playing, game.Status);
    True(game.EndVote is null);
}

static void SharedRealtimePolicyRequiresApproval()
{
    False(RealtimePolicy.HasUnanimousApproval([], Array.Empty<string>()));
    False(RealtimePolicy.HasUnanimousApproval(["a", "b"], ["a"]));
    True(RealtimePolicy.HasUnanimousApproval(["a", "b", "a"], ["a", "b"]));
}

static void AutomatedMatchFinishes()
{
    var game = NewGame(4, 21);
    var random = new Random(99);
    var actions = 0;
    var now = game.TurnStartsUtc;
    var expectedCardIds = UnoDeck.Create().Select(card => card.Id).Order().ToList();

    while (game.Status == MatchStatus.Playing && actions++ < 20_000)
    {
        EqualCardCollections(expectedCardIds, AllCardIds(game));
        if (now < game.TurnStartsUtc) now = game.TurnStartsUtc;
        var player = game.Players[game.CurrentPlayerIndex];
        if (game.HasDrawnThisTurn)
        {
            var playableAfterDraw = player.Hand.FirstOrDefault(card => game.CanPlay(card, player));
            if (playableAfterDraw is null)
            {
                True(game.PassAfterDraw(player.PlayerId, now).Success);
                continue;
            }

            var drawnColor = playableAfterDraw.Kind is CardKind.Wild or CardKind.WildDrawFour
                ? CardColor.Blue
                : (CardColor?)null;
            True(game.PlayCard(player.PlayerId, playableAfterDraw.Id, drawnColor, true, now, random).Success);
            continue;
        }

        var playable = player.Hand.FirstOrDefault(card => game.CanPlay(card, player));
        if (playable is null)
        {
            True(game.DrawCard(player.PlayerId, now, random).Success);
        }
        else
        {
            var chosen = playable.Kind is CardKind.Wild or CardKind.WildDrawFour
                ? CardColor.Blue
                : (CardColor?)null;
            True(game.PlayCard(player.PlayerId, playable.Id, chosen, true, now, random).Success);
        }
    }

    Equal(MatchStatus.Finished, game.Status);
    True(game.WinnerId is not null);
    EqualCardCollections(expectedCardIds, AllCardIds(game));
}

static List<string> AllCardIds(UnoGame game) =>
    game.DrawPile.Select(card => card.Id)
        .Concat(game.DiscardPile.Select(card => card.Id))
        .Concat(game.Players.SelectMany(player => player.Hand).Select(card => card.Id))
        .ToList();

static void EqualCardCollections(IEnumerable<string> expected, IEnumerable<string> actual)
{
    var expectedIds = expected.Order().ToList();
    var actualIds = actual.Order().ToList();
    Equal(expectedIds.Count, actualIds.Count);
    Equal(actualIds.Count, actualIds.Distinct().Count());
    True(expectedIds.SequenceEqual(actualIds));
}

static void True(bool value)
{
    if (!value) throw new InvalidOperationException("Expected true.");
}

static void False(bool value) => True(!value);

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
    }
}
