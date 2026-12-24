namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ChangeViewModelTests
{
    public ChangeViewModelTests()
    {
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
    }

    private readonly Mock<IServerConnection> connection = new();

    private readonly Guid mainId = Guid.NewGuid();

    private readonly Guid changeId = Guid.NewGuid();

    private SideSession Side => new() { ParentId = mainId, Name = "change", Title = "Add login" };

    private WorkspaceViewModel Change()
    {
        WorkspaceViewModel view = new(connection.Object, new WorkspaceInfo { Id = changeId, Folder = "/sessions/change", Tracking = TrackingMode.Managed, Side = Side });
        view.ShowSide(Side);
        return view;
    }

    private ChangeCycle Cycle(bool paused = false) => new() { Id = Guid.NewGuid(), Settings = new CycleSettings { Repeat = new LoopSettings { Prompt = "tidy up\nAttached file: /kept/0123abcd-a.txt", Condition = LoopCondition.Runs, Runs = 5 }, MaxWorking = 1 }, Created = 2, IsPaused = paused };

    [Theory]
    [InlineData(true, false, false, "The change is complete")]
    [InlineData(true, true, false, "The change is being merged")]
    [InlineData(false, false, true, "The change is closed")]
    public void AChangeThatIsOverTakesNothing(bool complete, bool merging, bool closed, string reason)
    {
        WorkspaceViewModel view = Change();
        view.Chat.Input = "more";

        view.ShowSide(Side with { IsComplete = complete, IsMerging = merging, IsClosed = closed });

        Assert.Equal((reason, false, false), (view.Chat.BlockReason, view.Chat.SendCommand.CanExecute(null), view.Chat.QueueCommand.CanExecute(null)));
        Assert.Equal(!merging && !closed, view.CanToggleComplete);
    }

    [Fact]
    public async Task CompletingAChangeThatLoopsAsksBeforeTheLoopIsCancelled()
    {
        WorkspaceViewModel view = Change();
        await view.Start();
        await Task.Delay(20);
        connection.Setup(x => x.SetChangeComplete(changeId, true, It.IsAny<CancellationToken>(), true)).ReturnsAsync(new WorkspaceInfo { Id = changeId, Folder = "/sessions/change" });
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = changeId, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "go on" }, StartedAt = DateTimeOffset.UnixEpoch } });

        view.ToggleCompleteCommand.Execute(null);

        Assert.True(view.AsksToEndLoop);
        connection.Verify(x => x.SetChangeComplete(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
        view.EndLoopCommand.Execute(null);
        Assert.False(view.AsksToEndLoop);
        connection.Verify(x => x.SetChangeComplete(changeId, true, It.IsAny<CancellationToken>(), true), Times.Once);
    }

    [Fact]
    public void TheMarksOfAChangeAreShownAndToggled()
    {
        WorkspaceViewModel view = Change();
        view.ShowSide(Side with { AutoMerge = true });

        view.ToggleAutoCompleteCommand.Execute(null);
        view.ToggleAutoMergeCommand.Execute(null);

        Assert.Equal((false, true), (view.IsAutoComplete, view.IsAutoMerge));
        connection.Verify(x => x.SetChangeAutoComplete(changeId, true, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.SetChangeAutoMerge(changeId, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void TheCyclesTellHowFarTheyAreAndAreAskedAboutBeforeTheyAreDeleted()
    {
        CyclesViewModel cycles = new(connection.Object, new WorkspaceInfo { Id = mainId, Folder = "/work/app", Tracking = TrackingMode.Managed });
        ChangeCycle cycle = Cycle(true);
        WorkspaceInfo Made(bool complete) => new() { Id = Guid.NewGuid(), Folder = "/sessions/made", Side = Side with { CycleId = cycle.Id, IsComplete = complete } };

        cycles.Show([cycle], [Made(false), Made(true)]);

        CycleRowViewModel row = Assert.Single(cycles.Rows);
        Assert.Equal(("tidy up", "Paused · 1 working · 1 complete · 2 of 5 started", "Resume"), (row.Prompt, row.Status, row.ToggleText));
        cycles.ToggleCommand.Execute(row);
        connection.Verify(x => x.SetCycleEnabled(mainId, cycle.Id, true, It.IsAny<CancellationToken>()), Times.Once);
        cycles.DeleteCommand.Execute(row);
        Assert.True(cycles.IsDeleting);
        connection.Verify(x => x.DeleteCycle(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        cycles.ConfirmDeleteCommand.Execute(null);
        connection.Verify(x => x.DeleteCycle(mainId, cycle.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task EditingACycleKeepsWhatIsAttachedToItsPrompt()
    {
        CyclesViewModel cycles = new(connection.Object, new WorkspaceInfo { Id = mainId, Folder = "/work/app", Tracking = TrackingMode.Managed });
        ChangeCycle cycle = Cycle();
        List<CycleSettings> saved = [];
        connection.Setup(x => x.SaveCycle(mainId, cycle.Id, It.IsAny<CycleSettings>(), It.IsAny<CancellationToken>())).Callback((Guid _, Guid? _, CycleSettings settings, CancellationToken _) => saved.Add(settings)).ReturnsAsync(new WorkspaceInfo { Id = mainId, Folder = "/work/app" });
        cycles.Show([cycle], []);

        cycles.EditCommand.Execute(cycles.Rows[0]);
        await Task.Delay(20);
        Assert.Equal(("tidy up", 1m, 5m), (cycles.PromptText, cycles.Editor.MaxWorking!.Value, cycles.Editor.Repeat.Runs!.Value));
        cycles.PromptText = "tidy more";
        cycles.Editor.MaxWorking = 2;
        cycles.SaveCommand.Execute(null);
        await Task.Delay(20);

        CycleSettings settings = Assert.Single(saved);
        Assert.Equal(("tidy more\nAttached file: /kept/0123abcd-a.txt", 2, 5), (settings.Repeat.Prompt, settings.MaxWorking!.Value, settings.Repeat.Runs!.Value));
        Assert.False(cycles.IsEditing);
    }
}
