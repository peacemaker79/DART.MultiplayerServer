using System.Text;
using DART.Multiplayer.Server;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.PolicyScheme;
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
builder.Services.AddSingleton<BoardJwtTokenService>();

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
