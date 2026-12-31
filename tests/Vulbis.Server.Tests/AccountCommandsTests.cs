using Vulbis.Launcher;
using Vulbis.Server.Managers;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>How the owner of a new server, which has no account, gets the first one.</summary>
[Trait("Needs", "ImportedData")]
public sealed class AccountCommandsTests
{
    private const string Password = "a long enough one";
    private readonly string _login = "owner" + Guid.NewGuid().ToString("N")[..8];

    public AccountCommandsTests() => DatabaseManager.Initialize();

    [Fact]
    public void The_owner_creates_an_administrator_who_can_come_in()
    {
        var (code, said) = Run(["account", "create", _login, "--admin"]);

        Assert.Equal(0, code);
        Assert.DoesNotContain(Password, said);
        Assert.True(DatabaseManager.ValidateAccountCredentials(_login, Password, "", out var account, out _));
        Assert.Equal(Roles.Administrador, account!.Role);
    }

    [Fact]
    public void An_account_is_a_player_until_the_owner_says_otherwise()
    {
        Assert.Equal(0, Run(["account", "create", _login]).Code);
        Assert.Equal(Roles.Jugador, RoleNow());
        Assert.Equal(0, Run(["account", "role", _login, "moderator"]).Code);
        Assert.Equal(Roles.Moderador, RoleNow());
    }

    [Fact]
    public void A_weak_password_or_a_taken_name_creates_nothing()
    {
        Assert.Equal(1, Run(["account", "create", _login], "short").Code);
        Assert.False(DatabaseManager.AccountExists(_login));
        Assert.Equal(0, Run(["account", "create", _login]).Code);
        Assert.Equal(1, Run(["account", "create", _login], "another long one").Code);
        Assert.True(DatabaseManager.ValidateAccountCredentials(_login, Password, "", out _, out _));
    }

    [Theory]
    [InlineData("account")]
    [InlineData("account", "role", "somebody", "king")]
    [InlineData("account", "create", "somebody", "--administrator")]
    public void What_is_not_understood_changes_nothing_and_explains_itself(params string[] args)
    {
        var (code, said) = Run(args);
        Assert.Equal(2, code);
        Assert.Contains("Usage:", said);
    }

    private static (int Code, string Said) Run(string[] args, string password = Password)
    {
        using var said = new StringWriter();
        int code = AccountCommands.Run(args, () => password, said);
        return (code, said.ToString());
    }

    private int RoleNow()
    {
        Assert.True(DatabaseManager.ValidateAccountCredentials(_login, Password, "", out var account, out _));
        return account!.Role;
    }
}
