using BoardGame.Games.JiJiKill;

namespace BoardGame.Server.Games.JiJiKill;

public sealed class JiJiKillRoomPlayer
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string AvatarId { get; set; }
    public bool Ready { get; set; }
    public bool Connected { get; set; }
    public int SeatIndex { get; set; }
}

public sealed class JiJiKillRoom
{
    public required string Code { get; init; }
    public required string HostPlayerId { get; set; }
    public Dictionary<string, JiJiKillRoomPlayer> Players { get; } = new(StringComparer.Ordinal);
    public int MaxPlayers { get; set; } = 8;
    public string Status { get; set; } = "lobby";
    public JiJiKillGame? Game { get; set; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ActionDeadlineUtc { get; set; }
    public long DeadlineVersion { get; set; }
    public CancellationTokenSource? DeadlineCancellation { get; set; }
    public JiJiKillEndVote? EndVote { get; set; }
    public bool EndedByVote { get; set; }
}

public sealed class JiJiKillEndVote
{
    public required string InitiatorPlayerId { get; init; }
    public required DateTimeOffset DeadlineUtc { get; init; }
    public HashSet<string> ApprovedPlayerIds { get; } = new(StringComparer.Ordinal);
}
