namespace BoardGame.Games.WhoIsBullKing;

public sealed record BullCard(int Number, int Bulls);

public static class WhoIsBullKingGame
{
    public const string GameTypeId = "who-is-bull-king";
    public const int TotalCards = 104;

    public static IReadOnlyList<BullCard> CardCatalog { get; } = Enumerable.Range(1, TotalCards)
        .Select(number => new BullCard(number, BullsFor(number)))
        .ToArray();

    public static int BullsFor(int number) => number == 55
        ? 7
        : number % 11 == 0
            ? 5
            : number % 10 == 0
                ? 3
                : number % 5 == 0
                    ? 2
                    : 1;

    public static int Score(IEnumerable<BullCard> cards) => cards.Sum(card => card.Bulls);

    public static int? FindPlacementRow(IReadOnlyList<List<BullCard>> rows, BullCard card) => rows
        .Select((row, index) => new { Index = index, Tail = row[^1].Number })
        .Where(candidate => candidate.Tail < card.Number)
        .OrderByDescending(candidate => candidate.Tail)
        .Select(candidate => (int?)candidate.Index)
        .FirstOrDefault();
}
