namespace BoardGame.Server;

public sealed record GameEventDistribution(
    IReadOnlyList<string> PublicEvents,
    IReadOnlyDictionary<string, IReadOnlyList<string>> PrivateEvents);

public static class GameEventVisibility
{
    public static GameEventDistribution Split(IReadOnlyList<string>? events)
    {
        var publicEvents = (events ?? [])
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return new GameEventDistribution(
            publicEvents,
            new Dictionary<string, IReadOnlyList<string>>());
    }
}
