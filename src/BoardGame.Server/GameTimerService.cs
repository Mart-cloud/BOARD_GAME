namespace BoardGame.Server;

public sealed class GameTimerService : BackgroundService
{
    private readonly RoomService _rooms;
    private readonly SocketHub _hub;
    private readonly ILogger<GameTimerService> _logger;

    public GameTimerService(RoomService rooms, SocketHub hub, ILogger<GameTimerService> logger)
    {
        _rooms = rooms;
        _hub = hub;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var maintenance = _rooms.ProcessMaintenance(DateTimeOffset.UtcNow);
                foreach (var roomCode in maintenance.TimedOutRoomCodes)
                {
                    await _hub.BroadcastRoomAsync(roomCode, ["turn_timed_out"], stoppingToken);
                }

                foreach (var roomCode in maintenance.ExpiredEndVoteRoomCodes)
                {
                    await _hub.BroadcastRoomAsync(roomCode, ["end_vote_expired"], stoppingToken);
                }

                foreach (var closedRoom in maintenance.ClosedRooms)
                {
                    foreach (var playerId in closedRoom.PlayerIds)
                    {
                        await _hub.SendAsync(playerId, new
                        {
                            type = "room.closed",
                            payload = new
                            {
                                code = closedRoom.RoomCode,
                                reason = "idle_timeout",
                                message = "房间内所有玩家已连续 10 分钟未操作，房间已自动关闭。"
                            }
                        }, stoppingToken);
                    }
                }
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Failed to process game timers");
            }
        }
    }
}
