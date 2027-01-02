namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ProviderAccountsTests : IAsyncDisposable
{
    private readonly Mock<IPrompterHost> host = new();

    private readonly Mock<IPrompter> prompter = new();

    private readonly Mock<IPromptAccounts> accounts = new();

    private readonly Mock<IPromptTools> tools = new();

    private readonly ProviderAccounts providers;

    private AiEnvironment environment = new();

    public ProviderAccountsTests()
    {
        prompter.Setup(x => x.Accounts).Returns(accounts.Object);
        prompter.Setup(x => x.Tools).Returns(tools.Object);
        prompter.Setup(x => x.GetStatus(It.IsAny<PromptSetup>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PromptToolStatus { IsInstalled = true, Version = new(1, 2, 3), IsSignedIn = true, Account = new PromptAccount { Name = "someone", Plan = "Pro" } });
        host.Setup(x => x.Prompter).Returns(prompter.Object);
        host.Setup(x => x.Get()).Returns(() => environment);
        host.Setup(x => x.Setup(It.IsAny<AiService>(), It.IsAny<string?>())).Returns(new ClaudeSetup());
        host.Setup(x => x.AccountSetup(It.IsAny<AiService>(), It.IsAny<string>())).Returns(new ClaudeSetup { Account = "named" });
        host.Setup(x => x.Change(It.IsAny<Func<AiEnvironment, AiEnvironment>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<AiEnvironment, AiEnvironment> change, CancellationToken _) => Task.FromResult(environment = change(environment)));
        providers = new ProviderAccounts(host.Object, Mock.Of<ILog>());
    }

    public ValueTask DisposeAsync() => providers.DisposeAsync();

    [Fact]
    public async Task Status_TellsTheToolAndWhoIsSignedIn()
    {
        ProviderStatus status = await providers.Status(AiService.ClaudeCode, string.Empty, CancellationToken.None);

        Assert.True(status.IsInstalled);
        Assert.Equal("1.2.3", status.Version);
        Assert.True(status.IsSignedIn);
        Assert.Equal("someone", status.SignedInAs);
        Assert.Equal("Pro", status.Plan);
        Assert.Null(status.SignIn);
    }

    [Fact]
    public async Task Status_OfARemovedAccount_IsRefused()
        => await Assert.ThrowsAsync<RequestException>(() => providers.Status(AiService.ClaudeCode, "gone", CancellationToken.None));

    [Fact]
    public async Task SignIn_ShowsThePageAndGivesTheWaitingSignInAgain()
    {
        Mock<IPromptSignIn> flow = Flow();

        ProviderStatus first = await providers.SignIn(AiService.ClaudeCode, string.Empty, CancellationToken.None);
        await providers.SignIn(AiService.ClaudeCode, string.Empty, CancellationToken.None);
        await providers.Enter(AiService.ClaudeCode, string.Empty, " abc ", CancellationToken.None);

        Assert.Equal("https://example.com/sign-in", first.SignIn!.Address);
        Assert.Equal(SignInState.Waiting, first.SignIn.State);
        Assert.True(first.SignIn.NeedsCode);
        accounts.Verify(x => x.SignIn(It.IsAny<PromptSetup>(), true, null, It.IsAny<CancellationToken>()), Times.Once);
        flow.Verify(x => x.Enter("abc", It.IsAny<CancellationToken>()), Times.Once);

        ProviderStatus canceled = await providers.Cancel(AiService.ClaudeCode, string.Empty, CancellationToken.None);

        Assert.Null(canceled.SignIn);
        flow.Verify(x => x.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task SignIn_OfANamedAccount_LeavesTheComputersSignInAlone()
    {
        environment = new() { Accounts = [new ProviderAccount { Service = AiService.ClaudeCode, Id = "work", Name = "Work" }] };
        Flow();

        await providers.SignIn(AiService.ClaudeCode, "work", CancellationToken.None);
        await providers.SignOut(AiService.ClaudeCode, "work", CancellationToken.None);

        accounts.Verify(x => x.SignIn(It.IsAny<PromptSetup>(), false, null, It.IsAny<CancellationToken>()), Times.Once);
        accounts.Verify(x => x.SignOut(It.IsAny<PromptSetup>(), false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Enter_WithNoSignInUnderWay_IsRefused()
        => await Assert.ThrowsAsync<RequestException>(() => providers.Enter(AiService.ClaudeCode, string.Empty, "abc", CancellationToken.None));

    [Fact]
    public async Task LocalModels_HaveNoAccounts()
    {
        await Assert.ThrowsAsync<RequestException>(() => providers.SignIn(AiService.Local, string.Empty, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => providers.Add(AiService.Local, "Work", CancellationToken.None));
    }

    [Fact]
    public async Task Add_KeepsTheAccountAndRefusesATakenName()
    {
        AiEnvironment added = await providers.Add(AiService.Codex, " Work ", CancellationToken.None);

        ProviderAccount account = Assert.Single(added.Accounts);
        Assert.Equal("Work", account.Name);
        Assert.NotEmpty(account.Id);
        await Assert.ThrowsAsync<RequestException>(() => providers.Add(AiService.Codex, "work", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => providers.Add(AiService.Codex, " ", CancellationToken.None));
    }

    [Fact]
    public async Task Remove_ForgetsTheSignInAndDropsTheAccount()
    {
        environment = new() { Accounts = [new ProviderAccount { Service = AiService.ClaudeCode, Id = "work", Name = "Work" }] };

        AiEnvironment removed = await providers.Remove(AiService.ClaudeCode, "work", CancellationToken.None);

        Assert.Empty(removed.Accounts);
        accounts.Verify(x => x.Forget(It.IsAny<PromptSetup>(), It.IsAny<CancellationToken>()), Times.Once);
        await Assert.ThrowsAsync<RequestException>(() => providers.Remove(AiService.ClaudeCode, string.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task Install_UsesTheInstalledToolFromThenOn()
    {
        tools.Setup(x => x.Install(PromptProvider.Copilot, null, It.IsAny<CancellationToken>())).ReturnsAsync("/tools/copilot");

        await providers.Install(AiService.Copilot, CancellationToken.None);

        Assert.Equal("/tools/copilot", environment.CopilotCommand);
    }

    [Fact]
    public async Task Connectors_AreListedAndChosen()
    {
        accounts.Setup(x => x.ListConnectors(It.IsAny<PromptSetup>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PromptConnector { Id = "1", Name = "Mail", IsUsable = true }]);

        ProviderStatus listed = await providers.Connectors(AiService.ClaudeCode, string.Empty, CancellationToken.None);
        AiEnvironment chosen = await providers.SetConnectors(AiService.ClaudeCode, string.Empty, ["Mail", "Mail"], CancellationToken.None);

        Assert.Equal("Mail", Assert.Single(listed.Connectors!).Name);
        Assert.Equal(["Mail"], Assert.Single(chosen.Accounts).Connectors);
        await Assert.ThrowsAsync<RequestException>(() => providers.Connectors(AiService.Copilot, string.Empty, CancellationToken.None));
    }

    private Mock<IPromptSignIn> Flow()
    {
        Mock<IPromptSignIn> flow = new();
        flow.Setup(x => x.Address).Returns(new Uri("https://example.com/sign-in"));
        flow.Setup(x => x.NeedsCode).Returns(true);
        flow.Setup(x => x.State).Returns(PromptSignInState.Waiting);
        flow.Setup(x => x.Completion).Returns(new TaskCompletionSource<PromptAccount>().Task);
        accounts.Setup(x => x.SignIn(It.IsAny<PromptSetup>(), It.IsAny<bool>(), null, It.IsAny<CancellationToken>())).ReturnsAsync(flow.Object);
        return flow;
    }
}
