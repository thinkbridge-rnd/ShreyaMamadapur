namespace QuotesApi;

public sealed class User
{
    public const int MaxEmailLength = 254;

    public User(string email, string passwordHash)
    {
        Email = NormalizeEmail(email);
        PasswordHash = passwordHash;
    }

    public int Id { get; private set; }
    public string Email { get; private set; }

    // A BCrypt hash; the plain password is never stored.
    public string PasswordHash { get; private set; }

    public void ChangePasswordHash(string passwordHash) => PasswordHash = passwordHash;

    // Emails are stored and looked up trimmed and lower-case.
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
