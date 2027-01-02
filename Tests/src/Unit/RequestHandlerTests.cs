namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class RequestHandlerTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IFolderBrowser> folders = new();

    private readonly Mock<IWorkspaceFileBrowser> files = new();

    private readonly Mock<IGitService> git = new();

    private readonly Mock<IWorkspaceVersioning> versioning = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<ISavedInputs> savedInputs = new();

    private readonly Mock<IErrorHistory> errors = new();

    private readonly Mock<IWindowGuard> guard = new();

    private readonly Mock<IDiagramService> diagrams = new();

    private readonly Mock<IScriptRunner> scripts = new();

    private readonly Mock<IUsageService> usage = new();

    private readonly Mock<IEventHub> events = new();

    private readonly Mock<IWorkspaceWatcher> watcher = new();

    private readonly WorkspaceActivity activity;

    private readonly Mock<IWorkspaceControl> control = new();

    private readonly Mock<ISpeechService> speech = new();

    private readonly Mock<IPrompterHost> host = new();

    private readonly Mock<IWorkspaceLoops> loops = new();

    private readonly Mock<IServerUpdater> updater = new();

    private readonly Mock<ILog> log = new();

    private readonly Mock<ISideSessions> sideSessions = new();

    private readonly Mock<ISideIntegrations> integrations = new();

    private readonly Mock<ISideSessionRepository> sideRepository = new();

    private readonly Mock<IResourceMonitor> resources = new();

    private readonly Mock<IFollowUps> followUps = new();

    private readonly Mock<IActivityLog> journal = new();

    private readonly Mock<IAgendaService> agenda = new();

    private readonly Mock<IFinishedWork> finishedWork = new();

    private readonly Mock<IProviderAccounts> providers = new();

    private readonly object owner = new();

    private readonly RequestHandler handler;

    private readonly Mock<IUpdatePause> updates = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    public RequestHandlerTests()
    {
        git.Setup(x => x.Commit(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        activity = new WorkspaceActivity(events.Object);
        sideRepository.SetupGet(x => x.BranchPrefix).Returns("auto-remote/session/");
        workspaces.Setup(x => x.Sides(It.IsAny<Guid?>())).Returns([]);
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        versioning.Setup(x => x.Perform(It.IsAny<WorkspaceInfo>(), It.IsAny<bool>(), It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>(), It.IsAny<bool>())).Returns((WorkspaceInfo _, bool _, Func<CancellationToken, Task> action, CancellationToken cancellation, bool _) => action(cancellation));
        finishedWork.Setup(x => x.List()).Returns([]);
        handler = new RequestHandler(workspaces.Object, folders.Object, files.Object, git.Object, versioning.Object, savedInputs.Object, errors.Object, guard.Object, prompts.Object, diagrams.Object, scripts.Object, usage.Object, activity, control.Object, speech.Object, host.Object, loops.Object, watcher.Object, updater.Object, log.Object, sideSessions.Object, integrations.Object, sideRepository.Object, resources.Object, followUps.Object, journal.Object, agenda.Object, finishedWork.Object, updates.Object, providers: providers.Object);
    }

    [Fact]
    public async Task GetResources_AnswersWithWhatTheMonitorReads()
    {
        ResourceReport report = new() { Supported = true };
        resources.Setup(x => x.Read(It.IsAny<CancellationToken>())).ReturnsAsync(report);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 7, Command = RemoteCommand.GetResources }, this, CancellationToken.None);

        Assert.Same(report, response.Resources);
        Assert.Equal(7, response.Id);
    }

    [Theory]
    [InlineData(RemoteCommand.Prompt)]
    [InlineData(RemoteCommand.GitCommit)]
    [InlineData(RemoteCommand.IntegrateSideSession)]
    public async Task WhileAnUpdateWaitsForTheWorkToPause_NothingThatStartsWorkIsTaken(RemoteCommand command)
    {
        updates.SetupGet(x => x.IsHolding).Returns(true);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspace.Id, Text = "go" }, owner, CancellationToken.None);

        Assert.Equal("The server is updating.", response.Error);
    }

    [Fact]
    public async Task Open_ConfiguresPromptsAndOpensWorkspaces()
    {
        ServerConfig config = new() { Port = 1, Key = "k", DataFolder = "d" };

        await handler.Open(config, CancellationToken.None);

        host.Verify(x => x.Configure(config, CancellationToken.None), Times.Once);
        prompts.Verify(x => x.Configure(CancellationToken.None), Times.Once);
        speech.Verify(x => x.Configure(config), Times.Once);
        scripts.Verify(x => x.Configure(config, CancellationToken.None), Times.Once);
        folders.Verify(x => x.Configure(config.DefaultFolder), Times.Once);
        workspaces.Verify(x => x.Open(Path.Combine("d", "workspaces.json"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ListWorkspaces_ReturnsWorkspacesWithRequestId()
    {
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 7, Command = RemoteCommand.ListWorkspaces }, owner, CancellationToken.None);

        Assert.Equal(7, response.Id);
        Assert.Equal([workspace], response.Catalog?.Workspaces);
    }

    [Fact]
    public async Task Handle_CreateWorkspace_UsesPath()
    {
        workspaces.Setup(x => x.Create("/work/app", AiService.ClaudeCode, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateWorkspace, Path = "/work/app" }, owner, CancellationToken.None);

        Assert.Equal(workspace, response.Workspace);
    }

    [Fact]
    public async Task Handle_MissingArgument_ReportsError()
    {
        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateWorkspace }, owner, CancellationToken.None);

        Assert.Equal(1, response.Id);
        Assert.NotNull(response.Error);
    }

    [Fact]
    public async Task Handle_ManagerFailure_BecomesErrorResponse()
    {
        workspaces.Setup(x => x.Create(It.IsAny<string>(), It.IsAny<AiService>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("taken"));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateWorkspace, Path = "/x" }, owner, CancellationToken.None);

        Assert.Equal("taken", response.Error);
    }

    [Theory]
    [InlineData(RemoteCommand.RenameWorkspace)]
    [InlineData(RemoteCommand.MoveWorkspaceToFolder)]
    [InlineData(RemoteCommand.DeleteWorkspace)]
    public async Task Handle_RenameMoveOrDeleteWhileNotReady_IsRefused(RemoteCommand command)
    {
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspace.Id, Name = "n" }, owner, CancellationToken.None);

        Assert.NotNull(response.Error);
        workspaces.Verify(x => x.Delete(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        workspaces.Verify(x => x.Rename(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        workspaces.Verify(x => x.MoveToFolder(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_MoveWorkspaceToFolder_ClosesTheSessionStopsWatchingAndMovesTheWorkspaceToThePath()
    {
        WorkspaceInfo moved = workspace with { Folder = "/archive/app" };
        workspaces.Setup(x => x.MoveToFolder(workspace.Id, "/archive", It.IsAny<CancellationToken>())).ReturnsAsync(moved);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.MoveWorkspaceToFolder, WorkspaceId = workspace.Id, Path = "/archive" }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.MoveWorkspaceToFolder, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Equal(moved, response.Workspace);
        Assert.Contains("needs a path", missing.Error);
        prompts.Verify(x => x.Reopen(workspace.Id), Times.AtLeastOnce);
        watcher.Verify(x => x.Forget(workspace.Id), Times.AtLeastOnce);
    }

    [Fact]
    public async Task Handle_MoveWorkspaceToFolder_ReportsWhyTheWorkspaceCannotMove()
    {
        workspaces.Setup(x => x.MoveToFolder(workspace.Id, "/archive", It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("'app' already exists in '/archive'."));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.MoveWorkspaceToFolder, WorkspaceId = workspace.Id, Path = "/archive" }, owner, CancellationToken.None);

        Assert.Contains("already exists", response.Error);
    }

    [Fact]
    public async Task Handle_DeleteWorkspace_PassesFolderChoiceAndForgetsTheAiSession()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.DeleteWorkspace, WorkspaceId = workspace.Id, DeleteFolder = false }, owner, CancellationToken.None);
        await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.DeleteWorkspace, WorkspaceId = workspace.Id, DeleteFolder = true }, owner, CancellationToken.None);

        workspaces.Verify(x => x.Delete(workspace.Id, false, It.IsAny<CancellationToken>()), Times.Once);
        workspaces.Verify(x => x.Delete(workspace.Id, true, It.IsAny<CancellationToken>()), Times.Once);
        prompts.Verify(x => x.Forget(workspace), Times.Exactly(2));
    }

    [Fact]
    public async Task Handle_DeleteWorkspace_KeepsTheAiSessionWhenTheDeleteIsRefused()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        workspaces.Setup(x => x.Delete(workspace.Id, true, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("in use"));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.DeleteWorkspace, WorkspaceId = workspace.Id, DeleteFolder = true }, owner, CancellationToken.None);

        Assert.Equal("in use", response.Error);
        prompts.Verify(x => x.Forget(It.IsAny<WorkspaceInfo>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ListFiles_DefaultsToWorkspaceRoot()
    {
        WorkspaceFiles listing = new() { Path = string.Empty, Entries = [] };
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        files.Setup(x => x.List(workspace, string.Empty, false, It.IsAny<CancellationToken>())).ReturnsAsync(listing);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListFiles, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Equal(listing, response.Files);
    }

    [Fact]
    public async Task Handle_UploadAttachment_AnswersTheStoredPath()
    {
        prompts.Setup(x => x.Attach(workspace.Id, "a.txt", "AQ==", It.IsAny<CancellationToken>())).ReturnsAsync("/srv/a.txt");

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.UploadAttachment, WorkspaceId = workspace.Id, Name = "a.txt", Data = "AQ==" }, owner, CancellationToken.None);

        Assert.Equal("/srv/a.txt", response.AttachmentPath);
    }

    [Fact]
    public async Task Handle_UpdateServer_UpdatesTheServerAndAnswers()
    {
        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 5, Command = RemoteCommand.UpdateServer }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        Assert.Equal(5, response.Id);
        updater.Verify(x => x.Update(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(typeof(RequestException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Handle_UpdateServer_ReportsWhyTheUpdateFailed(Type failure)
    {
        updater.Setup(x => x.Update(It.IsAny<CancellationToken>())).ThrowsAsync((Exception)Activator.CreateInstance(failure, "no way")!);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 6, Command = RemoteCommand.UpdateServer }, owner, CancellationToken.None);

        Assert.Equal("no way", response.Error);
    }

    [Fact]
    public async Task Handle_CreateWorkspace_FilesItInTheGivenGroup()
    {
        Guid group = Guid.NewGuid();
        workspaces.Setup(x => x.Create("/work/app", AiService.ClaudeCode, null, group, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { GroupId = group });
        host.SetupGet(x => x.DefaultService).Returns(AiService.ClaudeCode);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateWorkspace, Path = "/work/app", GroupId = group }, owner, CancellationToken.None);

        Assert.Equal(group, response.Workspace?.GroupId);
    }

    [Fact]
    public async Task Handle_SetAiEnvironment_AnswersWhatIsKeptAndGivesTheLoopsTheirSavedPromptsAgain()
    {
        host.Setup(x => x.Set(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { StatusMinutes = 9 });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.SetAiEnvironment, AiEnvironment = new AiEnvironment { StatusMinutes = 9 } }, owner, CancellationToken.None);

        Assert.Equal(9, response.AiEnvironment?.StatusMinutes);
        loops.Verify(x => x.FollowSavedPrompts(), Times.Once);
    }

    [Fact]
    public async Task Handle_TranscribeSavedInput_HandsTheRecordingToTheSavedInputsAndAnswersTheListWithTheEntryBeingConverted()
    {
        Guid workspace = Guid.NewGuid();
        SavedInput entry = new() { Id = Guid.NewGuid(), Text = string.Empty, Time = DateTimeOffset.UtcNow, IsConverting = true };
        savedInputs.Setup(x => x.Transcribe(workspace, "AQ==", It.IsAny<CancellationToken>())).ReturnsAsync([entry]);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.TranscribeSavedInput, WorkspaceId = workspace, Data = "AQ==" }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.TranscribeSavedInput, WorkspaceId = workspace }, owner, CancellationToken.None);

        Assert.Equal([entry], response.SavedInputs);
        Assert.NotNull(missing.Error);
    }

    [Fact]
    public async Task Handle_DiscardSavedInput_RemovesTheEntryAndNeedsTheOneToRemove()
    {
        Guid workspace = Guid.NewGuid();
        Guid input = Guid.NewGuid();
        savedInputs.Setup(x => x.Discard(workspace, input, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.DiscardSavedInput, WorkspaceId = workspace, InputId = input }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.DiscardSavedInput, WorkspaceId = workspace }, owner, CancellationToken.None);

        Assert.Empty(response.SavedInputs!);
        Assert.Contains("needs a saved input", missing.Error);
    }

    [Fact]
    public async Task Handle_Prompt_AnswersAtOnceAfterHandingTheTextOver()
    {
        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "go" }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        prompts.Verify(x => x.Prompt(workspace.Id, "go", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_GetQueuedWork_AnswersThePlaceOfTheWorkInTheLineForTheLocalAi()
    {
        prompts.Setup(x => x.Waiting(workspace.Id)).Returns(new QueueStatus { Position = 2 });
        RemoteRequest request = new() { Id = 1, Command = RemoteCommand.GetQueuedWork, WorkspaceId = workspace.Id };

        RemoteResponse waiting = await handler.Handle(request, owner, CancellationToken.None);
        prompts.Setup(x => x.Waiting(workspace.Id)).Returns((QueueStatus?)null);
        RemoteResponse running = await handler.Handle(request, owner, CancellationToken.None);

        Assert.Equal(new QueueStatus { Position = 2 }, waiting.Queue);
        Assert.Equal((null, null), (running.Error, running.Queue));
    }

    private LimitPause Pause() => new() { Window = "5h", PercentUsed = 96, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow.AddMinutes(15) };

    [Fact]
    public async Task Handle_Prompt_IsRefusedWithTheWindowWhileAUsageWindowIsAtTheMaximumUntilTheUserConfirms()
    {
        LimitPause over = Pause();
        guard.Setup(x => x.Over(workspace.Id, workspace.Service, "go", It.IsAny<CancellationToken>())).ReturnsAsync(over);

        RemoteResponse refused = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "go" }, owner, CancellationToken.None);

        Assert.Equal(over, refused.OverLimit);
        Assert.Contains("5h usage window is at 96%", refused.Error);
        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        guard.Verify(x => x.Exempt(It.IsAny<Guid>()), Times.Never);

        RemoteResponse confirmed = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "go", IgnoreLimit = true }, owner, CancellationToken.None);

        Assert.Null(confirmed.Error);
        guard.Verify(x => x.Exempt(workspace.Id), Times.Once);
        prompts.Verify(x => x.Prompt(workspace.Id, "go", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_Prompt_TakesBackTheExemptionWhenAConfirmedPromptCannotBeSent()
    {
        prompts.Setup(x => x.Prompt(workspace.Id, "go", It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The workspace is stopping."));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "go", IgnoreLimit = true }, owner, CancellationToken.None);

        Assert.Equal("The workspace is stopping.", response.Error);
        guard.Verify(x => x.Unexempt(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Handle_CancelLimitPause_EndsThePauseWithoutAResumeAndKeepsTheLoop()
    {
        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CancelLimitPause, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        guard.Verify(x => x.Cancel(workspace.Id), Times.Once);
        loops.Verify(x => x.Cancel(workspace.Id), Times.Never);
    }

    [Fact]
    public async Task Handle_ContinueLimitPause_LetsTheWorkspaceGoOnAndSaysWhyItCannot()
    {
        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ContinueLimitPause, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        guard.Setup(x => x.Continue(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The 5h usage window is used up."));
        RemoteResponse refused = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.ContinueLimitPause, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        Assert.Equal("The 5h usage window is used up.", refused.Error);
        guard.Verify(x => x.Continue(workspace.Id, It.IsAny<CancellationToken>()), Times.Exactly(2));
        followUps.Verify(x => x.Abandon(It.IsAny<Guid>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(WorkspaceState.Working)]
    [InlineData(WorkspaceState.Managing)]
    public async Task Handle_UpdateLoop_ChangesTheLoopWhateverTheWorkspaceDoes(WorkspaceState? state)
    {
        if (state is { } busy)
        {
            activity.TryEnter(workspace.Id, busy);
        }

        LoopSettings changed = new() { Prompt = "new" };
        DateTimeOffset shown = DateTimeOffset.UtcNow;

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.UpdateLoop, WorkspaceId = workspace.Id, Loop = changed, LoopStartedAt = shown }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        loops.Verify(x => x.Update(workspace.Id, changed, shown, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_UpdateLoop_NeedsALoopAndSaysWhyItWasRefused()
    {
        loops.Setup(x => x.Update(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("No loop runs in this workspace."));

        RemoteResponse bare = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.UpdateLoop, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse refused = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.UpdateLoop, WorkspaceId = workspace.Id, Loop = new LoopSettings { Prompt = "x" } }, owner, CancellationToken.None);

        Assert.Equal(("The request needs a loop.", "No loop runs in this workspace."), (bare.Error, refused.Error));
    }

    [Fact]
    public async Task Handle_RenderDiagram_AnswersTheSvgTheServiceDrew()
    {
        diagrams.Setup(x => x.Render("graph TD\n A --> B", It.IsAny<CancellationToken>())).ReturnsAsync("<svg/>");

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RenderDiagram, Text = "graph TD\n A --> B" }, owner, CancellationToken.None);

        Assert.Equal("<svg/>", response.Diagram);
    }

    [Fact]
    public async Task Handle_RenderDiagram_ReportsWhyADiagramCannotBeDrawnAndNeedsItsText()
    {
        diagrams.Setup(x => x.Render("nonsense", It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The diagram cannot be drawn: nonsense"));

        RemoteResponse refused = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RenderDiagram, Text = "nonsense" }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.RenderDiagram }, owner, CancellationToken.None);

        Assert.Equal("The diagram cannot be drawn: nonsense", refused.Error);
        Assert.NotNull(missing.Error);
    }

    [Fact]
    public async Task Handle_GetHistory_PassesTheChunkBounds()
    {
        ChatHistory chunk = new() { Messages = [], Older = "4:0", Working = true };
        prompts.Setup(x => x.History(workspace.Id, "9:2", 5, null, It.IsAny<CancellationToken>())).ReturnsAsync(chunk);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetHistory, WorkspaceId = workspace.Id, Before = "9:2", Limit = 5 }, owner, CancellationToken.None);

        Assert.Equal(chunk, response.History);
    }

    [Fact]
    public async Task Handle_GetHistory_TellsWhetherTheWorkspaceIsPausedBecauseOfAUsageWindow()
    {
        LimitPause pause = new() { Window = "5h", PercentUsed = 96, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow.AddMinutes(15) };
        prompts.Setup(x => x.History(workspace.Id, null, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        guard.Setup(x => x.Get(workspace.Id)).Returns(pause);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetHistory, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Equal(pause, response.History?.LimitPause);
    }

    [Fact]
    public async Task Handle_WatchWorkspace_JoinsTheWatchOfTheOpenWorkspaceAndLeavesTheOneBeforeOnlyAfterwards()
    {
        Mock<IDisposable> first = new();
        Mock<IDisposable> second = new();
        WorkspaceInfo other = workspace with { Id = Guid.NewGuid(), Folder = "/work/other" };
        List<string> order = [];
        first.Setup(x => x.Dispose()).Callback(() => order.Add("leave first"));
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        workspaces.Setup(x => x.Get(other.Id, It.IsAny<CancellationToken>())).ReturnsAsync(other);
        watcher.Setup(x => x.Watch(workspace)).Returns(first.Object);
        watcher.Setup(x => x.Watch(other)).Returns(() =>
        {
            order.Add("join second");
            return second.Object;
        });

        await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.WatchWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.WatchWorkspace, WorkspaceId = other.Id }, owner, CancellationToken.None);

        Assert.Equal(["join second", "leave first"], order);
        handler.Disconnect(owner);
        second.Verify(x => x.Dispose(), Times.Once);
        first.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public async Task Handle_WatchWorkspace_RefusesAnUnknownWorkspace()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("No such workspace."));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.WatchWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Equal("No such workspace.", response.Error);
        watcher.Verify(x => x.Watch(It.IsAny<WorkspaceInfo>()), Times.Never);
    }

    [Fact]
    public async Task Handle_GetUsage_AnswersWithTheUsageOfTheService()
    {
        UsageStatus status = new() { Service = AiService.Codex, Windows = [new UsagePeriod { Name = "Session", PercentUsed = 12, WindowMinutes = 300 }] };
        usage.Setup(x => x.Get(AiService.Codex, It.IsAny<CancellationToken>())).ReturnsAsync(status);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GetUsage, Service = AiService.Codex }, owner, CancellationToken.None);

        Assert.Equal(status, response.Usage);
        Assert.Equal(3, response.Id);
    }

    [Fact]
    public async Task Handle_GetUsage_NeedsAService()
    {
        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GetUsage }, owner, CancellationToken.None);

        Assert.Equal("The request needs a service.", response.Error);
    }

    [Fact]
    public async Task Handle_StartLoop_PassesTheSettingsOnWhileTheAiCanTakeInput()
    {
        LoopSettings settings = new() { Prompt = "check", Condition = LoopCondition.Runs, Runs = 3, IntervalSeconds = 60 };

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.StartLoop, WorkspaceId = workspace.Id, Loop = settings }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.StartLoop, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);
        RemoteResponse busy = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.StartLoop, WorkspaceId = workspace.Id, Loop = settings }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        Assert.Contains("needs a loop", missing.Error);
        Assert.NotNull(busy.Error);
        loops.Verify(x => x.Start(workspace.Id, settings, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_CancelLoopAndGetLoop_CancelTheLoopAndAnswerWithIt()
    {
        LoopInfo info = new() { Settings = new LoopSettings { Prompt = "check" }, StartedAt = DateTimeOffset.UtcNow, Runs = 2 };
        loops.Setup(x => x.Get(workspace.Id)).Returns(info);

        RemoteResponse read = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetLoop, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse cancelled = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.CancelLoop, WorkspaceId = workspace.Id, LoopStartedAt = info.StartedAt }, owner, CancellationToken.None);

        Assert.Equal(info, read.Loop);
        Assert.Null(cancelled.Error);
        loops.Verify(x => x.CancelShown(workspace.Id, info.StartedAt), Times.Once);
    }

    private SavedInput NextRun()
    {
        SavedInput run = new() { Id = Guid.NewGuid(), Text = "check", Time = DateTimeOffset.UtcNow, IsQueued = true, IsLoop = true, Repeat = new LoopSettings { Prompt = "check" } };
        loops.Setup(x => x.Get(workspace.Id)).Returns(new LoopInfo { Settings = run.Repeat, StartedAt = run.Time });
        savedInputs.Setup(x => x.List(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([run]);
        return run;
    }

    [Theory]
    [InlineData(RemoteCommand.DiscardSavedInput)]
    [InlineData(RemoteCommand.SaveInput)]
    [InlineData(RemoteCommand.QueueInput)]
    public async Task Handle_RemovingTheNextRunOfALoopOrMakingItSomethingElse_CancelsTheLoop(RemoteCommand command)
    {
        SavedInput run = NextRun();

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspace.Id, InputId = run.Id, Text = "once" }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        loops.Verify(x => x.CancelShown(workspace.Id, null), Times.Once);
        savedInputs.Verify(x => x.Discard(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        savedInputs.Verify(x => x.Save(workspace.Id, It.IsAny<InputOptions>(), run.Id, It.IsAny<CancellationToken>()), command == RemoteCommand.SaveInput ? Times.Once() : Times.Never());
        followUps.Verify(x => x.Queue(workspace.Id, It.IsAny<InputOptions>(), run.Id, It.IsAny<CancellationToken>()), command == RemoteCommand.QueueInput ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task Handle_QueueingTheNextRunOfALoopStillRepeated_ChangesTheLoopWhereItStands()
    {
        SavedInput run = NextRun();
        LoopSettings repeat = new() { Prompt = "old", IntervalSeconds = 60, CommitAtEnd = true };

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.QueueInput, WorkspaceId = workspace.Id, InputId = run.Id, Text = "check again", Loop = repeat, AutoCommit = false }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        Assert.Equal([run], response.SavedInputs);
        LoopSettings expected = repeat with { Prompt = "check again", AutoCommit = false, CommitAtEnd = false };
        loops.Verify(x => x.Update(workspace.Id, expected, null, It.IsAny<CancellationToken>()), Times.Once);
        loops.Verify(x => x.CancelShown(It.IsAny<Guid>(), It.IsAny<DateTimeOffset?>()), Times.Never);
        followUps.Verify(x => x.Queue(It.IsAny<Guid>(), It.IsAny<InputOptions>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_CreateWorkspace_GivesTheWorkspaceTheRequestedProviderAndTheKeyForItsSession()
    {
        workspaces.Setup(x => x.Create("/work/app", AiService.Codex, "sk-1", null, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { Service = AiService.Codex });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateWorkspace, Path = "/work/app", Service = AiService.Codex, ApiKey = "sk-1" }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        Assert.Equal(AiService.Codex, response.Workspace?.Service);
    }

    [Fact]
    public async Task Handle_CreateWorkspace_UsesTheDefaultProviderOfTheEnvironmentWhenNoneIsGiven()
    {
        host.Setup(x => x.DefaultService).Returns(AiService.Local);
        workspaces.Setup(x => x.Create("/work/app", AiService.Local, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { Service = AiService.Local });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateWorkspace, Path = "/work/app" }, owner, CancellationToken.None);

        Assert.Equal(AiService.Local, response.Workspace?.Service);
    }

    [Fact]
    public async Task Handle_CreateWorkspace_ReportsWhyTheWorkspaceOrItsSessionCannotBeMade()
    {
        workspaces.Setup(x => x.Create("/work/app", AiService.ClaudeCode, "bad", null, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The key was refused."));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateWorkspace, Path = "/work/app", ApiKey = "bad" }, owner, CancellationToken.None);

        Assert.Equal("The key was refused.", response.Error);
    }

    [Fact]
    public async Task Handle_CloneWorkspace_GivesTheCloneTheRequestedProviderAndKey()
    {
        git.Setup(x => x.Clone("/work", "https://x/app.git", null, It.IsAny<CancellationToken>())).ReturnsAsync("/work/app");
        workspaces.Setup(x => x.Create("/work/app", AiService.Codex, "sk-2", null, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { Service = AiService.Codex });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CloneWorkspace, Path = "/work", Url = "https://x/app.git", Service = AiService.Codex, ApiKey = "sk-2" }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        Assert.Equal(AiService.Codex, response.Workspace?.Service);
    }

    [Fact]
    public async Task Handle_GetAndSetWorkspaceSettings_ReadAndChangeHowTheAiSessionRuns()
    {
        WorkspaceSettings settings = new() { Model = "opus", Effort = "max", IsSandboxed = true };
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        prompts.Setup(x => x.GetSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(settings);
        prompts.Setup(x => x.SetSettings(workspace.Id, settings, It.IsAny<CancellationToken>())).ReturnsAsync(settings with { Instructions = "kept" });

        RemoteResponse read = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetWorkspaceSettings, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse written = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SetWorkspaceSettings, WorkspaceId = workspace.Id, Settings = settings }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.SetWorkspaceSettings, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Equal(settings, read.Settings);
        Assert.Equal("kept", written.Settings?.Instructions);
        Assert.Contains("needs settings", missing.Error);
        loops.Verify(x => x.FollowSavedPrompts(), Times.Once);
    }

    [Fact]
    public async Task Handle_GetAndSetAiEnvironment_ReadAndChangeTheEnvironment()
    {
        AiEnvironment environment = new() { DefaultService = AiService.Codex, HasCodexApiKey = true };
        AiEnvironment given = new() { DefaultService = AiService.Codex, CodexApiKey = "sk-3" };
        host.Setup(x => x.Get()).Returns(environment);
        host.Setup(x => x.Set(given, It.IsAny<CancellationToken>())).ReturnsAsync(environment);

        RemoteResponse read = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetAiEnvironment }, owner, CancellationToken.None);
        RemoteResponse written = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SetAiEnvironment, AiEnvironment = given }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.SetAiEnvironment }, owner, CancellationToken.None);

        Assert.Equal(environment, read.AiEnvironment);
        Assert.Equal(environment, written.AiEnvironment);
        Assert.Contains("needs an environment", missing.Error);
    }

    [Fact]
    public async Task Handle_SetAiEnvironment_ReportsWhyTheEnvironmentWasRefused()
    {
        host.Setup(x => x.Set(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("OpenAI image generation needs an API key."));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.SetAiEnvironment, AiEnvironment = new AiEnvironment() }, owner, CancellationToken.None);

        Assert.Contains("needs an API key", response.Error);
    }

    [Fact]
    public async Task Handle_ListLocalModelsAndListImageModels_AskTheGivenServerOrTheEnvironmentsOwn()
    {
        host.Setup(x => x.ListLocalModels("http://other:1234/v1", It.IsAny<CancellationToken>())).ReturnsAsync(["gemma", "qwen"]);
        host.Setup(x => x.ListImageModels(null, It.IsAny<CancellationToken>())).ReturnsAsync(["sdxl"]);

        RemoteResponse models = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListLocalModels, Url = "http://other:1234/v1" }, owner, CancellationToken.None);
        RemoteResponse checkpoints = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.ListImageModels }, owner, CancellationToken.None);

        Assert.Equal(["gemma", "qwen"], models.Names);
        Assert.Equal(["sdxl"], checkpoints.Names);
    }

    [Fact]
    public async Task Handle_ListLocalModels_ReportsAServerThatCannotBeReached()
    {
        host.Setup(x => x.ListLocalModels(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The model server could not be reached."));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListLocalModels }, owner, CancellationToken.None);

        Assert.Contains("could not be reached", response.Error);
    }

    [Fact]
    public async Task Handle_MoveWorkspace_PassesGroupOrNone()
    {
        Guid group = Guid.NewGuid();
        workspaces.Setup(x => x.Move(workspace.Id, group, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { GroupId = group });
        workspaces.Setup(x => x.Move(workspace.Id, null, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        Assert.Equal(group, (await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.MoveWorkspace, WorkspaceId = workspace.Id, GroupId = group }, owner, CancellationToken.None)).Workspace?.GroupId);
        Assert.Null((await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.MoveWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).Workspace?.GroupId);
    }

    [Fact]
    public async Task Handle_ShiftGroup_PassesTheOffsetAndNeedsOne()
    {
        Guid group = Guid.NewGuid();

        Assert.Null((await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.ShiftGroup, GroupId = group, Offset = 1 }, owner, CancellationToken.None)).Error);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.ShiftGroup, GroupId = group }, owner, CancellationToken.None)).Error);
        workspaces.Verify(x => x.ShiftGroup(group, 1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_GroupCommands_UseManager()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Work" };
        Guid parent = Guid.NewGuid();
        workspaces.Setup(x => x.CreateGroup("Work", parent, It.IsAny<CancellationToken>())).ReturnsAsync(group with { ParentId = parent });
        workspaces.Setup(x => x.MoveGroup(group.Id, null, It.IsAny<CancellationToken>())).ReturnsAsync(group);
        workspaces.Setup(x => x.RenameGroup(group.Id, "Play", It.IsAny<CancellationToken>())).ReturnsAsync(group with { Name = "Play" });

        Assert.Equal(parent, (await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CreateGroup, Name = "Work", ParentId = parent }, owner, CancellationToken.None)).Group?.ParentId);
        Assert.Equal(group, (await handler.Handle(new RemoteRequest { Id = 5, Command = RemoteCommand.MoveGroup, GroupId = group.Id }, owner, CancellationToken.None)).Group);
        Assert.Equal("Play", (await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.RenameGroup, GroupId = group.Id, Name = "Play" }, owner, CancellationToken.None)).Group?.Name);
        Assert.Null((await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.DeleteGroup, GroupId = group.Id }, owner, CancellationToken.None)).Error);
        workspaces.Verify(x => x.DeleteGroup(group.Id, It.IsAny<CancellationToken>()), Times.Once);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 4, Command = RemoteCommand.DeleteGroup }, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_ListFoldersAndCreateFolder_UseBrowser()
    {
        FolderListing listing = new() { Path = "/a", Folders = [] };
        folders.Setup(x => x.List(null, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        folders.Setup(x => x.Create("/a", "b", It.IsAny<CancellationToken>())).ReturnsAsync(listing);

        Assert.Equal(listing, (await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListFolders }, owner, CancellationToken.None)).Listing);
        Assert.Equal(listing, (await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.CreateFolder, Path = "/a", Name = "b" }, owner, CancellationToken.None)).Listing);
    }

    [Fact]
    public async Task Handle_GitReads_UseTheGitServiceInTheWorkspaceFolder()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        GitStatus status = new() { IsRepo = true, Branch = "main" };
        GitChange change = new() { Path = "a.txt", Status = GitChangeStatus.Added };
        GitHistory history = new() { Commits = [] };
        GitDiff diff = new() { Path = "a.txt", Lines = [] };
        git.Setup(x => x.Status(workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync(status);
        git.Setup(x => x.Changes(workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync([change]);
        git.Setup(x => x.History(workspace.Folder, 5, 30, It.IsAny<CancellationToken>())).ReturnsAsync(history);
        git.Setup(x => x.CommitChanges(workspace.Folder, "abc1234", It.IsAny<CancellationToken>())).ReturnsAsync([change]);
        git.Setup(x => x.Diff(workspace.Folder, "a.txt", "abc1234", It.IsAny<CancellationToken>())).ReturnsAsync(diff);

        Assert.Equal(status, (await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetGitStatus, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).Git);
        Assert.Equal([change], (await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.GetGitChanges, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).GitChanges?.Changes);
        Assert.Equal(history, (await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GetGitHistory, WorkspaceId = workspace.Id, Skip = 5 }, owner, CancellationToken.None)).GitHistory);
        Assert.Equal([change], (await handler.Handle(new RemoteRequest { Id = 4, Command = RemoteCommand.GetGitCommitChanges, WorkspaceId = workspace.Id, Commit = "abc1234" }, owner, CancellationToken.None)).GitChanges?.Changes);
        Assert.Equal(diff, (await handler.Handle(new RemoteRequest { Id = 5, Command = RemoteCommand.GetGitDiff, WorkspaceId = workspace.Id, Path = "a.txt", Commit = "abc1234" }, owner, CancellationToken.None)).GitDiff);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 6, Command = RemoteCommand.GetGitCommitChanges, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_GitActions_UseTheGitServiceAndReportItsFailures()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        git.Setup(x => x.CreateBranch(workspace.Folder, "taken", It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("exists"));

        Assert.Null((await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GitCommit, WorkspaceId = workspace.Id, Text = " message " }, owner, CancellationToken.None)).Error);
        Assert.Null((await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.GitReset, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).Error);
        Assert.Null((await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GitCreateTag, WorkspaceId = workspace.Id, Name = "v1" }, owner, CancellationToken.None)).Error);
        Assert.Null((await handler.Handle(new RemoteRequest { Id = 4, Command = RemoteCommand.GitSetRemote, WorkspaceId = workspace.Id, Url = " https://x/y.git " }, owner, CancellationToken.None)).Error);
        Assert.Equal("exists", (await handler.Handle(new RemoteRequest { Id = 5, Command = RemoteCommand.GitCreateBranch, WorkspaceId = workspace.Id, Name = "taken" }, owner, CancellationToken.None)).Error);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 6, Command = RemoteCommand.GitCommit, WorkspaceId = workspace.Id, Text = "  " }, owner, CancellationToken.None)).Error);
        git.Verify(x => x.Commit(workspace.Folder, "message", It.IsAny<CancellationToken>()), Times.Once);
        git.Verify(x => x.Reset(workspace.Folder, It.IsAny<CancellationToken>()), Times.Once);
        git.Verify(x => x.CreateTag(workspace.Folder, "v1", It.IsAny<CancellationToken>()), Times.Once);
        git.Verify(x => x.SetRemote(workspace.Folder, "https://x/y.git", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(null, false, 0)]
    [InlineData(false, false, 0)]
    [InlineData(true, true, 0)]
    public async Task Handle_GitCommit_NotesOnlyAnAutoCommitThatWasMadeInTheChat(bool? autoCommit, bool fails, int noted)
    {
        git.Setup(x => x.Commit(workspace.Folder, "message", It.IsAny<CancellationToken>())).Returns(() => fails ? Task.FromException<bool>(new RequestException("A hook refused it.")) : Task.FromResult(true));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GitCommit, WorkspaceId = workspace.Id, Text = " message ", AutoCommit = autoCommit }, owner, CancellationToken.None);

        Assert.Equal(fails, response.Error is not null);
        prompts.Verify(x => x.NoteCommit(workspace.Id, "message"), Times.Exactly(noted));
        prompts.Verify(x => x.NoteCommit(It.IsAny<Guid>(), It.IsAny<string>()), Times.Exactly(noted));
    }

    [Fact]
    public async Task Handle_GitCommit_SaysWhenThereIsNothingToCommitAndNotesNone()
    {
        git.Setup(x => x.Commit(workspace.Folder, "message", It.IsAny<CancellationToken>())).ReturnsAsync(false);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GitCommit, WorkspaceId = workspace.Id, Text = "message", AutoCommit = true }, owner, CancellationToken.None);

        Assert.Equal("There is nothing to commit.", response.Error);
        prompts.Verify(x => x.NoteCommit(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Handle_GitActionsThatChangeTheWorkingTree_RefuseWhileTheAiWorks()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        activity.TryEnter(workspace.Id, WorkspaceState.Working);

        foreach (RemoteCommand command in new[] { RemoteCommand.GitCommit, RemoteCommand.GitReset, RemoteCommand.GitCreateBranch, RemoteCommand.GitCreateTag, RemoteCommand.GitSetRemote })
        {
            RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspace.Id, Text = "m", Name = "n" }, owner, CancellationToken.None);

            Assert.Contains("AI is working", response.Error);
        }

        git.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_CloneWorkspace_ClonesThenCreatesTheWorkspace()
    {
        git.Setup(x => x.Clone("/work", "https://x/app.git", "app", It.IsAny<CancellationToken>())).ReturnsAsync("/work/app");
        workspaces.Setup(x => x.Create("/work/app", AiService.ClaudeCode, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CloneWorkspace, Path = "/work", Url = "https://x/app.git", Name = "app" }, owner, CancellationToken.None);

        Assert.Equal(workspace, response.Workspace);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.CloneWorkspace, Path = "/work" }, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_VersioningCommands_UseTheVersioningServiceWithTheWorkspace()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        GitBranchState state = new() { Unique = 2, IsBased = true, Subject = "tip" };
        versioning.Setup(x => x.BranchState(workspace, "feature", "main", It.IsAny<CancellationToken>())).ReturnsAsync(state);

        RemoteResponse branch = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetGitBranchState, WorkspaceId = workspace.Id, Name = "feature", Base = "main" }, owner, CancellationToken.None);
        foreach (RemoteRequest request in new RemoteRequest[]
        {
            new() { Id = 2, Command = RemoteCommand.GitCheckout, WorkspaceId = workspace.Id, Name = " feature ", Force = true },
            new() { Id = 3, Command = RemoteCommand.GitDeleteBranch, WorkspaceId = workspace.Id, Name = "feature" },
            new() { Id = 4, Command = RemoteCommand.GitDeleteTag, WorkspaceId = workspace.Id, Name = "v1" },
            new() { Id = 5, Command = RemoteCommand.GitSquash, WorkspaceId = workspace.Id, Name = "feature", Base = "main", Text = "msg" },
            new() { Id = 6, Command = RemoteCommand.GitRebase, WorkspaceId = workspace.Id, Name = "feature", Base = "main", Text = " squash " },
            new() { Id = 7, Command = RemoteCommand.GitRebase, WorkspaceId = workspace.Id, Name = "feature", Base = "main" },
            new() { Id = 8, Command = RemoteCommand.GitMerge, WorkspaceId = workspace.Id, Name = "feature", Base = "main", Text = " " },
            new() { Id = 9, Command = RemoteCommand.GitFetch, WorkspaceId = workspace.Id },
            new() { Id = 10, Command = RemoteCommand.GitSync, WorkspaceId = workspace.Id },
            new() { Id = 11, Command = RemoteCommand.GitCancel, WorkspaceId = workspace.Id },
        })
        {
            Assert.Null((await handler.Handle(request, owner, CancellationToken.None)).Error);
        }

        Assert.Equal(state, branch.GitBranch);
        versioning.Verify(x => x.Checkout(workspace, "feature", true, It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.DeleteBranch(workspace, "feature", It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.DeleteTag(workspace, "v1", It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.Squash(workspace, "feature", "main", "msg", It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.Rebase(workspace, "feature", "main", "squash", It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.Rebase(workspace, "feature", "main", null, It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.Merge(workspace, "feature", "main", null, It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.Fetch(workspace, It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.Sync(workspace, It.IsAny<CancellationToken>()), Times.Once);
        versioning.Verify(x => x.Cancel(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Handle_VersioningCommandsThatChangeTheWorkingTree_RefuseWhileTheAiWorks()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        activity.TryEnter(workspace.Id, WorkspaceState.Working);

        foreach (RemoteCommand command in new[] { RemoteCommand.GitCheckout, RemoteCommand.GitDeleteBranch, RemoteCommand.GitDeleteTag, RemoteCommand.GitSquash, RemoteCommand.GitRebase, RemoteCommand.GitMerge, RemoteCommand.GitFetch })
        {
            RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspace.Id, Name = "a", Base = "b", Text = "m" }, owner, CancellationToken.None);

            Assert.Contains("AI is working", response.Error);
        }

        versioning.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_GitStatus_ReportsWhetherAGitActionRuns_AndGitSetIdentityPassesTheNameAndEmail()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        git.Setup(x => x.Status(workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true });
        versioning.Setup(x => x.IsBusy(workspace.Id)).Returns(true);

        RemoteResponse status = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetGitStatus, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse identity = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.GitSetIdentity, WorkspaceId = workspace.Id, Name = "Ann", Email = "a@b.c" }, owner, CancellationToken.None);

        Assert.True(status.Git?.Busy);
        Assert.Null(identity.Error);
        git.Verify(x => x.SetIdentity(workspace.Folder, "Ann", "a@b.c", It.IsAny<CancellationToken>()), Times.Once);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GitSetIdentity, WorkspaceId = workspace.Id, Name = "Ann" }, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_Prompt_IsRefusedWhileGitActs()
    {
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);
        RemoteResponse managing = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "go" }, owner, CancellationToken.None);

        Assert.Equal("A git action is running in this workspace right now.", managing.Error);
        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_UploadAttachment_IsAcceptedWhileGitActsSinceAQueuedInputMayNeedIt()
    {
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);

        RemoteResponse attaching = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.UploadAttachment, WorkspaceId = workspace.Id, Name = "a.txt", Data = "AAAA" }, owner, CancellationToken.None);

        Assert.Null(attaching.Error);
        prompts.Verify(x => x.Attach(workspace.Id, "a.txt", "AAAA", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_QueueInputAndSetAutoCommit_GoToWhatFollowsTheWorkAndTheHistorySaysTheState()
    {
        SavedInput[] saved = [new SavedInput { Id = Guid.NewGuid(), Text = "next", Time = DateTimeOffset.UtcNow, IsQueued = true }];
        followUps.Setup(x => x.Queue(workspace.Id, new InputOptions { Text = "next" }, null, It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        followUps.Setup(x => x.Get(workspace.Id)).Returns(AutoCommitState.On);
        prompts.Setup(x => x.History(workspace.Id, null, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        RemoteResponse queued = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.QueueInput, WorkspaceId = workspace.Id, Text = "next" }, owner, CancellationToken.None);
        RemoteResponse set = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SetAutoCommit, WorkspaceId = workspace.Id, Enabled = false }, owner, CancellationToken.None);
        RemoteResponse unsaid = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.SetAutoCommit, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse history = await handler.Handle(new RemoteRequest { Id = 4, Command = RemoteCommand.GetHistory, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Same(saved, queued.SavedInputs);
        Assert.Null(set.Error);
        followUps.Verify(x => x.SetAutoCommit(workspace.Id, false), Times.Once);
        Assert.NotNull(unsaid.Error);
        Assert.Equal(AutoCommitState.On, history.History!.AutoCommit);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task Handle_Prompt_IsSentToBeCommittedOnlyWhenAskedTo(bool? asked, int committed)
    {
        followUps.Setup(x => x.SendToCommit(workspace.Id, It.IsAny<Func<Task>>())).Returns((Guid _, Func<Task> send) => send());

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "go", AutoCommit = asked }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        followUps.Verify(x => x.SendToCommit(workspace.Id, It.IsAny<Func<Task>>()), Times.Exactly(committed));
        followUps.Verify(x => x.Arm(It.IsAny<Guid>()), Times.Never);
        followUps.Verify(x => x.SetAutoCommit(It.IsAny<Guid>(), It.IsAny<bool>()), Times.Never);
    }

    [Theory]
    [InlineData(RemoteCommand.DiscardSavedInput)]
    [InlineData(RemoteCommand.SaveInput)]
    public async Task Handle_ChangesToTheSavedInputs_AreLookedAtAgainByWhatFollowsTheWork(RemoteCommand command)
    {
        savedInputs.Setup(x => x.Discard(workspace.Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        savedInputs.Setup(x => x.Save(workspace.Id, It.IsAny<InputOptions>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        await handler.Handle(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspace.Id, InputId = Guid.NewGuid(), Text = "x" }, owner, CancellationToken.None);

        followUps.Verify(x => x.Reconsider(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Handle_ActivityAndAgenda_AreReadFromWhatKeepsThem()
    {
        ActivityPage page = new() { Entries = [] };
        Agenda next = new() { Status = "1 up next" };
        journal.Setup(x => x.Read(workspace.Id, "5", 20, It.IsAny<CancellationToken>())).ReturnsAsync(page);
        agenda.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(next);

        RemoteResponse read = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetActivity, WorkspaceId = workspace.Id, Before = "5", Limit = 20 }, owner, CancellationToken.None);
        RemoteResponse upNext = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.GetAgenda, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Same(page, read.Activity);
        Assert.Same(next, upNext.Agenda);
    }

    [Fact]
    public async Task Handle_StartLoop_IsTakenWhileTheChangesAreCommittedAfterWorkButNotDuringOtherGitActions()
    {
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);
        RemoteRequest start = new() { Id = 1, Command = RemoteCommand.StartLoop, WorkspaceId = workspace.Id, Loop = new LoopSettings { Prompt = "x" } };

        Assert.NotNull((await handler.Handle(start, owner, CancellationToken.None)).Error);

        followUps.Setup(x => x.IsCommitting(workspace.Id)).Returns(true);

        Assert.Null((await handler.Handle(start, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_ResumeAutomation_GoesToWhatFollowsTheWork()
    {
        followUps.Setup(x => x.ResumeByUser(workspace.Id, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        RemoteResponse resumed = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ResumeAutomation, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Null(resumed.Error);
        followUps.Verify(x => x.ResumeByUser(workspace.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    private RemoteRequest Resume(RunChoice? run) => new() { Id = 1, Command = RemoteCommand.ResumeAutomation, WorkspaceId = workspace.Id, Run = run };

    [Theory]
    [InlineData("haiku", null, null, "haiku", null, "high")]
    [InlineData("haiku", "4.5", "low", "haiku", "4.5", "low")]
    [InlineData(null, "5.6", null, "opus", "5.6", "high")]
    [InlineData(null, null, "max", "opus", "5.5", "max")]
    public async Task Handle_ResumeAutomation_SetsTheWorkspaceToTheGivenRunBeforeItGoesOn(string? model, string? version, string? effort, string expectedModel, string? expectedVersion, string expectedEffort)
    {
        WorkspaceSettings before = new() { Model = "opus", ModelVersion = "5.5", Effort = "high", Instructions = "be brief", IsSandboxed = true };
        List<string> order = [];
        WorkspaceSettings? set = null;
        prompts.Setup(x => x.GetSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(before);
        prompts.Setup(x => x.SetSettings(workspace.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).Returns((Guid _, WorkspaceSettings wanted, CancellationToken _) =>
        {
            order.Add("set");
            set = wanted;
            return Task.FromResult(wanted);
        });
        followUps.Setup(x => x.ResumeByUser(workspace.Id, It.IsAny<CancellationToken>(), true)).Callback(() => order.Add("resume")).Returns(Task.CompletedTask);

        RemoteResponse resumed = await handler.Handle(Resume(new RunChoice { Model = model, Version = version, Effort = effort }), owner, CancellationToken.None);

        Assert.Null(resumed.Error);
        Assert.Equal(["set", "resume"], order);
        Assert.Equal(before with { Model = expectedModel, ModelVersion = expectedVersion, Effort = expectedEffort }, set);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_ResumeAutomation_WithoutARunLeavesTheSettingsAlone(bool named)
    {
        RemoteResponse resumed = await handler.Handle(Resume(named ? new RunChoice() : null), owner, CancellationToken.None);

        Assert.Null(resumed.Error);
        prompts.Verify(x => x.SetSettings(It.IsAny<Guid>(), It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>()), Times.Never);
        followUps.Verify(x => x.ResumeByUser(workspace.Id, It.IsAny<CancellationToken>(), false), Times.Once);
    }

    [Fact]
    public async Task Handle_ResumeAutomation_WithARunThatIsRefusedResumesNothing()
    {
        prompts.Setup(x => x.GetSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Model = "opus", Effort = "high" });
        prompts.Setup(x => x.SetSettings(workspace.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The model has no such effort."));

        RemoteResponse refused = await handler.Handle(Resume(new RunChoice { Effort = "huge" }), owner, CancellationToken.None);

        Assert.Equal("The model has no such effort.", refused.Error);
        followUps.Verify(x => x.ResumeByUser(It.IsAny<Guid>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ResumeAutomation_WithARunWaitsUntilTheAiHasPaused()
    {
        followUps.Setup(x => x.IsPausedByUser(workspace.Id)).Returns(true);
        prompts.Setup(x => x.IsBusy(workspace.Id)).Returns(true);

        RemoteResponse refused = await handler.Handle(Resume(new RunChoice { Model = "haiku" }), owner, CancellationToken.None);
        RemoteResponse plain = await handler.Handle(Resume(null), owner, CancellationToken.None);

        Assert.Contains("still pausing", refused.Error);
        Assert.Null(plain.Error);
        prompts.Verify(x => x.SetSettings(It.IsAny<Guid>(), It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_SetTracking_TurnsItOnOrOffForAWorkspaceAndNotForASideSession(bool enabled)
    {
        Guid side = Guid.NewGuid();
        workspaces.Setup(x => x.SetTracking(workspace.Id, enabled, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { IsTracked = enabled });
        workspaces.Setup(x => x.Get(side, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { Id = side });
        workspaces.Setup(x => x.GetSide(side)).Returns(new StoredSideSession { ParentId = workspace.Id, Name = "fix", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files, Root = "/s", Folder = "/s/fix" });

        RemoteResponse set = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.SetTracking, WorkspaceId = workspace.Id, Enabled = enabled }, owner, CancellationToken.None);
        RemoteResponse refused = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SetTracking, WorkspaceId = side, Enabled = enabled }, owner, CancellationToken.None);

        Assert.Equal(enabled, set.Workspace?.IsTracked);
        Assert.NotNull(refused.Error);
        workspaces.Verify(x => x.SetTracking(side, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_GitOfAWorkspaceThatIsNotTracked_IsRefusedAndItsStatusIsThatOfNoRepository()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { IsTracked = false });

        RemoteResponse status = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetGitStatus, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse commit = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.GitCommit, WorkspaceId = workspace.Id, Text = "x" }, owner, CancellationToken.None);
        RemoteResponse history = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GetGitHistory, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.False(status.Git?.IsRepo);
        Assert.Equal(("This workspace does not track changes.", "This workspace does not track changes."), (commit.Error, history.Error));
        git.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_PauseWorkspace_GoesToWhatFollowsTheWorkAndAnswersWhatItRefusesWithAnError()
    {
        followUps.Setup(x => x.PauseByUser(workspace.Id, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        RemoteResponse paused = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.PauseWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        followUps.Setup(x => x.PauseByUser(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The workspace is stopping."));
        RemoteResponse refused = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.PauseWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Null(paused.Error);
        followUps.Verify(x => x.PauseByUser(workspace.Id, It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.Equal("The workspace is stopping.", refused.Error);
    }

    [Fact]
    public async Task Handle_MoveQueuedInput_GoesToTheSavedInputs()
    {
        Guid input = Guid.NewGuid();
        SavedInput queued = new() { Id = input, Text = "changed", Time = DateTimeOffset.UtcNow, IsQueued = true };
        savedInputs.Setup(x => x.Move(workspace.Id, input, -1, It.IsAny<CancellationToken>())).ReturnsAsync([queued]);

        RemoteResponse moved = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.MoveQueuedInput, WorkspaceId = workspace.Id, InputId = input, Offset = -1 }, owner, CancellationToken.None);
        RemoteResponse nowhere = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.MoveQueuedInput, WorkspaceId = workspace.Id, InputId = input }, owner, CancellationToken.None);

        Assert.Equal([queued], moved.SavedInputs);
        Assert.NotNull(nowhere.Error);
        savedInputs.Verify(x => x.Move(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_QueueInputWithALoop_ChecksItAndReplacesTheStoredInput()
    {
        Guid input = Guid.NewGuid();
        LoopSettings loop = new() { Prompt = "old", Condition = LoopCondition.Runs, Runs = 3 };
        followUps.Setup(x => x.Queue(workspace.Id, It.IsAny<InputOptions>(), input, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        RemoteRequest request = new() { Id = 1, Command = RemoteCommand.QueueInput, WorkspaceId = workspace.Id, Text = "next", AutoCommit = false, Loop = loop, InputId = input };

        RemoteResponse queued = await handler.Handle(request, owner, CancellationToken.None);
        loops.Setup(x => x.Check(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("Choose how many runs the loop makes."));
        RemoteResponse refused = await handler.Handle(request, owner, CancellationToken.None);

        Assert.Null(queued.Error);
        Assert.Equal("Choose how many runs the loop makes.", refused.Error);
        LoopSettings checkedLoop = loop with { Prompt = "next" };
        loops.Verify(x => x.Check(workspace.Id, checkedLoop, It.IsAny<CancellationToken>()), Times.Exactly(2));
        followUps.Verify(x => x.Queue(workspace.Id, new InputOptions { Text = "next", AutoCommit = false, Repeat = loop }, input, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_CancelLimitPause_GivesUpOnWhatWasToFollowTheWork()
    {
        await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.CancelLimitPause, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        followUps.Verify(x => x.Abandon(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Handle_Prompt_IsAcceptedWhenReadyOrWorking()
    {
        RemoteResponse ready = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "go" }, owner, CancellationToken.None);
        activity.TryEnter(workspace.Id, WorkspaceState.Working);
        RemoteResponse working = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.Prompt, WorkspaceId = workspace.Id, Text = "more" }, owner, CancellationToken.None);

        Assert.Null(ready.Error);
        Assert.Null(working.Error);
        prompts.Verify(x => x.Prompt(workspace.Id, "more", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_StopAndCancelWorkspace_GoToTheControlAndGetStateReadsTheActivity()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);

        Assert.Null((await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.StopWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).Error);
        Assert.Null((await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.CancelWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).Error);
        RemoteResponse state = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GetWorkspaceState, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        control.Verify(x => x.Stop(workspace.Id), Times.Once);
        control.Verify(x => x.Cancel(workspace.Id), Times.Once);
        Assert.Equal(WorkspaceState.Managing, state.State);
    }

    [Fact]
    public async Task Handle_StopWorkspace_ReportsARefusal()
    {
        control.Setup(x => x.Stop(workspace.Id)).ThrowsAsync(new RequestException("Nothing is running in this workspace."));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.StopWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Equal("Nothing is running in this workspace.", response.Error);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.CancelWorkspace }, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_GitCancel_StopsThroughTheControlWhileManaging()
    {
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);

        await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GitCancel, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        control.Verify(x => x.Stop(workspace.Id), Times.Once);
        versioning.Verify(x => x.Cancel(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task Handle_RunScript_StartsTheScriptInTheWorkspace()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RunScript, WorkspaceId = workspace.Id, Path = "a.cs" }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        scripts.Verify(x => x.Run(workspace, "a.cs", It.Is<IReadOnlyDictionary<string, string>>(environment => environment.Count == 0), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_RunScript_PassesOnlyTheDisplayVariablesAndOnlyFromAClientOnTheServersMachine()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using TcpClient local = new();
        Task<TcpClient> accepted = listener.AcceptTcpClientAsync();
        await local.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient serverSide = await accepted;
        listener.Stop();
        Dictionary<string, string> sent = new() { ["DISPLAY"] = ":1", ["XAUTHORITY"] = "/run/user/1000/gdm/Xauthority", ["PATH"] = "/evil", ["LD_PRELOAD"] = "/evil.so", ["WAYLAND_DISPLAY"] = string.Empty };
        RemoteRequest request = new() { Id = 1, Command = RemoteCommand.RunScript, WorkspaceId = workspace.Id, Path = "a.cs", Environment = sent };

        await handler.Handle(request, serverSide, CancellationToken.None);
        await handler.Handle(request with { Id = 2 }, owner, CancellationToken.None);

        scripts.Verify(x => x.Run(workspace, "a.cs", It.Is<IReadOnlyDictionary<string, string>>(environment => environment.Count == 2 && environment["DISPLAY"] == ":1" && environment["XAUTHORITY"] == "/run/user/1000/gdm/Xauthority"), It.IsAny<CancellationToken>()), Times.Once);
        scripts.Verify(x => x.Run(workspace, "a.cs", It.Is<IReadOnlyDictionary<string, string>>(environment => environment.Count == 0), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(WorkspaceState.Working)]
    [InlineData(WorkspaceState.Managing)]
    [InlineData(WorkspaceState.Stopping)]
    public async Task Handle_RunScript_IsAcceptedWhateverTheWorkspaceIsDoing(WorkspaceState busy)
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        activity.TryEnter(workspace.Id, WorkspaceState.Working);

        if (busy != WorkspaceState.Working)
        {
            activity.Leave(workspace.Id, WorkspaceState.Working);
            activity.TryEnter(workspace.Id, WorkspaceState.Managing);

            if (busy == WorkspaceState.Stopping)
            {
                activity.Halt(workspace.Id, WorkspaceState.Stopping);
            }
        }

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RunScript, WorkspaceId = workspace.Id, Path = "a.cs" }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        scripts.Verify(x => x.Run(workspace, "a.cs", It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_RenameMoveAndDelete_StopTheScriptsOfTheWorkspaceFirstButAreNotRefusedForThem()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        RemoteResponse rename = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RenameWorkspace, WorkspaceId = workspace.Id, Name = "x" }, owner, CancellationToken.None);
        RemoteResponse move = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.MoveWorkspaceToFolder, WorkspaceId = workspace.Id, Path = "/elsewhere" }, owner, CancellationToken.None);
        RemoteResponse delete = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.DeleteWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Null(rename.Error);
        Assert.Null(move.Error);
        Assert.Null(delete.Error);
        scripts.Verify(x => x.StopAll(workspace.Id), Times.Exactly(3));
    }

    [Theory]
    [InlineData(WorkspaceState.Working)]
    [InlineData(WorkspaceState.Managing)]
    public async Task Handle_RenameAndDelete_AreStillRefusedWhileTheAiOrGitWorks(WorkspaceState busy)
    {
        activity.TryEnter(workspace.Id, busy);

        RemoteResponse rename = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RenameWorkspace, WorkspaceId = workspace.Id, Name = "x" }, owner, CancellationToken.None);
        RemoteResponse delete = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.DeleteWorkspace, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.NotNull(rename.Error);
        Assert.NotNull(delete.Error);
        scripts.Verify(x => x.StopAll(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ScriptCommands_ReachTheRunner()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        ScriptRuns runs = new() { Runs = [] };
        scripts.Setup(x => x.List(workspace.Id)).Returns(runs);

        RemoteResponse list = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetScripts, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.StopScript, WorkspaceId = workspace.Id, Path = "a.cs" }, owner, CancellationToken.None);
        await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.SendScriptInput, WorkspaceId = workspace.Id, Path = "a.cs", Text = "yes" }, owner, CancellationToken.None);
        await handler.Handle(new RemoteRequest { Id = 4, Command = RemoteCommand.RemoveScript, WorkspaceId = workspace.Id, Path = "a.cs" }, owner, CancellationToken.None);

        Assert.Equal(runs, list.Scripts);
        scripts.Verify(x => x.Stop(workspace.Id, "a.cs"), Times.Once);
        scripts.Verify(x => x.SendInput(workspace.Id, "a.cs", "yes", It.IsAny<CancellationToken>()), Times.Once);
        scripts.Verify(x => x.Remove(workspace.Id, "a.cs"), Times.Once);
    }

    [Fact]
    public async Task Handle_GenerateCommitMessage_AnswersWhatVersioningAsksTheAiAndRefusesWhileTheAiWorks()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        versioning.Setup(x => x.CommitMessage(workspace, It.IsAny<CancellationToken>())).ReturnsAsync("Fix the login timeout");
        RemoteRequest request = new() { Id = 1, Command = RemoteCommand.GenerateCommitMessage, WorkspaceId = workspace.Id };

        Assert.Equal("Fix the login timeout", (await handler.Handle(request, owner, CancellationToken.None)).CommitMessage);

        activity.TryEnter(workspace.Id, WorkspaceState.Working);

        Assert.Contains("AI is working", (await handler.Handle(request, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_SetShowWork_SetsItForTheWorkspaceItNamesAndNeedsTheChoice()
    {
        workspaces.Setup(x => x.SetShowWork(workspace.Id, true, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { ShowWork = true });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.SetShowWork, WorkspaceId = workspace.Id, ShowWork = true }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SetShowWork, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse unnamed = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.SetShowWork, ShowWork = true }, owner, CancellationToken.None);

        Assert.True(response.Workspace!.ShowWork);
        Assert.NotNull(missing.Error);
        Assert.NotNull(unnamed.Error);
        workspaces.Verify(x => x.SetShowWork(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_SetPlanning_SetsItForTheWorkspaceItNamesAndNeedsTheChoice()
    {
        workspaces.Setup(x => x.SetPlanning(workspace.Id, true, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { IsPlanning = true });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.SetPlanning, WorkspaceId = workspace.Id, Planning = true }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SetPlanning, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.True(response.Workspace!.IsPlanning);
        Assert.NotNull(missing.Error);
        workspaces.Verify(x => x.SetPlanning(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_GetErrors_ListsTheErrorsOfTheWorkspaceItNamesAndOpenStartsTheHistory()
    {
        ErrorEntry entry = new() { Time = DateTimeOffset.UtcNow, Message = "boom" };
        errors.Setup(x => x.List(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([entry]);
        errors.Setup(x => x.List(It.Is<Guid>(id => id != workspace.Id), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("No such workspace."));

        RemoteResponse listed = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetErrors, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse other = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.GetErrors, WorkspaceId = Guid.NewGuid() }, owner, CancellationToken.None);
        RemoteResponse missing = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GetErrors }, owner, CancellationToken.None);

        Assert.Equal([entry], listed.Errors);
        Assert.Equal("No such workspace.", other.Error);
        Assert.NotNull(missing.Error);
        await handler.Open(new ServerConfig { Port = 0, Key = "k", DataFolder = "d" }, CancellationToken.None);
        errors.Verify(x => x.Open(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_SavedInputCommands_UseTheSavedInputsOfTheWorkspace()
    {
        SavedInput entry = new() { Id = Guid.NewGuid(), Text = "later", Time = DateTimeOffset.UnixEpoch };
        savedInputs.Setup(x => x.List(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([entry]);
        savedInputs.Setup(x => x.Save(workspace.Id, new InputOptions { Text = "later" }, null, It.IsAny<CancellationToken>())).ReturnsAsync([entry]);
        savedInputs.Setup(x => x.Save(workspace.Id, new InputOptions { Text = "" }, null, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("There is nothing to save."));

        Assert.Equal([entry], (await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetSavedInputs, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).SavedInputs);
        Assert.Equal([entry], (await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SaveInput, WorkspaceId = workspace.Id, Text = "later" }, owner, CancellationToken.None)).SavedInputs);
        Assert.Equal("There is nothing to save.", (await handler.Handle(new RemoteRequest { Id = 4, Command = RemoteCommand.SaveInput, WorkspaceId = workspace.Id }, owner, CancellationToken.None)).Error);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 6, Command = RemoteCommand.GetSavedInputs }, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_ListWorkspaces_NamesTheWorkspacesThatFinishedAndAreStillThere()
    {
        FinishedWorkspace done = new() { WorkspaceId = workspace.Id, At = DateTimeOffset.UnixEpoch };
        finishedWork.Setup(x => x.List()).Returns([new FinishedWorkspace { WorkspaceId = Guid.NewGuid(), At = DateTimeOffset.UtcNow }, done]);
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListWorkspaces }, owner, CancellationToken.None);

        Assert.Equal([done], response.Catalog!.Finished);
    }

    [Fact]
    public async Task Handle_MarkOpened_TellsWhatKeepsTheFinishedWorkspaces()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        RemoteResponse opened = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.MarkOpened, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse unsaid = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.MarkOpened }, owner, CancellationToken.None);

        Assert.Null(opened.Error);
        Assert.NotNull(unsaid.Error);
        finishedWork.Verify(x => x.Opened(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Handle_ListWorkspaces_NamesTheWorkspacesWhereALoopRuns()
    {
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/other" };
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace, other] });
        loops.Setup(x => x.Get(other.Id)).Returns(new LoopInfo { Settings = new LoopSettings { Prompt = "go", IntervalSeconds = 60 }, StartedAt = DateTimeOffset.UnixEpoch });

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListWorkspaces }, owner, CancellationToken.None);

        Assert.Equal([other.Id], response.Catalog?.Looping);
    }

    [Fact]
    public async Task Handle_GetSavedPrompts_AnswersWithWhatTheWorkspaceOffers()
    {
        SavedPrompt offered = new() { Id = Guid.NewGuid(), Name = "Ship", Prompt = "ship it" };
        prompts.Setup(x => x.OfferedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([offered]);

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetSavedPrompts, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Equal([offered], response.SavedPrompts);
        Assert.NotNull((await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.GetSavedPrompts }, owner, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task Handle_SetWorkspaceSettings_LogsWhatChangedAndWhoChangedItButNothingWhenNothingChanged()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        WorkspaceSettings before = new() { Model = "opus", ModelVersion = "5.5", Effort = "high", IsSandboxed = true, IsWebAllowed = true, IsImageGenerationAllowed = true, SavedPrompts = [new SavedPrompt { Id = new Guid("11111111-1111-1111-1111-111111111111"), Name = "Mine", Prompt = "a long prompt" }] };
        WorkspaceSettings defaults = new() { Model = "sonnet", Effort = "medium" };
        List<string> written = [];
        log.Setup(x => x.Write(It.IsAny<string>())).Callback<string>(written.Add);
        prompts.Setup(x => x.GetSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(before);
        prompts.Setup(x => x.SetSettings(workspace.Id, defaults, It.IsAny<CancellationToken>())).ReturnsAsync(defaults);
        prompts.Setup(x => x.SetSettings(workspace.Id, before, It.IsAny<CancellationToken>())).ReturnsAsync(before);

        await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.SetWorkspaceSettings, WorkspaceId = workspace.Id, Settings = before }, owner, CancellationToken.None);

        Assert.Empty(written);

        await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.SetWorkspaceSettings, WorkspaceId = workspace.Id, Settings = defaults }, owner, CancellationToken.None);

        string line = Assert.Single(written);
        Assert.StartsWith("Settings of app changed by a client: ", line);
        Assert.Contains("model opus -> sonnet", line);
        Assert.Contains("model version 5.5 -> latest", line);
        Assert.Contains("effort high -> medium", line);
        Assert.Contains("sandbox True -> False", line);
        Assert.Contains("web True -> False", line);
        Assert.Contains("images True -> False", line);
        Assert.Contains("saved prompts [Mine] -> []", line);
        Assert.DoesNotContain("a long prompt", line);
        Assert.DoesNotContain("capability", line);
    }

    [Fact]
    public async Task Handle_ListModels_GivesTheModelsOfAProviderOrOfAWorkspaceWithWhatItRuns()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { Service = AiService.Codex });
        prompts.Setup(x => x.GetSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Model = "sol", ModelVersion = "5.5", Effort = "ultra" });
        host.Setup(x => x.ListModels(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync((AiService service, CancellationToken _) => new TestModels().Of(service) with { ToolVersion = "1.2.3" });

        RemoteResponse provider = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListModels, Service = AiService.Local }, owner, CancellationToken.None);
        RemoteResponse workspaced = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.ListModels, WorkspaceId = workspace.Id }, owner, CancellationToken.None);
        RemoteResponse neither = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.ListModels }, owner, CancellationToken.None);

        Assert.Equal((AiService.Local, null, "1.2.3"), (provider.Models!.Service, provider.Models.Workspace, provider.Models.ToolVersion));
        Assert.Equal((AiService.Codex, new RunChoice { Model = "sol", Version = "5.5", Effort = "ultra" }), (workspaced.Models!.Service, workspaced.Models.Workspace));
        Assert.NotNull(neither.Error);
    }

    [Fact]
    public async Task Handle_ListModels_StillListsThemWhenTheWorkspacesAiCannotBeRead()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        prompts.Setup(x => x.GetSettings(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("no AI"));
        host.Setup(x => x.ListModels(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new TestModels().Of(AiService.ClaudeCode));

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.ListModels, WorkspaceId = workspace.Id }, owner, CancellationToken.None);

        Assert.Null(response.Error);
        Assert.Null(response.Models!.Workspace);
        Assert.NotEmpty(response.Models.Models);
    }

    [Fact]
    public async Task Handle_ProviderCommands_GoToTheAccounts()
    {
        providers.Setup(x => x.Status(AiService.Codex, string.Empty, It.IsAny<CancellationToken>())).ReturnsAsync(new ProviderStatus { Service = AiService.Codex, IsInstalled = true });
        providers.Setup(x => x.Add(AiService.Codex, "Work", It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { Accounts = [new ProviderAccount { Service = AiService.Codex, Id = "work", Name = "Work" }] });

        RemoteResponse status = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.GetProviderStatus, Service = AiService.Codex }, owner, CancellationToken.None);
        RemoteResponse added = await handler.Handle(new RemoteRequest { Id = 2, Command = RemoteCommand.AddAccount, Service = AiService.Codex, Name = "Work" }, owner, CancellationToken.None);
        RemoteResponse unnamed = await handler.Handle(new RemoteRequest { Id = 3, Command = RemoteCommand.GetProviderStatus }, owner, CancellationToken.None);

        Assert.True(status.Provider!.IsInstalled);
        Assert.Equal("Work", Assert.Single(added.AiEnvironment!.Accounts).Name);
        Assert.NotNull(unnamed.Error);
    }

    [Theory]
    [InlineData("work", true)]
    [InlineData("other", false)]
    public async Task Handle_RemoveAccount_KeepsAnAccountThatWorkspacesUse(string account, bool used)
    {
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace with { Service = AiService.Codex, Account = "work" }] });
        providers.Setup(x => x.Remove(AiService.Codex, account, It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment());

        RemoteResponse response = await handler.Handle(new RemoteRequest { Id = 1, Command = RemoteCommand.RemoveAccount, Service = AiService.Codex, Account = account }, owner, CancellationToken.None);

        Assert.Equal(used, response.Error is not null);
        providers.Verify(x => x.Remove(AiService.Codex, account, It.IsAny<CancellationToken>()), used ? Times.Never() : Times.Once());
    }
}
