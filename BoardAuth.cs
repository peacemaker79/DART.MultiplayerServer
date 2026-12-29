using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace DART.Multiplayer.Server;

public sealed class BoardDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string PlayerCam { get; set; } = "";
    public string BoardCam { get; set; } = "";
    public string TokenSha256 { get; set; } = "";
}

public sealed class BoardRegistry
{
    // Directly compatible with the DART.StatusServer registry JSON.
    public string ReaderTokenSha256 { get; set; } = "";
    public List<BoardDefinition> Boards { get; set; } = new();

    public static BoardRegistry Load(string path)
    {
        var registry = JsonSerializer.Deserialize<BoardRegistry>(File.ReadAllText(path),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Empty board registry.");
        if (!IsHash(registry.ReaderTokenSha256) || registry.Boards.Count is < 1 or > 100)
            throw new InvalidOperationException("Configure a reader token and 1–100 boards.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { registry.ReaderTokenSha256 };
        var cameras = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in registry.Boards)
        {
            if (!ValidId(b.Id) || !ids.Add(b.Id) || !IsHash(b.TokenSha256) ||
                !hashes.Add(b.TokenSha256) || string.IsNullOrWhiteSpace(b.Name) ||
                b.Name.Length > 100 || !ValidId(b.PlayerCam) || !ValidId(b.BoardCam) ||
                !cameras.Add(b.PlayerCam) || !cameras.Add(b.BoardCam))
                throw new InvalidOperationException("Invalid or duplicate board, camera or token.");
        }
        return registry;
    }

    public static bool ValidId(string? id) =>
        Regex.IsMatch(id ?? "", @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z");

    public static bool IsHash(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    public ClaimsPrincipal? Authenticate(string token)
    {
        if (!IsHash(token)) return null;
        byte[] actual = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        bool Equal(string hash) => CryptographicOperations.FixedTimeEquals(actual,
            Convert.FromHexString(hash));
        if (Equal(ReaderTokenSha256))
            return Principal("reader", "reader");
        foreach (var b in Boards)
            if (Equal(b.TokenSha256)) return Principal(b.Id, "board");
        return null;
    }

    public BoardDefinition FindBoard(string id) =>
        Boards.FirstOrDefault(b => b.Id == id) ?? throw new GameRuleException("unknown_board");
    static ClaimsPrincipal Principal(string id, string role) =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id),
            new Claim(ClaimTypes.Role, role)
        }, "BoardToken"));
}

public sealed class BoardAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    readonly BoardRegistry registry;
    public BoardAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder, BoardRegistry registry)
        : base(options, logger, encoder) => this.registry = registry;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Native .NET SignalR clients use HTTP Authorization. No token in URLs.
        string header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());
        var principal = registry.Authenticate(header.Substring(7));
        // Keep the existing read-only monitor token. Board connections must
        // authenticate through /auth/board-login and receive an account JWT.
        if (principal is null || !principal.IsInRole("reader"))
            return Task.FromResult(AuthenticateResult.Fail("Account login required."));
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(principal, Scheme.Name)));
    }
}

public sealed class GameRuleException : Exception
{
    public GameRuleException(string code) : base(code) { }
}
