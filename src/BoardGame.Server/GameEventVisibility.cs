namespace BoardGame.Server;

public sealed record GameEventDistribution(
    IReadOnlyList<string> PublicEvents,
    IReadOnlyDictionary<string, IReadOnlyList<string>> PrivateEvents);

public static class GameEventVisibility
{
    private static readonly HashSet<string> ActingPlayerOnlyEvents = new(StringComparer.Ordinal)
    {
        "drawn_card_playable",
        "drawn_card_unplayable"
    };

    public static GameEventDistribution Split(
        IReadOnlyList<string>? events,
        string actingPlayerId)
    {
        var allEvents = events ?? [];
        var privateEvents = allEvents
            .Where(ActingPlayerOnlyEvents.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var publicEvents = allEvents
            .Where(eventName => !ActingPlayerOnlyEvents.Contains(eventName))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        IReadOnlyDictionary<string, IReadOnlyList<string>> privateByPlayer =
            privateEvents.Count == 0
                ? new Dictionary<string, IReadOnlyList<string>>()
                : new Dictionary<string, IReadOnlyList<string>>
                {
                    [actingPlayerId] = privateEvents
                };
        return new GameEventDistribution(publicEvents, privateByPlayer);
    }
}
