namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class RequestHandlerIsolationTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IGuestKeys> guests = new();

    private readonly Mock<IIsolation> isolation = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly IsolatedWorkspace machine = new("arm-test", "/data/isolated/test/work");

    private readonly object owner = new();

    private readonly RequestHandler handler;

    public RequestHandlerIsolationTests()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => workspaces.Object.GetIsolated(workspace.Id) is null ? workspace : workspace with { IsIsolated = true });
        workspaces.Setup(x => x.Sides(It.IsAny<Guid?>())).Returns([]);
        workspaces.Setup(x => x.SetIsolated(workspace.Id, machine, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { IsIsolated = true, Folder = machine.MountFolder });
        isolation.Setup(x => x.Status(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true });
        isolation.Setup(x => x.Make(workspace.Id, workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync(machine);
        Mock<IWorkQueue> queue = new();
        queue.SetupGet(x => x.Waiting).Returns([]);
        Mock<ISwarmService> swarm = new();
        swarm.SetupGet(x => x.Delegations).Returns([]);
        handler = new RequestHandler(workspaces.Object, Mock.Of<IFolderBrowser>(), Mock.Of<IWorkspaceFileBrowser>(), Mock.Of<IGitService>(), Mock.Of<IWorkspaceVersioning>(), Mock.Of<ISavedInputs>(), Mock.Of<IErrorHistory>(), Mock.Of<IWindowGuard>(), Mock.Of<IPromptService>(), Mock.Of<IDiagramService>(), Mock.Of<IScriptRunner>(), Mock.Of<IUsageService>(), new WorkspaceActivity(Mock.Of<IEventHub>()), Mock.Of<IWorkspaceControl>(), Mock.Of<ISpeechService>(), Mock.Of<IPrompterHost>(), Mock.Of<IWorkspaceLoops>(), Mock.Of<IWorkspaceWatcher>(), Mock.Of<IServerUpdater>(), Mock.Of<ILog>(), queue.Object, swarm.Object, Mock.Of<ISideSessions>(), Mock.Of<ISideIntegrations>(), Mock.Of<ISideSessionRepository>(sideRepository => sideRepository.BranchPrefix == "auto-remote/session/"), Mock.Of<IResourceMonitor>(), Mock.Of<IFollowUps>(), Mock.Of<IActivityLog>(), Mock.Of<IAgendaService>(), Mock.Of<IFinishedWork>(), null, guests.Object, null, isolation.Object);
    }

    private Task<RemoteResponse> Send(RemoteCommand command, Action<RemoteRequest>? _ = null, string? name = null, bool? isolated = null, bool? force = null)
        => handler.Handle(new RemoteRequest { Id = 3, Command = command, WorkspaceId = workspace.Id, Name = name, Email = "ada@example.com", Isolated = isolated, Force = force }, owner, CancellationToken.None);

    private void BecomeIsolated() => workspaces.Setup(x => x.GetIsolated(workspace.Id)).Returns(machine);

    [Fact]
    public async Task MakeIsolated_GivesTheNoticeWhenTheServerCannotRunMachines()
    {
        isolation.Setup(x => x.Status(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = false, Notice = "Incus is not installed." });

        RemoteResponse response = await Send(RemoteCommand.MakeIsolated);

        Assert.Equal("Incus is not installed.", response.Error);
        isolation.Verify(x => x.Make(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MakeIsolated_MovesTheWorkspaceIntoItsMachine()
    {
        RemoteResponse response = await Send(RemoteCommand.MakeIsolated);

        Assert.Null(response.Error);
        Assert.True(response.Workspace!.IsIsolated);
        workspaces.Verify(x => x.SetIsolated(workspace.Id, machine, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetIsolation_SaysWhetherGuestKeysCanBeCreated(bool isolated)
    {
        isolation.Setup(x => x.Status(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true, IsIsolated = isolated });

        RemoteResponse response = await Send(RemoteCommand.GetIsolation);

        Assert.Equal(isolated, response.Isolation!.AllowsGuestKeys);
    }

    [Fact]
    public async Task CreateGuestKey_IsRefusedForAWorkspaceThatIsNotIsolatedUnlessTheOwnerOptedOut()
    {
        RemoteResponse response = await Send(RemoteCommand.CreateGuestKey, name: "Ada", force: true);

        Assert.Equal("Guest keys need an isolated workspace. Make the workspace isolated first.", response.Error);
        guests.Verify(x => x.Create(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateGuestKey_CanMakeTheWorkspaceIsolatedFirstAndNeedsNoConfirmationThen()
    {
        GuestKeyInfo info = new() { Id = Guid.NewGuid(), WorkspaceId = workspace.Id, Label = "Ada", CreatedAt = DateTimeOffset.UtcNow };
        guests.Setup(x => x.Create(workspace.Id, "Ada", "ada@example.com", null, null, It.IsAny<CancellationToken>())).ReturnsAsync((info, "ar1.secret"));
        guests.Setup(x => x.List(workspace.Id)).Returns([info]);
        isolation.Setup(x => x.Make(workspace.Id, workspace.Folder, It.IsAny<CancellationToken>())).Callback(BecomeIsolated).ReturnsAsync(machine);

        RemoteResponse response = await Send(RemoteCommand.CreateGuestKey, name: "Ada", isolated: true);

        Assert.Null(response.Error);
        Assert.Equal("ar1.secret", response.GuestKey);
        isolation.Verify(x => x.Make(workspace.Id, workspace.Folder, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateGuestKey_ForAnIsolatedWorkspaceNeedsNoConfirmation()
    {
        BecomeIsolated();
        GuestKeyInfo info = new() { Id = Guid.NewGuid(), WorkspaceId = workspace.Id, Label = "Ada", CreatedAt = DateTimeOffset.UtcNow };
        guests.Setup(x => x.Create(workspace.Id, "Ada", "ada@example.com", null, null, It.IsAny<CancellationToken>())).ReturnsAsync((info, "ar1.secret"));
        guests.Setup(x => x.List(workspace.Id)).Returns([info]);

        RemoteResponse response = await Send(RemoteCommand.CreateGuestKey, name: "Ada");

        Assert.Null(response.Error);
        isolation.Verify(x => x.Make(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateGuestKey_WithTheOwnersOptOutKeepsTheConfirmation()
    {
        await handler.Open(new ServerConfig { Key = "k", DataFolder = Path.Combine(Path.GetTempPath(), "autoremote-" + Guid.NewGuid().ToString("N")), GuestKeysWithoutIsolation = true }, CancellationToken.None).ContinueWith(_ => { });

        RemoteResponse response = await Send(RemoteCommand.CreateGuestKey, name: "Ada");

        Assert.Contains("run commands as the user the server runs as", response.Error);
    }

    [Theory]
    [InlineData(RemoteCommand.CreateSnapshot)]
    [InlineData(RemoteCommand.ResetToSnapshot)]
    [InlineData(RemoteCommand.DeleteSnapshot)]
    [InlineData(RemoteCommand.SetGitCredential)]
    public async Task TheMachineCommands_NeedAnIsolatedWorkspace(RemoteCommand command)
    {
        RemoteResponse response = await Send(command, name: "one");

        Assert.Equal("The workspace is not isolated.", response.Error);
    }

    [Fact]
    public async Task CreateSnapshot_ReturnsTheSnapshotsOfTheMachine()
    {
        BecomeIsolated();
        isolation.Setup(x => x.Status(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true, IsIsolated = true, Snapshots = ["clean"] });

        RemoteResponse response = await Send(RemoteCommand.CreateSnapshot, name: "clean");

        Assert.Equal("clean", Assert.Single(response.Isolation!.Snapshots));
        isolation.Verify(x => x.Snapshot(workspace.Id, "clean", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteWorkspace_RemovesTheMachineAndLeavesTheHostFolder()
    {
        BecomeIsolated();

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 5, Command = RemoteCommand.DeleteWorkspace, WorkspaceId = workspace.Id, DeleteFolder = true }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        isolation.Verify(x => x.Delete(workspace.Id, It.IsAny<CancellationToken>()), Times.Once);
        workspaces.Verify(x => x.Delete(workspace.Id, false, It.IsAny<CancellationToken>()), Times.Once);
    }
}
