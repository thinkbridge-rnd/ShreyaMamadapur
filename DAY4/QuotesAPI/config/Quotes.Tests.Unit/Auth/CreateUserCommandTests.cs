namespace Quotes.Tests.Unit.Auth;

// The hidden password prompt of `create-user`, fed scripted key presses instead of a
// real console.
public sealed class CreateUserCommandTests
{
    [Fact]
    public void ReadMaskedPassword_PrintableKeysThenEnter_ReturnsThem()
    {
        // Act
        string password = Read("pa ss", Key(ConsoleKey.Enter));

        // Assert
        password.Should().Be("pa ss");
    }

    [Fact]
    public void ReadMaskedPassword_Backspace_RemovesOnlyTheLastCharacter()
    {
        // Act
        string password = Read("abc", Key(ConsoleKey.Backspace, '\b'), Typed('d'), Key(ConsoleKey.Enter));

        // Assert
        password.Should().Be("abd");
    }

    [Fact]
    public void ReadMaskedPassword_BackspaceOnEmptyInput_IsIgnored()
    {
        // Act
        string password = Read("", Key(ConsoleKey.Backspace, '\b'), Key(ConsoleKey.Backspace, '\b'),
            Typed('x'), Key(ConsoleKey.Enter));

        // Assert
        password.Should().Be("x");
    }

    [Fact]
    public void ReadMaskedPassword_OtherControlKeys_AreNotPartOfThePassword()
    {
        // Act: Tab, Escape and an arrow key (KeyChar '\0').
        string password = Read("a", Key(ConsoleKey.Tab, '\t'), Key(ConsoleKey.Escape, '\u001b'),
            Key(ConsoleKey.LeftArrow), Typed('b'), Key(ConsoleKey.Enter));

        // Assert
        password.Should().Be("ab");
    }

    [Fact]
    public void ReadMaskedPassword_StopsAtEnter_LeavingLaterKeysUnread()
    {
        // Arrange
        var keys = new Queue<ConsoleKeyInfo>([Typed('a'), Key(ConsoleKey.Enter), Typed('b')]);

        // Act
        string password = CreateUserCommand.ReadMaskedPassword(keys.Dequeue);

        // Assert
        password.Should().Be("a");
        keys.Should().ContainSingle().Which.KeyChar.Should().Be('b');
    }

    private static string Read(string typed, params ConsoleKeyInfo[] then)
    {
        var keys = new Queue<ConsoleKeyInfo>(typed.Select(Typed).Concat(then));
        return CreateUserCommand.ReadMaskedPassword(keys.Dequeue);
    }

    private static ConsoleKeyInfo Typed(char c) => new(c, ConsoleKey.A, false, false, false);

    private static ConsoleKeyInfo Key(ConsoleKey key, char c = '\0') => new(c, key, false, false, false);
}
