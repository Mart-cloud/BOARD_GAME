namespace BoardGame.Server;

public static class AvatarCatalog
{
    public const string Default = "cat";

    public static readonly IReadOnlyList<string> All =
    [
        "snake", "crab", "horse", "donkey", "camel", "crocodile", "shark",
        "cat", "dog", "butterfly", "sheep", "cow", "elephant", "tiger",
        "zebra", "gorilla", "capybara", "penguin", "rabbit", "cockroach"
    ];

    private static readonly HashSet<string> ValidIds = new(All, StringComparer.Ordinal);

    public static string Normalize(string? requested, string? fallback = null)
    {
        if (!string.IsNullOrWhiteSpace(requested) && ValidIds.Contains(requested))
        {
            return requested;
        }

        return !string.IsNullOrWhiteSpace(fallback) && ValidIds.Contains(fallback)
            ? fallback
            : Default;
    }
}
