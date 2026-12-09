using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace QuotesApi;

public sealed record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

public sealed class TokenService(IOptions<JwtOptions> options, IClock clock)
{
    private static readonly JsonWebTokenHandler Handler = new();

    public LoginResponse CreateTokens(User user)
    {
        JwtOptions jwt = options.Value;
        DateTime now = clock.UtcNow.UtcDateTime;

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(JwtOptions.AccessTokenLifetime),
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

        return new LoginResponse(
            Handler.CreateToken(descriptor),
            CreateRefreshToken(),
            (int)JwtOptions.AccessTokenLifetime.TotalSeconds);
    }

    // An opaque random value. It is not stored and there is no refresh endpoint
    // yet, so in this exercise the server cannot redeem it for anything.
    private static string CreateRefreshToken() =>
        Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
}
