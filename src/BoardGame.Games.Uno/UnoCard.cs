namespace BoardGame.Games.Uno;

public enum CardColor
{
    Red,
    Yellow,
    Green,
    Blue
}

public enum CardKind
{
    Number,
    Skip,
    Reverse,
    DrawTwo,
    Wild,
    WildDrawFour
}

public sealed record UnoCard(
    string Id,
    CardKind Kind,
    CardColor? Color = null,
    int? Number = null);

public static class UnoDeck
{
    public static List<UnoCard> Create()
    {
        var cards = new List<UnoCard>(108);
        var sequence = 0;

        foreach (var color in Enum.GetValues<CardColor>())
        {
            Add(cards, ref sequence, CardKind.Number, color, 0);

            for (var number = 1; number <= 9; number++)
            {
                Add(cards, ref sequence, CardKind.Number, color, number);
                Add(cards, ref sequence, CardKind.Number, color, number);
            }

            for (var copy = 0; copy < 2; copy++)
            {
                Add(cards, ref sequence, CardKind.Skip, color);
                Add(cards, ref sequence, CardKind.Reverse, color);
                Add(cards, ref sequence, CardKind.DrawTwo, color);
            }
        }

        for (var copy = 0; copy < 4; copy++)
        {
            Add(cards, ref sequence, CardKind.Wild);
            Add(cards, ref sequence, CardKind.WildDrawFour);
        }

        return cards;
    }

    private static void Add(
        ICollection<UnoCard> cards,
        ref int sequence,
        CardKind kind,
        CardColor? color = null,
        int? number = null)
    {
        cards.Add(new UnoCard($"card-{sequence++:000}", kind, color, number));
    }
}
