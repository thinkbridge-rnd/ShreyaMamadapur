# Day 4 Task 7 — Configuration done right

[GitHub source on main](https://github.com/thinkbridge-rnd/ShreyaMamadapur/tree/main/DAY4/QuotesAPI/config)

## 1. Typed options in `Auth/JwtOptions.cs`

```csharp
namespace QuotesApi;

// Bound from the "Jwt" configuration section. Issuer and Audience live in
// appsettings.json; SigningKey comes from user secrets or an environment
// variable and is never committed.
public sealed record JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinKeyBytes = 32; // 256 bits, required for HS256.
    public static readonly TimeSpan DefaultAccessTokenLifetime = TimeSpan.FromMinutes(15);

    // Each rotation issues a replacement with a fresh lifetime of this length.
    public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);

    public TimeSpan AccessTokenLifetime { get; init; } = DefaultAccessTokenLifetime;

    public string Issuer { get; init; } = string.Empty;
    public string Audience { get; init; } = string.Empty;

    // Base64-encoded random bytes.
    public string SigningKey { get; init; } = string.Empty;

    public override string ToString() => nameof(JwtOptions);

    public bool TryGetKeyBytes(out byte[] key)
    {
        try
        {
            key = Convert.FromBase64String(SigningKey);
            return key.Length >= MinKeyBytes;
        }
        catch (FormatException)
        {
            key = [];
            return false;
        }
    }

    public byte[] GetKeyBytes() =>
        TryGetKeyBytes(out byte[] key)
            ? key
            : throw new InvalidOperationException("Jwt:SigningKey is missing or invalid.");
}
```

## 2. JWT section in `appsettings.json`

```json
{
  "Jwt": {
    "Issuer": "quotes-api",
    "Audience": "quotes-api",
    "AccessTokenLifetime": "00:15:00"
  }
}
```

`appsettings.Development.json` sets the lifetime to `00:20:00`. The signing key comes from `Jwt:SigningKey` in .NET user secrets for local development or a Key Vault reference in the `Jwt__SigningKey` application setting on Azure App Service.

## 3. DI registration in `Extensions/AuthExtensions.cs`

```csharp
services.Configure<JwtOptions>(config.GetSection(JwtOptions.SectionName));
```

The API validates the issuer, audience, signing key, and token lifetime at startup.

## 4. Service injection in `Auth/TokenService.cs`

```csharp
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
```

`TokenService` takes `IOptions<JwtOptions>` and uses the configured lifetime to set JWT expiration. Login and refresh also use that lifetime for `expires_in`. Use `IOptionsSnapshot<T>` for scoped reads and `IOptionsMonitor<T>` for singleton change notifications from reloadable configuration providers.

## Verified JWT configuration precedence

I restarted the API for each case, called `POST /api/auth/login`, and compared the response's `expires_in` with the lifetime calculated from the JWT's `exp - iat` claims.

| Winning configuration source | Login `expires_in` | JWT lifetime |
| --- | ---: | ---: |
| `Jwt__AccessTokenLifetime=00:05:00` in Development | 300 s | 300 s |
| `appsettings.Development.json` with the environment override removed | 1200 s | 1200 s |
| `appsettings.json` in Production with the environment override removed | 900 s | 900 s |

All three live checks and all 183 automated tests passed.
