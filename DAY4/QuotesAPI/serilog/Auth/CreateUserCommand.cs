namespace QuotesApi;

// Creates a local user, or resets that user's password if the email already exists.
//   dotnet run -- create-user you@example.com
// The password is read from the console (hidden) or from standard input, never
// from the command line, so it does not end up in shell history.
public static class CreateUserCommand
{
    public const string Name = "create-user";
    private const int MinPasswordLength = 12;

    public static Task<int> RunAsync(IServiceProvider services, string email) =>
        RunAsync(services, email, ReadPassword, Console.Out, Console.Error);

    // The console is passed in so tests can supply the password and read the output
    // without touching the process-wide Console.
    internal static async Task<int> RunAsync(
        IServiceProvider services, string email, Func<string> readPassword,
        TextWriter output, TextWriter error)
    {
        if (!email.Contains('@') || email.Trim().Length > User.MaxEmailLength)
        {
            error.WriteLine("Enter a valid email address.");
            return 1;
        }

        string password = readPassword();
        if (password.Length < MinPasswordLength)
        {
            error.WriteLine($"The password must be at least {MinPasswordLength} characters.");
            return 1;
        }

        string hash = BCrypt.Net.BCrypt.HashPassword(password);

        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var user = await users.GetByEmailAsync(email, CancellationToken.None);

        if (user is null)
        {
            user = new User(email, hash);
            await users.AddAsync(user, CancellationToken.None);
            output.WriteLine($"Created user {user.Email}.");
        }
        else
        {
            user.ChangePasswordHash(hash);
            await users.UpdateAsync(user, CancellationToken.None);
            output.WriteLine($"Updated the password for {user.Email}.");
        }

        return 0;
    }

    private static string ReadPassword()
    {
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        Console.Write("Password: ");
        string password = ReadMaskedPassword(() => Console.ReadKey(intercept: true));
        Console.WriteLine();
        return password;
    }

    // Builds the password from key presses until Enter: Backspace deletes the last
    // character, other control keys are ignored. Nothing is echoed.
    internal static string ReadMaskedPassword(Func<ConsoleKeyInfo> readKey)
    {
        var password = new System.Text.StringBuilder();
        while (true)
        {
            var key = readKey();
            if (key.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (password.Length > 0)
                {
                    password.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                password.Append(key.KeyChar);
            }
        }

        return password.ToString();
    }
}
