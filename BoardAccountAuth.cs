using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace DART.Multiplayer.Server;

public sealed class BoardLoginRequest
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string BoardId { get; set; } = "";
}

public sealed class BoardLoginResponse
{
    public bool Success { get; set; }
    public string AccessToken { get; set; } = "";
    public string TokenType { get; set; } = "Bearer";
    public int ExpiresIn { get; set; }
    public string UserId { get; set; } = "";
    public int AccountId { get; set; }
    public string Username { get; set; } = "";
    public string BoardId { get; set; } = "";
}

internal sealed class PhpBoardAuthResponse
{
    public bool Success { get; set; }
    public string UserId { get; set; } = "";
    public int AccountId { get; set; }
    public string Username { get; set; } = "";
    public string BoardId { get; set; } = "";
}

public sealed record BoardAccount(string UserId, int AccountId, string Username, string BoardId);

public sealed class BoardAccountAuthClient
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    readonly HttpClient http;

    public BoardAccountAuthClient(HttpClient http) => this.http = http;

    public async Task<BoardAccount?> AuthenticateAsync(
        string username, string password, string boardId, CancellationToken cancellationToken)
    {
        var endpoint = Environment.GetEnvironmentVariable("NDE_BOARD_AUTH_URL");
        var secret = Environment.GetEnvironmentVariable("NDE_MULTIPLAYER_HMAC_SECRET");
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
            throw new InvalidOperationException("NDE board authentication endpoint or HMAC secret is not configured.");

        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            username,
            password,
            boardId
        }, JsonOptions);

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var nonce = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
        var canonical = timestamp + "\n" + nonce + "\nPOST\n" + uri.AbsolutePath + "\n" +
            Encoding.UTF8.GetString(body);
        var signature = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();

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
        var result = await response.Content.ReadFromJsonAsync<PhpBoardAuthResponse>(
            JsonOptions, cancellationToken);
        if (result is null || !result.Success ||
            string.IsNullOrWhiteSpace(result.UserId) ||
            result.AccountId <= 0 ||
            !string.Equals(result.BoardId, boardId, StringComparison.Ordinal))
            return null;

        return new BoardAccount(result.UserId, result.AccountId, result.Username, result.BoardId);
    }

    static class Base64UrlEncoder
    {
        public static string Encode(byte[] value) =>
            Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

public sealed class BoardJwtTokenService
{
    readonly string key;
    readonly string issuer;
    readonly string audience;

    public BoardJwtTokenService()
    {
        key = Environment.GetEnvironmentVariable("NDE_JWT_SIGNING_KEY")
            ?? throw new InvalidOperationException("NDE_JWT_SIGNING_KEY is missing.");
        issuer = Environment.GetEnvironmentVariable("NDE_JWT_ISSUER") ?? "NDE.MultiplayerServer";
        audience = Environment.GetEnvironmentVariable("NDE_JWT_AUDIENCE") ?? "NDE.DartBoard";
    }

    public string Create(BoardAccount account)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, account.UserId),
            new Claim("userId", account.UserId),
            new Claim("accountId", account.AccountId.ToString()),
            new Claim("boardId", account.BoardId),
            new Claim(ClaimTypes.NameIdentifier, account.BoardId),
            new Claim("role", "board")
        };

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
