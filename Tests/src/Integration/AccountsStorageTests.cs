namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class AccountsStorageTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Guid workspace = Guid.NewGuid();

    public void Dispose() => temp.Dispose();

    private async Task<Accounts> Opened()
    {
        Accounts accounts = new(new PasswordHasher(1000), Mock.Of<IEventHub>(), TimeProvider.System);
        await accounts.Open(temp.Path, CancellationToken.None);
        return accounts;
    }

    [Fact]
    public async Task AccountsInvitesAndSettingsSurviveARestartWithoutTheirSecrets()
    {
        Accounts accounts = await Opened();
        await accounts.SetSettings(workspace, new AccountSettings { Anonymous = AnonymousAccess.View, SignUp = true }, CancellationToken.None);
        await accounts.CreateInvite(workspace, new InviteSettings { Uses = 3 }, CancellationToken.None);
        string token = await accounts.Join(workspace, "Ada", "ada@example.com", "a secret phrase", null, null, CancellationToken.None);
        string file = temp.Combine("accounts.json");

        string stored = await File.ReadAllTextAsync(file);
        Assert.DoesNotContain("a secret phrase", stored);
        Assert.DoesNotContain(token.Split('.')[2], stored);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }

        Accounts reopened = await Opened();

        Assert.Equal(AnonymousAccess.View, reopened.Settings(workspace).Anonymous);
        Assert.Equal(3, Assert.Single(reopened.Directory(workspace, null).Invites).Uses);
        Assert.Equal("Ada", reopened.Resume(workspace, token)!.Value.Account.Name);
    }

    [Fact]
    public async Task ABrokenFileStopsTheServerRatherThanLosingAccounts()
    {
        await File.WriteAllTextAsync(temp.Combine("accounts.json"), "{");

        await Assert.ThrowsAsync<InvalidDataException>(() => Opened());
    }
}
