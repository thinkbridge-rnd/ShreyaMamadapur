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
