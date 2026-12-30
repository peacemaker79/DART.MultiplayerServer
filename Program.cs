using System.Text;
using DART.Multiplayer.Server;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var registryFile = Environment.GetEnvironmentVariable("DART_BOARD_REGISTRY")
    ?? "/etc/dart-multiplayer/boards.json";
var dbFile = Environment.GetEnvironmentVariable("DART_MULTIPLAYER_DB")
    ?? "/var/lib/dart-multiplayer/matches.db";

var jwtKey = Environment.GetEnvironmentVariable("NDE_JWT_SIGNING_KEY");
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("NDE_JWT_SIGNING_KEY must be configured with at least 32 bytes.");

var issuer = Environment.GetEnvironmentVariable("NDE_JWT_ISSUER") ?? "NDE.MultiplayerServer";
var audience = Environment.GetEnvironmentVariable("NDE_JWT_AUDIENCE") ?? "NDE.DartBoard";

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5081");
builder.Services.AddSingleton(BoardRegistry.Load(registryFile));
builder.Services.AddSingleton(new MatchStore(dbFile));
builder.Services.AddHttpClient<BoardAccountAuthClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddHttpClient<SpectatorAccountAuthClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddSingleton<BoardJwtTokenService>();
builder.Services.AddSingleton<SpectatorTokenService>();

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = "SmartBearer";
    options.DefaultChallengeScheme = "SmartBearer";
})
.AddPolicyScheme("SmartBearer", "JWT or legacy reader/board token", options =>
{
    options.ForwardDefaultSelector = context =>
    {
        var header = context.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header[7..].Trim() : "";
        return token.Count(c => c == '.') == 2 ? JwtBearerDefaults.AuthenticationScheme : "BoardToken";
    };
})
.AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,
        ValidateAudience = true,
        ValidAudience = audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "userId",
        RoleClaimType = "role"
    };
})
.AddScheme<AuthenticationSchemeOptions, BoardAuthHandler>("BoardToken", _ => { });

builder.Services.AddAuthorization();
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = false;
    options.MaximumReceiveMessageSize = 16 * 1024;
    options.MaximumParallelInvocationsPerClient = 1;
});

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/public/live/matches", (MatchStore store) =>
{
    var matches = store.ListPublicRunningMatches().Select(match => new
    {
        roomId = match.RoomId,
        roomCode = match.RoomCode,
        isPublic = true,
        status = match.Status,
        version = match.Version,
        startScore = match.StartScore,
        doubleOut = match.DoubleOut,
        firstToLegs = match.FirstToLegs,
        legNumber = match.LegNumber,
        currentPlayerBoardId = match.CurrentPlayerBoardId,
        dartsInVisit = match.DartsInVisit,
        currentVisit = match.CurrentVisit.Select(dart => new
        {
            boardId = dart.BoardId, segment = dart.Segment, multiplier = dart.Multiplier,
            score = dart.Score, bust = dart.Bust, legWon = dart.LegWon,
            remainingAfter = dart.RemainingAfter
        }),
        lastCompletedVisit = match.LastCompletedVisit.Select(dart => new
        {
            boardId = dart.BoardId, segment = dart.Segment, multiplier = dart.Multiplier,
            score = dart.Score, bust = dart.Bust, legWon = dart.LegWon,
            remainingAfter = dart.RemainingAfter
        }),
        lastDart = match.LastDart == null ? null : new
        {
            boardId = match.LastDart.BoardId, segment = match.LastDart.Segment,
            multiplier = match.LastDart.Multiplier, score = match.LastDart.Score,
            bust = match.LastDart.Bust, legWon = match.LastDart.LegWon,
            remainingAfter = match.LastDart.RemainingAfter
        },
        players = match.Players.Select(player => new
        {
            boardId = player.BoardId, name = player.Name, remaining = player.Remaining,
            legsWon = player.LegsWon, dartsThrown = player.DartsThrown,
            dartsInLeg = player.DartsInLeg
        }),
        updatedAtUtc = match.UpdatedAtUtc
    });
    return Results.Ok(new { matches, updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
}).AllowAnonymous();

app.MapPost("/auth/live-spectator-login", async (
    SpectatorLoginRequest request,
    MatchStore store,
    SpectatorAccountAuthClient authClient,
    SpectatorTokenService tokenService,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.RoomCode) ||
        string.IsNullOrWhiteSpace(request.MatchPassword) ||
        request.MatchPassword.Length > 128)
        return Results.BadRequest(new { success = false, error = "invalid_request" });

    if (!store.VerifyPrivateSpectatorPassword(
        request.RoomCode, request.MatchPassword, out var roomId, out var allowAnonymous))
        return Results.Json(new { success = false, error = "spectator_access_denied" },
            statusCode: StatusCodes.Status401Unauthorized);

    var hasUsername = !string.IsNullOrWhiteSpace(request.Username);
    var hasPassword = !string.IsNullOrEmpty(request.Password);
    if (hasUsername != hasPassword || (!allowAnonymous && !hasUsername))
        return Results.Json(new { success = false, error = "spectator_access_denied" },
            statusCode: StatusCodes.Status401Unauthorized);

    SpectatorAccount? account = null;
    if (hasUsername)
    {
        account = await authClient.AuthenticateAsync(
            request.Username.Trim(), request.Password, cancellationToken);
        if (account is null)
            return Results.Json(new { success = false, error = "spectator_access_denied" },
                statusCode: StatusCodes.Status401Unauthorized);
    }

    var token = tokenService.Create(roomId, account);
    context.Response.Cookies.Append("nde_live_spectator", token, new CookieOptions
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/multiplayer/live",
        MaxAge = TimeSpan.FromHours(12),
        IsEssential = true
    });
    return Results.Ok(new { success = true, roomId, expiresIn = 43200 });
}).AllowAnonymous();

app.MapPost("/auth/board-login", async (
    BoardLoginRequest request,
    BoardAccountAuthClient authClient,
    BoardJwtTokenService tokenService,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Username) ||
        string.IsNullOrEmpty(request.Password) ||
        !BoardRegistry.ValidId(request.BoardId))
        return Results.BadRequest(new { success = false, error = "invalid_request" });

    var account = await authClient.AuthenticateAsync(
        request.Username.Trim(), request.Password, request.BoardId, cancellationToken);

    if (account is null)
        return Results.Json(new { success = false, error = "authentication_failed" },
            statusCode: StatusCodes.Status401Unauthorized);

    var token = tokenService.Create(account);
    return Results.Ok(new BoardLoginResponse
    {
        Success = true,
        AccessToken = token,
        TokenType = "Bearer",
        ExpiresIn = 1800,
        UserId = account.UserId,
        AccountId = account.AccountId,
        Username = account.Username,
        BoardId = account.BoardId
    });
}).AllowAnonymous();

app.MapHub<GameHub>("/hubs/game").RequireAuthorization();
app.Run();
