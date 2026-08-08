namespace BoardGame.Common;

public static class RealtimePolicy
{
    public const int EndVoteSeconds = 30;
    public const int ReconnectGraceSeconds = 30;
    public const int HeartbeatSeconds = 15;
    public const int ConnectionTimeoutSeconds = 8;
    public const int MaximumReconnectDelaySeconds = 10;

    public static bool HasUnanimousApproval(
        IEnumerable<string> requiredPlayerIds,
        IReadOnlyCollection<string> approvedPlayerIds)
    {
        var required = requiredPlayerIds.Distinct(StringComparer.Ordinal).ToArray();
        return required.Length > 0 && required.All(approvedPlayerIds.Contains);
    }
}
