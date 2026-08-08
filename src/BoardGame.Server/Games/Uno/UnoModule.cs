using System.Net.WebSockets;

namespace BoardGame.Server.Games.Uno;

public static class UnoModule
{
    public static IServiceCollection AddUnoGame(this IServiceCollection services)
    {
        services.AddSingleton<RoomService>();
        services.AddSingleton<SocketHub>();
        services.AddSingleton<TestRoomService>();
        services.AddHostedService<GameTimerService>();
        return services;
    }

    public static WebApplication MapUnoGame(this WebApplication app)
    {
        app.MapGet("/uno", (IWebHostEnvironment environment) => Results.File(
            Path.Combine(environment.WebRootPath, "games", "uno", "index.html"),
            "text/html; charset=utf-8"));

        app.Map("/games/uno/ws", HandleWebSocketAsync);
        app.Map("/ws", HandleWebSocketAsync);
        app.MapTestRoomEndpoints();
        return app;
    }

    private static async Task HandleWebSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var token = context.Request.Query["token"].ToString();
        var identity = context.RequestServices.GetRequiredService<IdentityService>().FindByToken(token);
        if (identity is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
        await SocketProtocol.RunAsync(
            socket,
            identity,
            context.RequestServices.GetRequiredService<SocketHub>(),
            context.RequestServices.GetRequiredService<RoomService>(),
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("UnoWebSocket"),
            context.RequestAborted);
    }
}
