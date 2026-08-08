using BoardGame.Games.Uno;

namespace BoardGame.Server;

public enum RoomStatus
{
    Waiting,
    Playing,
    Finished
}

public sealed class GuestIdentity
{
    public required string PlayerId { get; set; }
    public required string Token { get; set; }
    public required string Name { get; set; }
    public string AvatarId { get; set; } = AvatarCatalog.Default;
    public DateTimeOffset LastSeenUtc { get; set; }
}

public sealed class RoomPlayer
{
    public required string PlayerId { get; set; }
    public required string Name { get; set; }
    public string AvatarId { get; set; } = AvatarCatalog.Default;
    public bool Ready { get; set; }
    public bool Connected { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public int SeatIndex { get; set; }
}

public sealed class RoomState
{
    public required string Code { get; set; }
    public required string HostPlayerId { get; set; }
    public int MaxPlayers { get; set; } = 4;
    public RoomStatus Status { get; set; } = RoomStatus.Waiting;
    public List<RoomPlayer> Players { get; set; } = [];
    public UnoGame? Game { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public DateTimeOffset LastPlayerActivityUtc { get; set; }
}

public sealed record ClosedRoom(string RoomCode, IReadOnlyList<string> PlayerIds);

public sealed record MonitorGuestView(
    string PlayerId,
    string Name,
    string AvatarId,
    DateTimeOffset LastSeenUtc);

public sealed record MonitorRoomPlayerView(
    string PlayerId,
    string Name,
    string AvatarId,
    bool Connected,
    bool Ready,
    int SeatIndex);

public sealed record MonitorRoomView(
    string Code,
    string Status,
    int MaxPlayers,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset LastPlayerActivityUtc,
    IReadOnlyList<MonitorRoomPlayerView> Players);

public sealed record TestConsoleCardView(
    string Id,
    string Kind,
    string? Color,
    int? Number);

public sealed record TestConsoleRoomView(
    string Code,
    string Status,
    long Version,
    string CurrentPlayerId,
    string CurrentPlayerName,
    int PendingDrawCount,
    TestConsoleCardView TopCard,
    TestConsoleCardView? NextDrawCard,
    IReadOnlyList<TestConsoleCardView> AvailableDrawCards);

public sealed record RoomMaintenanceResult(
    IReadOnlyList<string> TimedOutRoomCodes,
    IReadOnlyList<string> ExpiredEndVoteRoomCodes,
    IReadOnlyList<ClosedRoom> ClosedRooms);

public sealed record ServiceResult(
    bool Success,
    string? RoomCode = null,
    string? ErrorCode = null,
    string? Message = null,
    IReadOnlyList<string>? Events = null)
{
    public static ServiceResult Fail(string code, string message) =>
        new(false, ErrorCode: code, Message: message);

    public static ServiceResult Ok(string roomCode, IReadOnlyList<string>? events = null) =>
        new(true, roomCode, Events: events);
}

public sealed record SocialInteractionView(
    string InteractionId,
    string Kind,
    string SenderPlayerId,
    string SenderName,
    string TargetPlayerId,
    string TargetName,
    DateTimeOffset SentAtUtc);

public sealed record SocialInteractionResult(
    bool Success,
    string? RoomCode = null,
    SocialInteractionView? Interaction = null,
    string? ErrorCode = null,
    string? Message = null)
{
    public static SocialInteractionResult Fail(string code, string message) =>
        new(false, ErrorCode: code, Message: message);

    public static SocialInteractionResult Ok(string roomCode, SocialInteractionView interaction) =>
        new(true, roomCode, interaction);
}

public sealed record CardView(string Id, string Kind, string? Color, int? Number);

public sealed record RoomPlayerView(
    string PlayerId,
    string Name,
    string AvatarId,
    bool Ready,
    bool Connected,
    bool IsHost,
    int SeatIndex);

public sealed record GamePlayerView(
    string PlayerId,
    string Name,
    string AvatarId,
    int HandCount,
    bool Connected,
    bool IsCurrent,
    int SeatIndex);

public sealed record EndVoteView(
    string InitiatorPlayerId,
    string InitiatorName,
    DateTimeOffset DeadlineUtc,
    IReadOnlyList<string> ApprovedPlayerIds);

public sealed record GameView(
    string MatchId,
    long Version,
    long TurnSequence,
    long ShuffleCount,
    string? LastPlayedByPlayerId,
    string Status,
    string CurrentPlayerId,
    string CurrentPlayerName,
    string Direction,
    string ActiveColor,
    CardView TopCard,
    int DrawPileCount,
    int PendingDrawCount,
    bool MustPlayAfterPenalty,
    bool HasDrawnThisTurn,
    IReadOnlyList<string> PlayableCardIds,
    IReadOnlyList<string> UnoChallengeTargetPlayerIds,
    int UnoAnnouncementMilliseconds,
    int TurnSeconds,
    DateTimeOffset TurnStartsUtc,
    DateTimeOffset TurnDeadlineUtc,
    string? WinnerId,
    string? EndReason,
    EndVoteView? EndVote,
    DateTimeOffset? EndRequestCooldownUntilUtc,
    IReadOnlyList<GamePlayerView> Players,
    IReadOnlyList<CardView> MyHand);

public sealed record RoomView(
    string Code,
    string Status,
    int MaxPlayers,
    string HostPlayerId,
    string MyPlayerId,
    IReadOnlyList<RoomPlayerView> Players,
    GameView? Game);
