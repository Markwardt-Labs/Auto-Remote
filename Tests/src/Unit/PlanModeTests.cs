namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PlanModeTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    [Fact]
    public void Mark_AddsTheLineOnceAndOnlyInPlanMode()
    {
        string marked = PlanMode.Mark("add search", true);

        Assert.Equal($"add search\n{PlanMode.Line}", marked);
        Assert.Equal(marked, PlanMode.Mark(marked, true));
        Assert.Equal("add search", PlanMode.Mark("add search", false));
        Assert.True(PlanMode.Of(marked));
        Assert.False(PlanMode.Of("add search"));
    }

    [Fact]
    public void Of_FindsTheLineAmongThoseAtTheEnd_WhichLeaveTheTextAndTheChoiceAsTheyAre()
    {
        string message = $"add search\nRun with model: opus\n{PlanMode.Line}\nAttached file: /data/a.txt\r";

        Assert.True(PlanMode.Of(message));
        Assert.Equal("opus", RunChoice.Of(message).Model);
        Assert.Equal("add search", PromptPart.Split(message).Body);
        Assert.False(PlanMode.Of($"{PlanMode.Line}\nand then more"));
    }

    [Fact]
    public void Parse_ShowsPlanBesideTheMessageRatherThanInIt()
    {
        MessageParts parts = MessageParts.Parse($"add search\nRun with model: opus\n{PlanMode.Line}");

        Assert.Equal("add search", parts.Body);
        Assert.True(parts.IsPlan);
        Assert.Equal("Plan, Opus", parts.Chip);
        Assert.Empty(parts.Files);
        Assert.Equal("Plan", MessageParts.Parse(PlanMode.Mark("x", true)).Chip);
        Assert.Empty(MessageParts.Parse("x").Chip);
    }

    [Fact]
    public async Task Send_MarksWhatIsTypedInPlanModeAndNotInAct()
    {
        WorkspaceViewModel view = await Started(planning: true);

        view.Chat.Input = "add search";
        view.Chat.SendCommand.Execute(null);
        view.Chat.TogglePlanningCommand.Execute(null);
        view.Chat.Input = "now do it";
        view.Chat.SendCommand.Execute(null);

        Assert.False(view.Chat.IsPlanning);
        Assert.Equal("Act", view.Chat.PlanningLabel);
        connection.Verify(x => x.Prompt(workspace.Id, PlanMode.Mark("add search", true), It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.Prompt(workspace.Id, "now do it", It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.SetPlanning(workspace.Id, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task QueueTyped_KeepsAPlanFromBeingCommittedByItself()
    {
        WorkspaceViewModel view = await Started(planning: true);

        view.Chat.Input = "add search";
        await view.Chat.QueueTyped();

        connection.Verify(x => x.QueueInput(workspace.Id, new InputOptions { Text = PlanMode.Mark("add search", true), AutoCommit = false }, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SendOptions_QueuesAPlanWithoutCommitting()
    {
        WorkspaceViewModel view = await Started(planning: true);
        view.Chat.Input = "add search";
        await view.SendOptions.Open();
        view.SendOptions.IsQueue = true;
        InputOptions? stored = null;
        connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), null, It.IsAny<CancellationToken>())).Callback((Guid _, InputOptions input, Guid? _, CancellationToken _) => stored = input).ReturnsAsync([]);

        view.SendOptions.ConfirmCommand.Execute(null);
        await Task.Delay(50);

        Assert.Equal((PlanMode.Mark("add search", true), false), (stored?.Text, stored?.AutoCommit));
    }

    [Fact]
    public async Task ImplementPlan_IsOfferedWhereThereIsAPlanAndSendsItInActMode()
    {
        Files("PLAN.md");
        WorkspaceViewModel view = await Started(planning: true);
        Assert.True(view.ShowImplementPlanButton);

        view.Chat.ImplementPlanCommand.Execute(null);

        Assert.False(view.Chat.IsPlanning);
        connection.Verify(x => x.SetPlanning(workspace.Id, false, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.Prompt(workspace.Id, PlanMode.Implement, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ImplementPlan_IsNotOfferedWhileQueuedOrWorkingOrWithoutAPlan()
    {
        Files("PLAN.md");
        WorkspaceViewModel view = await Started();

        Tell(new RemoteEvent { WorkspaceId = workspace.Id, Kind = RemoteEventKind.SavedInputsChanged, SavedInputs = [new SavedInput { Id = Guid.NewGuid(), Text = PlanMode.Implement, Time = DateTimeOffset.UtcNow, IsQueued = true }] });
        Assert.False(view.ShowImplementPlanButton);
        Tell(new RemoteEvent { WorkspaceId = workspace.Id, Kind = RemoteEventKind.SavedInputsChanged, SavedInputs = [] });
        Assert.True(view.ShowImplementPlanButton);

        Tell(new RemoteEvent { WorkspaceId = workspace.Id, Kind = RemoteEventKind.WorkingChanged, Working = true });
        Assert.False(view.ShowImplementPlanButton);

        Files("other.md");
        Tell(new RemoteEvent { WorkspaceId = workspace.Id, Kind = RemoteEventKind.WorkingChanged, Working = false });
        await Task.Delay(20);
        Assert.False(view.ShowImplementPlanButton);

        Files("PLAN.md");
        Tell(new RemoteEvent { WorkspaceId = workspace.Id, Kind = RemoteEventKind.FilesChanged, Path = string.Empty });
        await Task.Delay(20);
        Assert.True(view.ShowImplementPlanButton);
    }

    [Fact]
    public async Task ThePlanSwitchFollowsWhatTheServerTellsAndGoesBackWhenItRefuses()
    {
        WorkspaceViewModel view = await Started();

        Tell(new RemoteEvent { WorkspaceId = workspace.Id, Kind = RemoteEventKind.PlanningChanged, Planning = true });
        Assert.Equal("Plan", view.Chat.PlanningLabel);

        connection.Setup(x => x.SetPlanning(workspace.Id, false, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The workspace is gone."));
        await view.Chat.SetPlanning(false);

        Assert.True(view.Chat.IsPlanning);
        Assert.Equal("The workspace is gone.", view.Chat.Error);
    }

    [Fact]
    public async Task LoopEditor_KeepsTheLoopInPlanMode()
    {
        LoopInfo loop = new() { Settings = new LoopSettings { Prompt = PlanMode.Mark("look for ideas", true), IntervalSeconds = 600 }, StartedAt = DateTimeOffset.UtcNow };
        connection.Setup(x => x.GetLoop(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(loop);
        WorkspaceViewModel view = await Started();
        await view.LoopEditor.Open();

        view.LoopEditor.SaveCommand.Execute(null);
        await Task.Delay(20);

        connection.Verify(x => x.UpdateLoop(workspace.Id, It.Is<LoopSettings>(settings => settings.Prompt == loop.Settings.Prompt), loop.StartedAt, It.IsAny<CancellationToken>()), Times.Once);
    }

    private async Task<WorkspaceViewModel> Started(bool planning = false)
    {
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [], IsPlanning = planning });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main" });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        WorkspaceViewModel view = new(connection.Object, workspace);
        await view.Start();
        await Task.Delay(20);
        return view;
    }

    private void Files(string name) => connection.Setup(x => x.ListFiles(workspace.Id, string.Empty, false, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = name, Path = name, IsFolder = false }] });

    private void Tell(RemoteEvent remoteEvent) => connection.Raise(x => x.EventReceived += null, remoteEvent);
}
