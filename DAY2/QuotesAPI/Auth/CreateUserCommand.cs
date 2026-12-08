namespace QuotesApi;

// Creates a local user, or resets that user's password if the email already exists.
//   dotnet run -- create-user you@example.com
// The password is read from the console (hidden) or from standard input, never
// from the command line, so it does not end up in shell history.
public static class CreateUserCommand
{
    public const string Name = "create-user";
    private const int MinPasswordLength = 12;

    public static async Task<int> RunAsync(IServiceProvider services, string email)
    {
        if (!email.Contains('@') || email.Trim().Length > User.MaxEmailLength)
        {
            Console.Error.WriteLine("Enter a valid email address.");
            return 1;
        }

        string password = ReadPassword();
        if (password.Length < MinPasswordLength)
        {
            Console.Error.WriteLine($"The password must be at least {MinPasswordLength} characters.");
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
            Console.WriteLine($"Created user {user.Email}.");
        }
        else
        {
            user.ChangePasswordHash(hash);
            await users.UpdateAsync(user, CancellationToken.None);
            Console.WriteLine($"Updated the password for {user.Email}.");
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
        var password = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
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

        Console.WriteLine();
        return password.ToString();
    }
}
