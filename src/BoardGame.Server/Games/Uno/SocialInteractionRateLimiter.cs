namespace BoardGame.Server;

public static class SocialInteractionRules
{
    public const int MaxInteractionsPerWindow = 10;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(3);
    private static readonly HashSet<string> SupportedKinds =
        new(StringComparer.Ordinal) { "egg", "tomato", "rose" };

    public static bool IsSupportedKind(string? kind) =>
        kind is not null && SupportedKinds.Contains(kind);
}

public sealed class SocialInteractionRateLimiter
{
    private sealed class Bucket
    {
        public Queue<DateTimeOffset> SuccessfulAttempts { get; } = new();
        public DateTimeOffset? BlockedUntil { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<(string SenderPlayerId, string TargetPlayerId), Bucket> _buckets = [];

    public bool TryAcquire(string senderPlayerId, string targetPlayerId, DateTimeOffset now)
    {
        lock (_gate)
        {
            var key = (senderPlayerId, targetPlayerId);
            if (!_buckets.TryGetValue(key, out var bucket))
            {
                bucket = new Bucket();
                _buckets[key] = bucket;
            }

            if (bucket.BlockedUntil is { } blockedUntil)
            {
                if (now < blockedUntil)
                {
                    return false;
                }

                bucket.BlockedUntil = null;
                bucket.SuccessfulAttempts.Clear();
            }

            while (bucket.SuccessfulAttempts.TryPeek(out var attempt) &&
                   now - attempt >= SocialInteractionRules.Window)
            {
                bucket.SuccessfulAttempts.Dequeue();
            }

            if (bucket.SuccessfulAttempts.Count >= SocialInteractionRules.MaxInteractionsPerWindow)
            {
                bucket.SuccessfulAttempts.Clear();
                bucket.BlockedUntil = now.Add(SocialInteractionRules.Window);
                return false;
            }

            bucket.SuccessfulAttempts.Enqueue(now);
            return true;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _buckets.Clear();
        }
    }
}
