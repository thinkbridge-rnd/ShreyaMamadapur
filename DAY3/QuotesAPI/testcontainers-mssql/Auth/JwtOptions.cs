namespace QuotesApi;

// Bound from the "Jwt" configuration section. Issuer and Audience live in
// appsettings.json; SigningKey comes from user secrets or an environment
// variable and is never committed.
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinKeyBytes = 32; // 256 bits, required for HS256.
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    // Each rotation issues a replacement with a fresh lifetime of this length.
    public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;

    // Base64-encoded random bytes.
    public string SigningKey { get; set; } = string.Empty;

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
