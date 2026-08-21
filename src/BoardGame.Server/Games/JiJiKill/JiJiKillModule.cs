using System.Net.WebSockets;

namespace BoardGame.Server.Games.JiJiKill;

public static class JiJiKillModule
{
    public const string GameTypeId = GameTypeIds.JiJiKill;
    public const string Route = "/jiji-kill";

    public static IServiceCollection AddJiJiKillGame(this IServiceCollection services)
    {
        services.AddSingleton<JiJiKillService>();
        return services;
    }

    public static WebApplication MapJiJiKillGame(this WebApplication app)
    {
        _ = app.Services.GetRequiredService<JiJiKillService>();
        app.MapGet(Route, (IWebHostEnvironment environment) => Results.File(
            Path.Combine(environment.WebRootPath, "games", "jiji-kill", "index.html"),
            "text/html; charset=utf-8"));
        app.Map("/games/jiji-kill/ws", HandleWebSocketAsync);
        return app;
    }

    private static async Task HandleWebSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var identity = context.RequestServices
            .GetRequiredService<IdentityService>()
            .FindByToken(context.Request.Query["token"]);
        if (identity is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
        await context.RequestServices.GetRequiredService<JiJiKillService>()
            .RunSocketAsync(socket, identity, context.RequestAborted);
    }
}
