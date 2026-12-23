namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class RequestHandlerGuestTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IGuestKeys> guests = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IFinishedWork> finishedWork = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/other" };

    private readonly object owner = new();

    private readonly object guest = new();

    private readonly WorkspaceInfo managed = new() { Id = Guid.NewGuid(), Folder = "/work/managed", Tracking = TrackingMode.Managed, LinkName = "managed" };

    private readonly object manager = new();

    private readonly Guid managerId = Guid.NewGuid();

    private readonly Guid memberId = Guid.NewGuid();

    private readonly Mock<IAccounts> accounts = new();

    private readonly Mock<IChangeBoard> board = new();

    private readonly RequestHandler handler;

    public RequestHandlerGuestTests()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace, other] });
        workspaces.Setup(x => x.Sides(It.IsAny<Guid?>())).Returns([]);
        finishedWork.Setup(x => x.List()).Returns([]);
        Mock<IWorkQueue> queue = new();
        queue.SetupGet(x => x.Waiting).Returns([]);
        handler = new RequestHandler(workspaces.Object, Mock.Of<IFolderBrowser>(), Mock.Of<IWorkspaceFileBrowser>(), Mock.Of<IGitService>(), Mock.Of<IWorkspaceVersioning>(), Mock.Of<ISavedInputs>(), Mock.Of<IErrorHistory>(), Mock.Of<IWindowGuard>(), prompts.Object, Mock.Of<IDiagramService>(), Mock.Of<IScriptRunner>(), Mock.Of<IUsageService>(), new WorkspaceActivity(Mock.Of<IEventHub>()), Mock.Of<IWorkspaceControl>(), Mock.Of<ISpeechService>(), Mock.Of<IPrompterHost>(), Mock.Of<IWorkspaceLoops>(), Mock.Of<IWorkspaceWatcher>(), Mock.Of<IServerUpdater>(), Mock.Of<ILog>(), queue.Object, Mock.Of<ISideSessions>(), Mock.Of<ISideIntegrations>(), Mock.Of<ISideSessionRepository>(sideRepository => sideRepository.BranchPrefix == "auto-remote/session/"), Mock.Of<IResourceMonitor>(), Mock.Of<IFollowUps>(), Mock.Of<IActivityLog>(), Mock.Of<IAgendaService>(), finishedWork.Object, null, guests.Object, board: board.Object, accounts: accounts.Object);
        handler.Admit(guest, new GuestGrant(Guid.NewGuid(), workspace.Id, "Ada", "ada@example.com"));
        workspaces.Setup(x => x.Get(managed.Id, It.IsAny<CancellationToken>())).ReturnsAsync(managed);
        accounts.Setup(x => x.Get(managerId)).Returns(Member(managerId, GuestLevel.Manager));
        accounts.Setup(x => x.Directory(managed.Id, It.IsAny<GuestLevel?>())).Returns(new AccountDirectory { Members = [], Invites = [], Settings = new() });
        accounts.Setup(x => x.Settings(managed.Id)).Returns(new AccountSettings());
        handler.Admit(manager, new GuestGrant(managerId, managed.Id, "Mia", "mia@example.com") { Session = "session" });
    }

    private Account Member(Guid id, GuestLevel level) => new(id, managed.Id, "Mia", "mia@example.com", level, false, false, false);

    private Task<RemoteResponse> Manage(object connection, RemoteRequest request) => handler.Handle(request, connection, CancellationToken.None);

    private Task<RemoteResponse> Send(object connection, RemoteCommand command, Guid? workspaceId = null, Action<RemoteRequest>? _ = null) => handler.Handle(new RemoteRequest { Id = 7, Command = command, WorkspaceId = workspaceId }, connection, CancellationToken.None);

    [Fact]
    public async Task AGuest_ListsOnlyItsWorkspace()
    {
        RemoteResponse response = await Send(guest, RemoteCommand.ListWorkspaces);

        Assert.Equal(workspace.Id, Assert.Single(response.Catalog!.Workspaces).Id);
        Assert.Equal(7, response.Id);
    }

    [Fact]
    public async Task TheOwner_ListsEveryWorkspace()
    {
        RemoteResponse response = await Send(owner, RemoteCommand.ListWorkspaces);

        Assert.Equal(2, response.Catalog!.Workspaces.Count);
    }

    [Theory]
    [InlineData(RemoteCommand.SetWorkspaceSettings)]
    [InlineData(RemoteCommand.GetAiEnvironment)]
    [InlineData(RemoteCommand.DeleteWorkspace)]
    [InlineData(RemoteCommand.CreateGuestKey)]
    [InlineData(RemoteCommand.ListGuestKeys)]
    [InlineData(RemoteCommand.UpdateServer)]
    public async Task AGuest_IsRefusedWhatOnlyTheOwnerMayDoAndNothingRuns(RemoteCommand command)
    {
        RemoteResponse response = await Send(guest, command, workspace.Id);

        Assert.Equal("A guest may not do this.", response.Error);
        guests.Verify(x => x.Create(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()), Times.Never);
        workspaces.Verify(x => x.Delete(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AGuest_IsRefusedAnotherWorkspaceButAllowedItsOwn()
    {
        RemoteResponse refused = await Send(guest, RemoteCommand.GetHistory, other.Id);
        RemoteResponse missing = await Send(guest, RemoteCommand.GetHistory);

        Assert.Equal("You can only reach one workspace.", refused.Error);
        Assert.Equal("You can only reach one workspace.", missing.Error);
        prompts.Verify(x => x.History(other.Id, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ADisconnectedGuestIsAnOwnerAgainOnlyBecauseTheConnectionIsGone()
    {
        handler.Disconnect(guest);

        Assert.Null((await Send(guest, RemoteCommand.ListWorkspaces)).Error);
        Assert.Equal(2, (await Send(guest, RemoteCommand.ListWorkspaces)).Catalog!.Workspaces.Count);
    }

    [Fact]
    public async Task CreateGuestKey_NeedsTheConfirmationAndThenReturnsTheSecretAndTheList()
    {
        await handler.Open(new ServerConfig { Key = "k", DataFolder = Path.Combine(Path.GetTempPath(), "autoremote-" + Guid.NewGuid().ToString("N")), GuestKeysWithoutIsolation = true, PublicAddress = "public.example:443" }, CancellationToken.None).ContinueWith(_ => { });
        GuestKeyInfo info = new() { Id = Guid.NewGuid(), WorkspaceId = workspace.Id, Label = "Ada", CreatedAt = DateTimeOffset.UtcNow };
        guests.Setup(x => x.Create(workspace.Id, "Ada", "ada@example.com", null, It.IsAny<CancellationToken>())).ReturnsAsync((info, "ar1.secret"));
        guests.Setup(x => x.List(workspace.Id)).Returns([info]);

        RemoteResponse unconfirmed = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateGuestKey, WorkspaceId = workspace.Id, Name = "Ada", Email = "ada@example.com" }, owner, CancellationToken.None);
        RemoteResponse confirmed = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.CreateGuestKey, WorkspaceId = workspace.Id, Name = "Ada", Email = "ada@example.com", Force = true }, owner, CancellationToken.None);

        Assert.Contains("run commands as the user the server runs as", unconfirmed.Error);
        Assert.Null(confirmed.Error);
        Assert.Equal("ar1.secret", confirmed.GuestKey);
        Assert.Equal("public.example:443", confirmed.PublicAddress);
        Assert.Equal(info, Assert.Single(confirmed.GuestKeys!));
    }

    [Fact]
    public async Task ListChanges_NamesThePublicAddressToTheOwnerOnly()
    {
        await handler.Open(new ServerConfig { Key = "k", DataFolder = Path.Combine(Path.GetTempPath(), "autoremote-" + Guid.NewGuid().ToString("N")), PublicAddress = "public.example:443" }, CancellationToken.None).ContinueWith(_ => { });

        Assert.Equal("public.example:443", (await Send(owner, RemoteCommand.ListChanges, workspace.Id)).PublicAddress);
        Assert.Null((await Send(guest, RemoteCommand.ListChanges, workspace.Id)).PublicAddress);
    }

    [Fact]
    public async Task CreateGuestKey_NamesNoSideSessionOrMissingWorkspace()
    {
        Guid session = Guid.NewGuid();
        workspaces.Setup(x => x.Get(session, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = session, Folder = "/s" });
        workspaces.Setup(x => x.GetSide(session)).Returns(new StoredSideSession { ParentId = workspace.Id, Name = "side", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files, Root = "/sessions", Folder = "/sessions/s" });

        RemoteResponse side = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateGuestKey, WorkspaceId = session, Name = "Ada", Email = "ada@example.com", Force = true }, owner, CancellationToken.None);

        Assert.Contains("side session", side.Error);
    }

    [Fact]
    public async Task RevokeGuestKey_ReportsAMissingKeyAndReturnsTheListOtherwise()
    {
        Guid known = Guid.NewGuid();
        guests.Setup(x => x.Revoke(workspace.Id, known, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        guests.Setup(x => x.Revoke(workspace.Id, It.Is<Guid>(id => id != known), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        guests.Setup(x => x.List(workspace.Id)).Returns([]);

        RemoteResponse ok = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RevokeGuestKey, WorkspaceId = workspace.Id, KeyId = known }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.RevokeGuestKey, WorkspaceId = workspace.Id, KeyId = Guid.NewGuid() }, owner, CancellationToken.None);
        RemoteResponse unnamed = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.RevokeGuestKey, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Null(ok.Error);
        Assert.Empty(ok.GuestKeys!);
        Assert.Equal("The guest key no longer exists.", missing.Error);
        Assert.Equal("The request needs a key.", unnamed.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ListMembers_NamesTheLinkAndSaysWhoLooks(bool owns)
    {
        RemoteResponse response = await Manage(owns ? owner : manager, new() { Id = 4, Command = RemoteCommand.ListMembers, WorkspaceId = managed.Id });

        Assert.Null(response.Error);
        Assert.NotNull(response.Accounts);
        Assert.Equal("managed", response.LinkName);
        accounts.Verify(x => x.Directory(managed.Id, owns ? null : GuestLevel.Manager));
    }

    [Fact]
    public async Task ListMembers_IsForAWorkspaceTrackedInManagedMode()
        => Assert.Equal("Accounts are for a workspace that is tracked in managed mode.", (await Send(owner, RemoteCommand.ListMembers, workspace.Id)).Error);

    [Theory]
    [InlineData(GuestLevel.Developer, null)]
    [InlineData(GuestLevel.Manager, "Only accounts below your own level are yours to change.")]
    [InlineData(GuestLevel.Admin, "Only accounts below your own level are yours to change.")]
    public async Task AManager_ChangesOnlyAccountsBelowItsLevel(GuestLevel target, string? error)
    {
        accounts.Setup(x => x.Get(memberId)).Returns(Member(memberId, target));

        RemoteResponse response = await Manage(manager, new() { Id = 4, Command = RemoteCommand.SetMemberVerified, WorkspaceId = managed.Id, MemberId = memberId, Enabled = true });

        Assert.Equal(error, response.Error);
        accounts.Verify(x => x.SetVerified(managed.Id, memberId, true, It.IsAny<CancellationToken>()), error is null ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task AnAccountOfAnotherWorkspaceIsNotThere()
    {
        accounts.Setup(x => x.Get(memberId)).Returns(Member(memberId, GuestLevel.Reporter) with { WorkspaceId = Guid.NewGuid() });

        RemoteResponse response = await Manage(owner, new() { Id = 4, Command = RemoteCommand.DeleteMember, WorkspaceId = managed.Id, MemberId = memberId });

        Assert.Equal("The account no longer exists.", response.Error);
        accounts.Verify(x => x.Delete(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true, GuestLevel.Manager, "You can only give levels below your own.")]
    [InlineData(true, GuestLevel.Developer, "Letting others run commands needs an isolated workspace. Make the workspace isolated first.")]
    [InlineData(false, GuestLevel.Admin, "Letting others run commands needs an isolated workspace. Make the workspace isolated first.")]
    public async Task SetMemberLevel_IsLimitedByWhoAsksAndWhatTheWorkspaceIsFitFor(bool asManager, GuestLevel level, string error)
    {
        accounts.Setup(x => x.Get(memberId)).Returns(Member(memberId, GuestLevel.Reporter));

        RemoteResponse response = await Manage(asManager ? manager : owner, new() { Id = 4, Command = RemoteCommand.SetMemberLevel, WorkspaceId = managed.Id, MemberId = memberId, Level = level, Force = true });

        Assert.Equal(error, response.Error);
        accounts.Verify(x => x.SetLevel(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<GuestLevel>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreatePasswordReset_AnswersWithTheSecret()
    {
        accounts.Setup(x => x.Get(memberId)).Returns(Member(memberId, GuestLevel.Reporter));
        accounts.Setup(x => x.CreateReset(managed.Id, memberId, It.IsAny<CancellationToken>())).ReturnsAsync("rt1.secret");

        RemoteResponse response = await Manage(manager, new() { Id = 4, Command = RemoteCommand.CreatePasswordReset, WorkspaceId = managed.Id, MemberId = memberId });

        Assert.Equal("rt1.secret", response.ResetToken);
    }

    [Theory]
    [InlineData(AnonymousAccess.View, true)]
    [InlineData(AnonymousAccess.Disallowed, false)]
    public async Task SetAccountSettings_DropsThoseWithoutAnAccountWhenWhatTheyMayDoChanges(AnonymousAccess anonymous, bool dropped)
    {
        AccountSettings wanted = new() { Anonymous = anonymous, SignUp = true };

        RemoteResponse response = await Manage(owner, new() { Id = 4, Command = RemoteCommand.SetAccountSettings, WorkspaceId = managed.Id, Accounts = wanted });

        Assert.Null(response.Error);
        accounts.Verify(x => x.SetSettings(managed.Id, wanted, It.IsAny<CancellationToken>()));
        board.Verify(x => x.DropAnonymous(managed.Id), dropped ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task AnAccount_ChangesItsOwnProfileAndSignsOut()
    {
        RemoteResponse updated = await Manage(manager, new() { Id = 4, Command = RemoteCommand.UpdateProfile, WorkspaceId = managed.Id, Name = "Mia P", Email = "mia@example.com" });
        RemoteResponse left = await Manage(manager, new() { Id = 5, Command = RemoteCommand.SignOut, WorkspaceId = managed.Id });

        Assert.Null(updated.Error);
        Assert.Null(left.Error);
        accounts.Verify(x => x.Update(managed.Id, managerId, "Mia P", "mia@example.com", null, null, "session", It.IsAny<CancellationToken>()));
        accounts.Verify(x => x.SignOut(managerId, "session", It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task CreateGuestKey_IsRefusedForAWorkspaceTrackedInManagedMode()
    {
        RemoteResponse response = await Manage(owner, new() { Id = 4, Command = RemoteCommand.CreateGuestKey, WorkspaceId = managed.Id, Name = "Ada", Email = "ada@example.com", Force = true });

        Assert.Equal("A workspace tracked in managed mode takes accounts instead of guest keys.", response.Error);
    }

    [Fact]
    public async Task ListGuestKeys_ListsTheKeysOfTheWorkspace()
    {
        GuestKeyInfo info = new() { Id = Guid.NewGuid(), WorkspaceId = workspace.Id, Label = "Ada", CreatedAt = DateTimeOffset.UtcNow };
        guests.Setup(x => x.List(workspace.Id)).Returns([info]);

        RemoteResponse response = await Send(owner, RemoteCommand.ListGuestKeys, workspace.Id);

        Assert.Equal(info, Assert.Single(response.GuestKeys!));
    }
}
