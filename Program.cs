using DART.Multiplayer.Server;
using Microsoft.AspNetCore.Authentication;

var registryFile = Environment.GetEnvironmentVariable("DART_BOARD_REGISTRY")
    ?? "/etc/dart-multiplayer/boards.json";
var dbFile = Environment.GetEnvironmentVariable("DART_MULTIPLAYER_DB")
    ?? "/var/lib/dart-multiplayer/matches.db";

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5081");
builder.Services.AddSingleton(BoardRegistry.Load(registryFile));
builder.Services.AddSingleton(new MatchStore(dbFile));
builder.Services.AddAuthentication("BoardToken")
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
app.MapHub<GameHub>("/hubs/game").RequireAuthorization();
app.Run();
