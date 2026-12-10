using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace QuotesApi;

public sealed record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

// Creates the two kinds of token. Refresh tokens are only generated and hashed here;
// RefreshTokenService stores the hash and redeems them.
public sealed class TokenService(IOptions<JwtOptions> options, IClock clock)
{
    private static readonly JsonWebTokenHandler Handler = new();

    public int AccessTokenLifetimeSeconds => (int)options.Value.AccessTokenLifetime.TotalSeconds;

    public string CreateAccessToken(User user)
    {
        JwtOptions jwt = options.Value;
        DateTime now = clock.UtcNow.UtcDateTime;

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(jwt.AccessTokenLifetime),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [JwtRegisteredClaimNames.Email] = user.Email,
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
                ["scope"] = "quotes.write"
            },
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(jwt.GetKeyBytes()), SecurityAlgorithms.HmacSha256)
        };

        return Handler.CreateToken(descriptor);
    }

    // An opaque value with 256 random bits. Only the caller ever sees it.
    public static string CreateRefreshToken() =>
        Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    // What the database stores: SHA-256 as 64 hex characters. The token is already
    // high-entropy random data, so a fast unsalted hash is enough and allows lookup.
    public static string HashRefreshToken(string refreshToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
}
