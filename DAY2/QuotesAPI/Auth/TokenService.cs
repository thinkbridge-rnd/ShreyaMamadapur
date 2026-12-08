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

    public static int ExpiresInSeconds => (int)JwtOptions.AccessTokenLifetime.TotalSeconds;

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
            Expires = now.Add(JwtOptions.AccessTokenLifetime),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [JwtRegisteredClaimNames.Email] = user.Email,
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N")
            },
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(jwt.GetKeyBytes()), SecurityAlgorithms.HmacSha256)
        };

        return Handler.CreateToken(descriptor);
    }
}
