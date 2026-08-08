using System.Net;

namespace BoardGame.Server;

public static class TestRoomEndpoints
{
    public static void MapTestRoomEndpoints(this WebApplication app)
    {
        app.MapGet("/test_room", (HttpContext context, IWebHostEnvironment environment) =>
            LocalGamePage(context, environment));
        app.MapGet("/test_room/test-room.css", (HttpContext context, IWebHostEnvironment environment) =>
            LocalFile(context, environment, "test-room.css", "text/css; charset=utf-8"));
        app.MapGet("/test_room/test-room.js", (HttpContext context, IWebHostEnvironment environment) =>
            LocalFile(context, environment, "test-room.js", "text/javascript; charset=utf-8"));

        app.MapGet("/test_room/api/state", (HttpContext context, TestRoomService service) =>
            LocalJson(context, service.GetState));
        app.MapPost("/test_room/api/reset", (HttpContext context, TestRoomService service, TestRoomCreateRequest request) =>
            LocalJson(context, () => service.Reset(request.PlayerCount)));
        app.MapPost("/test_room/api/play", (HttpContext context, TestRoomService service, TestRoomPlayRequest request) =>
            LocalJson(context, () => service.Play(request)));
        app.MapPost("/test_room/api/draw", (HttpContext context, TestRoomService service, TestRoomPlayerRequest request) =>
            LocalJson(context, () => service.Draw(request)));
        app.MapPost("/test_room/api/pass", (HttpContext context, TestRoomService service, TestRoomPlayerRequest request) =>
            LocalJson(context, () => service.Pass(request)));
        app.MapPost("/test_room/api/challenge", (HttpContext context, TestRoomService service, TestRoomChallengeRequest request) =>
            LocalJson(context, () => service.Challenge(request)));
        app.MapPost("/test_room/api/social", (HttpContext context, TestRoomService service, TestRoomSocialRequest request) =>
            LocalJson(context, () => service.SocialInteraction(request)));
        app.MapPost("/test_room/api/request-end", (HttpContext context, TestRoomService service, TestRoomPlayerRequest request) =>
            LocalJson(context, () => service.RequestEnd(request)));
        app.MapPost("/test_room/api/vote-end", (HttpContext context, TestRoomService service, TestRoomVoteRequest request) =>
            LocalJson(context, () => service.VoteEnd(request)));
        app.MapPost("/test_room/api/queue", (HttpContext context, TestRoomService service, TestRoomQueueRequest request) =>
            LocalJson(context, () => service.QueueDraw(request)));
        app.MapPost("/test_room/api/queue/clear", (HttpContext context, TestRoomService service) =>
            LocalJson(context, service.ClearQueue));
        app.MapPost("/test_room/api/cards/add", (HttpContext context, TestRoomService service, TestRoomCardRequest request) =>
            LocalJson(context, () => service.AddCards(request)));
        app.MapPost("/test_room/api/cards/remove", (HttpContext context, TestRoomService service, TestRoomRemoveCardRequest request) =>
            LocalJson(context, () => service.RemoveCard(request)));
        app.MapPost("/test_room/api/top", (HttpContext context, TestRoomService service, TestRoomTopCardRequest request) =>
            LocalJson(context, () => service.SetTopCard(request)));
        app.MapPost("/test_room/api/turn", (HttpContext context, TestRoomService service, TestRoomPlayerRequest request) =>
            LocalJson(context, () => service.ForceTurn(request)));
        app.MapPost("/test_room/api/turn/countdown", (HttpContext context, TestRoomService service, TestRoomCountdownRequest request) =>
            LocalJson(context, () => service.SetTurnCountdown(request)));
    }

    private static async Task<IResult> LocalGamePage(
        HttpContext context,
        IWebHostEnvironment environment)
    {
        if (!IsLocal(context))
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "no-store";
        var html = await File.ReadAllTextAsync(
            Path.Combine(environment.WebRootPath, "games", "uno", "index.html"),
            context.RequestAborted);
        var assetVersion = Math.Max(
            File.GetLastWriteTimeUtc(Path.Combine(environment.WebRootPath, "games", "uno", "styles.css")).Ticks,
            File.GetLastWriteTimeUtc(Path.Combine(environment.WebRootPath, "games", "uno", "app.js")).Ticks);
        html = html
            .Replace("href=\"/games/uno/styles.css?v=20260808.1\"", $"href=\"/games/uno/styles.css?v={assetVersion}\"", StringComparison.Ordinal)
            .Replace("src=\"/games/uno/app.js?v=20260808.1\"", $"src=\"/games/uno/app.js?v={assetVersion}\"", StringComparison.Ordinal)
            .Replace(
                "</head>",
                "  <meta name=\"robots\" content=\"noindex,nofollow,noarchive\">\n" +
                "  <link rel=\"stylesheet\" href=\"/test_room/test-room.css\">\n" +
                "  <script src=\"/test_room/test-room.js\" defer></script>\n</head>",
                StringComparison.Ordinal);
        return Results.Content(html, "text/html; charset=utf-8");
    }

    private static IResult LocalFile(
        HttpContext context,
        IWebHostEnvironment environment,
        string fileName,
        string contentType)
    {
        if (!IsLocal(context))
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.File(
            Path.Combine(environment.ContentRootPath, "Games", "Uno", "TestRoom", fileName),
            contentType);
    }

    private static IResult LocalJson(HttpContext context, Func<TestRoomResponse> action)
    {
        if (!IsLocal(context))
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(action());
    }

    private static bool IsLocal(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        var host = context.Request.Host.Host;
        return address is not null && IPAddress.IsLoopback(address) &&
               (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                host == "127.0.0.1" || host == "::1" || host == "[::1]");
    }
}
