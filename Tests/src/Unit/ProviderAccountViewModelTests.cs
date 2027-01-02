namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ProviderAccountViewModelTests : IDisposable
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly List<RemoteCommand> asked = [];

    private readonly ProviderAccountViewModel model;

    private ProviderStatus status = new() { Service = AiService.ClaudeCode, IsInstalled = true, IsSignedIn = false };

    private int settingsRounds;

    public ProviderAccountViewModelTests()
    {
        connection.Setup(x => x.Provider(It.IsAny<RemoteCommand>(), AiService.ClaudeCode, It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RemoteCommand command, AiService _, string _, string? _, CancellationToken _) =>
            {
                asked.Add(command);
                return status;
            });
        model = new ProviderAccountViewModel(connection.Object, AiService.ClaudeCode, async action =>
        {
            settingsRounds++;
            await action();
        }, TimeSpan.FromMilliseconds(1));
    }

    public void Dispose() => model.Dispose();

    [Fact]
    public async Task Load_OffersWhatTheStatusAllows()
    {
        await model.Load();

        Assert.Equal("Not signed in", model.SignedIn);
        Assert.True(model.ShowSignIn);
        Assert.False(model.ShowSignOut);
        Assert.False(model.ShowInstall);

        status = status with { IsSignedIn = true, SignedInAs = "someone", Plan = "Pro" };
        await model.Load();

        Assert.Equal("Signed in as someone (Pro)", model.SignedIn);
        Assert.False(model.ShowSignIn);
        Assert.True(model.ShowSignOut);
    }

    [Fact]
    public async Task ASignInUnderWay_IsFollowedUntilItEnds()
    {
        status = status with { SignIn = new SignInStep { Address = "https://example.com", NeedsCode = true, State = SignInState.Waiting } };
        int reads = 0;
        connection.Setup(x => x.Provider(RemoteCommand.GetProviderStatus, AiService.ClaudeCode, It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++reads < 3 ? status : status with { IsSignedIn = true, SignIn = status.SignIn! with { State = SignInState.Completed } });

        model.SignInCommand.Execute(null);

        for (int attempt = 0; attempt < 500 && model.IsSigningIn; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(model.IsSigningIn);
        Assert.True(model.ShowSignOut);
    }

    [Fact]
    public async Task SignOut_IsAskedFirst()
    {
        status = status with { IsSignedIn = true };
        await model.Load();

        model.SignOutCommand.Execute(null);

        Assert.True(model.IsConfirming);
        Assert.Equal("Sign Out", model.ConfirmText);
        Assert.DoesNotContain(RemoteCommand.SignOut, asked);

        model.ConfirmCommand.Execute(null);

        Assert.False(model.IsConfirming);
        Assert.Contains(RemoteCommand.SignOut, asked);
    }

    [Fact]
    public async Task Install_IsAskedFirstAndKeepsThePendingSettings()
    {
        status = status with { IsInstalled = false };
        await model.Load();

        Assert.True(model.ShowInstall);

        model.InstallCommand.Execute(null);
        model.ConfirmCommand.Execute(null);

        Assert.Equal(1, settingsRounds);
        Assert.Contains(RemoteCommand.InstallTool, asked);
    }

    [Fact]
    public async Task AnAddedAccount_IsChosenAndSignedIn()
    {
        connection.Setup(x => x.Accounts(RemoteCommand.AddAccount, AiService.ClaudeCode, string.Empty, "Work", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiEnvironment { Accounts = [new ProviderAccount { Service = AiService.ClaudeCode, Id = "work", Name = "Work" }] });

        model.BeginAddCommand.Execute(null);
        model.AddCommand.Execute(null);

        Assert.Equal("Enter a name.", model.Error);

        model.AccountName = " Work ";
        model.AddCommand.Execute(null);

        Assert.Equal("work", model.SelectedAccount!.Value);
        Assert.False(model.IsAdding);
        Assert.True(model.ShowRemove);
        Assert.Contains(RemoteCommand.SignIn, asked);
    }

    [Fact]
    public async Task LinkedServices_AreShownAndChosen()
    {
        status = status with { IsSignedIn = true };
        await model.Load();
        IReadOnlyList<string>? sent = null;
        connection.Setup(x => x.Provider(RemoteCommand.ListConnectors, AiService.ClaudeCode, string.Empty, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(status with { Connectors = [new AccountConnector { Name = "Mail", IsUsable = true }] });
        connection.Setup(x => x.Accounts(RemoteCommand.SetConnectors, AiService.ClaudeCode, string.Empty, null, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RemoteCommand _, AiService _, string _, string? _, IReadOnlyList<string>? names, CancellationToken _) =>
            {
                sent = names;
                return new AiEnvironment();
            });

        model.LinkedCommand.Execute(null);
        Assert.Single(model.Linked).IsChosen = true;

        Assert.Equal(["Mail"], sent!);

        status = status with { IsSignedIn = false };
        await model.Load();

        Assert.Empty(model.Linked);
    }
}
