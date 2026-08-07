using BoardGame.Server;
using System.Security.Cryptography;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<FileStore>();
builder.Services.AddSingleton<RoomCodeRegistry>();
builder.Services.AddSingleton<IdentityService>();
builder.Services.AddSingleton<RoomService>();
builder.Services.AddSingleton<SocketHub>();
builder.Services.AddSingleton<TestRoomService>();
builder.Services.AddHostedService<GameTimerService>();

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers.Expires = "0";
        return Task.CompletedTask;
    });
    await next();
});
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Context.Response.Headers.Pragma = "no-cache";
        context.Context.Response.Headers.Expires = "0";
    }
});
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(20)
});

app.MapGet("/", (IWebHostEnvironment environment) => Results.File(
    Path.Combine(environment.WebRootPath, "lobby.html"),
    "text/html; charset=utf-8"));

app.MapGet("/uno", (IWebHostEnvironment environment) => Results.File(
    Path.Combine(environment.WebRootPath, "index.html"),
    "text/html; charset=utf-8"));

app.MapGet("/api/rooms/{roomCode}", (string roomCode, RoomCodeRegistry roomCodes) =>
{
    var gameType = roomCodes.GetGameType(roomCode);
    var gamePath = gameType is null ? null : GameTypeIds.GetRoute(gameType);
    return gameType is null || gamePath is null
        ? Results.NotFound(new { code = "room_not_found", message = "没有找到这个房间。" })
        : Results.Ok(new
        {
            roomCode = roomCode.Trim().ToUpperInvariant(),
            gameType,
            gamePath
        });
});

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    serverTimeUtc = DateTimeOffset.UtcNow,
    protocolVersion = 1,
    webClientVersion = "20260808.1"
}));

app.MapGet("/api/monitor/{accessKey}", (
    string accessKey,
    HttpContext context,
    IConfiguration configuration,
    IdentityService identities,
    RoomService rooms) =>
{
    if (!IsMonitorKey(accessKey, configuration))
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "no-store";
    var roomViews = rooms.GetMonitorRooms();
    var membership = roomViews
        .SelectMany(room => room.Players.Select(player => new { player.PlayerId, room.Code }))
        .GroupBy(item => item.PlayerId)
        .ToDictionary(group => group.Key, group => group.First().Code);
    var guests = identities.GetMonitorGuests().Select(guest => new
        {
            guest.PlayerId,
            guest.Name,
            guest.AvatarId,
            guest.LastSeenUtc,
            roomCode = membership.GetValueOrDefault(guest.PlayerId)
        })
        .ToList();

    return Results.Ok(new
    {
        serverTimeUtc = DateTimeOffset.UtcNow,
        roomCount = roomViews.Count,
        guestCount = guests.Count(),
        connectedPlayerCount = roomViews.Sum(room => room.Players.Count(player => player.Connected)),
        rooms = roomViews,
        guests
    });
});

app.MapGet("/monitor/{accessKey}", (
    string accessKey,
    HttpContext context,
    IConfiguration configuration,
    IWebHostEnvironment environment) =>
{
    if (!IsMonitorKey(accessKey, configuration))
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "no-store";
    return Results.File(
        Path.Combine(environment.WebRootPath, "monitor.html"),
        "text/html; charset=utf-8");
});

app.MapPost("/api/monitor/{accessKey}/rooms/{roomCode}/terminate", async (
    string accessKey,
    string roomCode,
    HttpContext context,
    IConfiguration configuration,
    RoomService rooms,
    SocketHub hub) =>
{
    if (!IsMonitorKey(accessKey, configuration))
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "no-store";
    var result = rooms.EndMatchByAdministrator(roomCode);
    if (!result.Success)
    {
        return result.ErrorCode == "room_not_found"
            ? Results.NotFound(new { code = result.ErrorCode, message = result.Message })
            : Results.Conflict(new { code = result.ErrorCode, message = result.Message });
    }

    await hub.BroadcastRoomAsync(
        result.RoomCode!,
        result.Events,
        context.RequestAborted);
    return Results.Ok(new
    {
        roomCode = result.RoomCode,
        status = "finished",
        endReason = "admin"
    });
});

app.MapGet("/api/console/{accessKey}", (
    string accessKey,
    HttpContext context,
    IConfiguration configuration,
    RoomService rooms) =>
{
    if (!IsMonitorKey(accessKey, configuration))
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new
    {
        serverTimeUtc = DateTimeOffset.UtcNow,
        rooms = rooms.GetTestConsoleRooms()
    });
});

app.MapPost("/api/console/{accessKey}/next-draw", (
    string accessKey,
    ForceNextDrawRequest request,
    HttpContext context,
    IConfiguration configuration,
    RoomService rooms) =>
{
    if (!IsMonitorKey(accessKey, configuration))
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "no-store";
    var result = rooms.ForceNextDrawCard(request.RoomCode, request.CardId);
    if (!result.Success)
    {
        return Results.BadRequest(new
        {
            code = result.ErrorCode,
            message = result.Message
        });
    }

    var room = rooms.GetTestConsoleRooms().First(candidate => candidate.Code == result.RoomCode);
    return Results.Ok(new
    {
        roomCode = result.RoomCode,
        nextDrawCard = room.NextDrawCard
    });
});

app.MapGet("/console/{accessKey}", (
    string accessKey,
    HttpContext context,
    IConfiguration configuration,
    IWebHostEnvironment environment) =>
{
    if (!IsMonitorKey(accessKey, configuration))
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "no-store";
    return Results.File(
        Path.Combine(environment.WebRootPath, "console.html"),
        "text/html; charset=utf-8");
});

app.MapPost("/api/guest", async (GuestRequest request, IdentityService identities, RoomService rooms, SocketHub hub) =>
{
    var guest = identities.GetOrCreate(request.Token, request.Name, request.AvatarId);
    var roomCode = rooms.UpdatePlayerIdentity(guest.PlayerId, guest.Name, guest.AvatarId);
    if (roomCode is not null)
    {
        await hub.BroadcastRoomAsync(roomCode);
    }
    return Results.Ok(new
    {
        guest.PlayerId,
        guest.Token,
        guest.Name,
        guest.AvatarId,
        protocolVersion = 1,
        webClientVersion = "20260808.1"
    });
});

app.Map("/ws", async context =>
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

    var socket = await context.WebSockets.AcceptWebSocketAsync();
    await SocketProtocol.RunAsync(
        socket,
        identity,
        context.RequestServices.GetRequiredService<SocketHub>(),
        context.RequestServices.GetRequiredService<RoomService>(),
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("WebSocket"),
        context.RequestAborted);
});

app.MapTestRoomEndpoints();

app.MapFallback(() => Results.Redirect("/"));
app.Run();

static bool IsMonitorKey(string suppliedKey, IConfiguration configuration)
{
    var expectedKey = configuration["MONITOR_ACCESS_KEY"];
    if (string.IsNullOrWhiteSpace(expectedKey) || suppliedKey.Length != expectedKey.Length)
    {
        return false;
    }

    return CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(suppliedKey),
        Encoding.UTF8.GetBytes(expectedKey));
}

public sealed record GuestRequest(string? Token, string? Name, string? AvatarId);
public sealed record ForceNextDrawRequest(string? RoomCode, string? CardId);

public partial class Program;
