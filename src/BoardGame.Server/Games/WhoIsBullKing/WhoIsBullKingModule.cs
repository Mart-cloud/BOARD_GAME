using System.Net.WebSockets;

namespace BoardGame.Server.Games.WhoIsBullKing;

public static class WhoIsBullKingModule
{
    public const string GameTypeId = GameTypeIds.WhoIsBullKing;
    public const string Route = "/who-is-bull-king";

    public static IServiceCollection AddWhoIsBullKingGame(this IServiceCollection services)
    {
        services.AddSingleton<WhoIsBullKingService>();
        return services;
    }

    public static WebApplication MapWhoIsBullKingGame(this WebApplication app)
    {
        _ = app.Services.GetRequiredService<WhoIsBullKingService>();
        app.MapGet(Route, (IWebHostEnvironment environment) => Results.File(
            Path.Combine(environment.WebRootPath, "games", "who-is-bull-king", "index.html"),
            "text/html; charset=utf-8"));

        app.Map("/games/who-is-bull-king/ws", HandleWebSocketAsync);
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
        await context.RequestServices.GetRequiredService<WhoIsBullKingService>()
            .RunSocketAsync(socket, identity, context.RequestAborted);
    }
}
