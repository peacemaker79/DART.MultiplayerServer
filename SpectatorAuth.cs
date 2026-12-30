using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace DART.Multiplayer.Server;

public sealed class SpectatorLoginRequest
{
    public string RoomCode { get; set; } = "";
    public string MatchPassword { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
}

internal sealed class PhpSpectatorAuthResponse
{
    public bool Success { get; set; }
    public string UserId { get; set; } = "";
    public int AccountId { get; set; }
    public string Username { get; set; } = "";
}

public sealed record SpectatorAccount(string UserId, int AccountId, string Username);

public sealed class SpectatorAccountAuthClient
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    readonly HttpClient http;

    public SpectatorAccountAuthClient(HttpClient http) => this.http = http;

    public async Task<SpectatorAccount?> AuthenticateAsync(
        string username, string password, CancellationToken cancellationToken)
    {
        var endpoint = Environment.GetEnvironmentVariable("NDE_SPECTATOR_AUTH_URL");
        var secret = Environment.GetEnvironmentVariable("NDE_MULTIPLAYER_HMAC_SECRET");
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
            throw new InvalidOperationException("NDE spectator authentication endpoint or HMAC secret is not configured.");

        var body = JsonSerializer.SerializeToUtf8Bytes(new { username, password }, JsonOptions);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var canonical = timestamp + "\n" + nonce + "\nPOST\n" + uri.AbsolutePath + "\n" +
            Encoding.UTF8.GetString(body);
        var signature = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-NDE-TIMESTAMP", timestamp);
        request.Headers.Add("X-NDE-NONCE", nonce);
        request.Headers.Add("X-NDE-SIGNATURE", signature);

        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or
            System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.BadRequest)
            return null;
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PhpSpectatorAuthResponse>(
            JsonOptions, cancellationToken);
        if (result is null || !result.Success || string.IsNullOrWhiteSpace(result.UserId) ||
            result.AccountId <= 0) return null;
        return new SpectatorAccount(result.UserId, result.AccountId, result.Username);
    }
}

public sealed class SpectatorTokenService
{
    readonly string key;
    readonly string issuer;

    public SpectatorTokenService()
    {
        key = Environment.GetEnvironmentVariable("NDE_JWT_SIGNING_KEY")
            ?? throw new InvalidOperationException("NDE_JWT_SIGNING_KEY is missing.");
        issuer = Environment.GetEnvironmentVariable("NDE_JWT_ISSUER") ?? "NDE.MultiplayerServer";
    }

    public string Create(string roomId, SpectatorAccount? account)
    {
        var claims = new List<System.Security.Claims.Claim>
        {
            new(JwtRegisteredClaimNames.Sub, account?.UserId ?? "anonymous"),
            new("roomId", roomId),
            new("role", "spectator"),
            new("authType", account is null ? "anonymous" : "nde_account")
        };
        if (account is not null)
        {
            claims.Add(new("accountId", account.AccountId.ToString()));
            claims.Add(new("username", account.Username));
        }

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: "NDE.LiveViewer",
            claims: claims,
            notBefore: DateTime.UtcNow.AddSeconds(-5),
            expires: DateTime.UtcNow.AddHours(12),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
