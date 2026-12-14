namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class HomeViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo first = new() { Id = Guid.NewGuid(), Folder = "/work/a" };

    private readonly WorkspaceInfo second = new() { Id = Guid.NewGuid(), Folder = "/work/b" };

    private readonly HomeViewModel model;

    public HomeViewModelTests()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second));
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        model = new HomeViewModel(connection.Object);
    }

    private WorkspaceCatalog Catalog(WorkspaceGroup[] groups, params WorkspaceInfo[] workspaces) => new() { Groups = groups, Workspaces = workspaces };

    private void State(WorkspaceInfo workspace, WorkspaceState state) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = workspace.Id, State = state });

    private string[] Rows() => [.. model.Entries.Select(entry => $"{new string('>', entry.Depth)}{(entry.IsGroup ? entry.Group!.Name : entry.Workspace!.Name)}{(entry.IsWorking ? "*" : string.Empty)}")];

    [Fact]
    public async Task WorkingWorkspaces_AreMarkedAndSortedToTheTopOfTheirOwnGroup()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "G" };
        DateTimeOffset now = DateTimeOffset.UtcNow;
        WorkspaceInfo recent = new() { Id = Guid.NewGuid(), Folder = "/work/recent", LastUpdated = now };
        WorkspaceInfo looping = new() { Id = Guid.NewGuid(), Folder = "/work/looping", LastUpdated = now.AddHours(-1) };
        WorkspaceInfo old = new() { Id = Guid.NewGuid(), Folder = "/work/old", LastUpdated = now.AddHours(-2) };
        WorkspaceInfo grouped = new() { Id = Guid.NewGuid(), Folder = "/work/grouped", LastUpdated = now, GroupId = group.Id };
        WorkspaceInfo busy = new() { Id = Guid.NewGuid(), Folder = "/work/busy", LastUpdated = now.AddHours(-3), GroupId = group.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([group], recent, looping, old, grouped, busy) with { Busy = [busy.Id], Looping = [looping.Id] });

        await model.Start(focusFirst: false);
        model.SelectedEntry = model.Entries[0];

        Assert.Equal(["G*", ">busy*", ">grouped", "looping", "recent", "old"], Rows());

        State(old, WorkspaceState.Working);

        Assert.Equal(["G*", ">busy*", ">grouped", "old*", "looping", "recent"], Rows());

        State(looping, WorkspaceState.Canceling);

        Assert.Equal(["G*", ">busy*", ">grouped", "looping*", "old*", "recent"], Rows());

        State(old, WorkspaceState.Ready);
        State(looping, WorkspaceState.Ready);
        State(busy, WorkspaceState.Ready);

        Assert.Equal(["G", ">grouped", ">busy", "looping", "recent", "old"], Rows());
    }

    private string[] RunningRows() => [.. model.Running.Select(entry => $"{entry.Workspace!.Name}{(entry.IsFocused ? "!" : string.Empty)}")];

    [Fact]
    public async Task Running_HasEveryWorkingWorkspaceWhereverItIsWhileTheTreeKeepsItsRows()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "G" };
        WorkspaceGroup inner = new() { Id = Guid.NewGuid(), Name = "Inner", ParentId = group.Id };
        DateTimeOffset now = DateTimeOffset.UtcNow;
        WorkspaceInfo loose = new() { Id = Guid.NewGuid(), Folder = "/work/loose", LastUpdated = now };
        WorkspaceInfo deep = new() { Id = Guid.NewGuid(), Folder = "/work/deep", LastUpdated = now.AddHours(-1), GroupId = inner.Id };
        WorkspaceInfo looping = new() { Id = Guid.NewGuid(), Folder = "/work/looping", LastUpdated = now.AddHours(-2) };
        WorkspaceInfo resting = new() { Id = Guid.NewGuid(), Folder = "/work/resting", LastUpdated = now };
        WorkspaceInfo parent = new() { Id = Guid.NewGuid(), Folder = "/work/parent", LastUpdated = now.AddHours(-3) };
        WorkspaceInfo side = new() { Id = Guid.NewGuid(), Folder = "/sessions/side", Side = new SideSession { ParentId = parent.Id, Name = "side", State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files } };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([group, inner], loose, deep, looping, resting, parent) with { Sessions = [side], Busy = [deep.Id, loose.Id, side.Id], Looping = [looping.Id] });
        List<string?> raised = [];
        model.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        await model.Start(focusFirst: false);

        // Its group is closed, its side session works for a workspace, and a loop between its runs does not count.
        Assert.Equal(["loose", "deep", "parent"], RunningRows());
        Assert.True(model.HasRunning);
        Assert.Contains(nameof(HomeViewModel.HasRunning), raised);
        Assert.All(model.Running, entry => Assert.Equal((true, 0), (entry.IsWorking, entry.Depth)));
        Assert.Equal(["G*", "looping", "loose*", "parent*", "resting"], Rows().OrderBy(row => row, StringComparer.Ordinal));

        // The one a loop runs in comes first while it works.
        State(looping, WorkspaceState.Working);
        Assert.Equal(["looping", "loose", "deep", "parent"], RunningRows());
        Assert.True(model.Running[0].IsLooping);

        DrawerEntry kept = model.Running[0];
        State(resting, WorkspaceState.Managing);
        Assert.Equal(["looping", "loose", "resting", "deep", "parent"], RunningRows());
        Assert.Same(kept, model.Running[0]);

        foreach (WorkspaceInfo workspace in new[] { looping, resting, loose, deep, side })
        {
            State(workspace, WorkspaceState.Ready);
        }

        Assert.Empty(model.Running);
        Assert.False(model.HasRunning);
    }

    [Theory]
    [InlineData("", new[] { "alpha", "beta", "gamma" })]
    [InlineData("ALPH", new[] { "alpha" })]
    [InlineData("/elsewhere/", new[] { "gamma" })]
    [InlineData("team", new[] { "beta" })]
    [InlineData("nothing", new string[0])]
    public async Task Running_IsNarrowedByTheFilterAsTheTreeIs(string filter, string[] shown)
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Team" };
        WorkspaceGroup inner = new() { Id = Guid.NewGuid(), Name = "Inner", ParentId = group.Id };
        WorkspaceInfo alpha = new() { Id = Guid.NewGuid(), Folder = "/work/alpha" };
        WorkspaceInfo beta = new() { Id = Guid.NewGuid(), Folder = "/work/beta", GroupId = inner.Id };
        WorkspaceInfo gamma = new() { Id = Guid.NewGuid(), Folder = "/elsewhere/gamma" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([group, inner], alpha, beta, gamma) with { Busy = [alpha.Id, beta.Id, gamma.Id] });
        await model.Start(focusFirst: false);

        model.Filter = filter;

        Assert.Equal(shown, RunningRows().Order(StringComparer.Ordinal));
        Assert.Equal(shown.Length > 0, model.HasRunning);
    }

    [Fact]
    public async Task TheDrawer_CannotBeClosedWhileNoWorkspaceIsOpen()
    {
        await model.Start(focusFirst: false);

        Assert.Null(model.Selected);
        Assert.True(model.IsDrawerOpen);

        model.IsDrawerOpen = false;
        model.ToggleDrawerCommand.Execute(null);
        model.ToggleDrawerCommand.Execute(null);

        Assert.True(model.IsDrawerOpen);

        model.Selected = first;

        Assert.False(model.IsDrawerOpen);

        model.ToggleDrawerCommand.Execute(null);

        Assert.True(model.IsDrawerOpen);

        model.Selected = null;
        model.IsDrawerOpen = false;

        Assert.True(model.IsDrawerOpen);
    }

    [Fact]
    public async Task Knows_TellsWhetherTheServerHasTheWorkspace()
    {
        await model.Start();

        Assert.True(model.Knows(first.Id));
        Assert.False(model.Knows(Guid.NewGuid()));
    }

    [Fact]
    public async Task Running_MarksTheFocusedWorkspaceAndTappingARowFocusesItAndClosesTheDrawer()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second) with { Busy = [first.Id, second.Id] });
        await model.Start(first.Id);
        Assert.Equal(["a!", "b"], RunningRows());
        model.IsDrawerOpen = true;

        model.ShowTopRowCommand.Execute(model.Running[1]);

        Assert.Equal((second.Id, false), (model.Selected!.Id, model.IsDrawerOpen));
        Assert.Equal(["a", "b!"], RunningRows());
        // The list below keeps its own row of the focused workspace selected.
        Assert.Same(model.Entries.Single(entry => entry.Workspace!.Id == second.Id), model.SelectedEntry);

        model.IsDrawerOpen = true;
        model.ShowTopRowCommand.Execute(model.Running[1]);

        Assert.Equal((second.Id, false), (model.Selected!.Id, model.IsDrawerOpen));
    }

    private void Finished(WorkspaceInfo workspace, DateTimeOffset? at) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.FinishedChanged, WorkspaceId = workspace.Id, Time = at });

    private FinishedWorkspace Done(WorkspaceInfo workspace, int minutesAgo) => new() { WorkspaceId = workspace.Id, At = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo) };

    private string[] TopRows() => [.. model.Completed.Concat(model.Running).Select(entry => $"{entry.Workspace!.Name}{(entry.IsFinished ? " done" : entry.IsWorking ? " working" : string.Empty)}{(entry.IsFocused ? "!" : string.Empty)}")];

    private void Opened(Guid id, int times) => connection.Verify(x => x.MarkOpened(id, It.IsAny<CancellationToken>()), Times.Exactly(times));

    [Fact]
    public async Task Finished_StayInTheCompletedSectionTheLatestFirstUntilTheyWorkAgain()
    {
        WorkspaceInfo third = new() { Id = Guid.NewGuid(), Folder = "/work/c" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second, third) with { Busy = [third.Id], Finished = [Done(second, 1), Done(first, 5)] });

        List<string?> raised = [];
        model.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        await model.Start(focusFirst: false);

        // The completed section comes first, so its rows lead here.
        Assert.Equal(["b done", "a done", "c working"], TopRows());
        Assert.Equal((2, 1), (model.Completed.Count, model.Running.Count));
        Assert.Equal((true, true, true), (model.HasCompleted, model.HasRunning, model.HasTopSections));
        Assert.Contains(nameof(HomeViewModel.HasCompleted), raised);
        Assert.Contains(nameof(HomeViewModel.HasTopSections), raised);
        Assert.StartsWith("Completed - ", model.Completed[0].Detail);
        Assert.All(model.Completed, entry => Assert.False(entry.IsWorking));
        // The tree shows them as any workspace that does not work.
        Assert.All(model.Entries, entry => Assert.False(entry.IsFinished));

        State(third, WorkspaceState.Ready);
        Assert.Equal((true, false, true), (model.HasCompleted, model.HasRunning, model.HasTopSections));

        Finished(third, DateTimeOffset.UtcNow);
        Assert.Equal(["c done", "b done", "a done"], TopRows());

        State(first, WorkspaceState.Working);
        Assert.Equal(["c done", "b done", "a working"], TopRows());
        Finished(first, null);
        State(first, WorkspaceState.Ready);
        Assert.Equal(["c done", "b done"], TopRows());

        State(first, WorkspaceState.Working);
        Finished(third, null);
        Finished(second, null);
        Assert.Equal((false, true, true), (model.HasCompleted, model.HasRunning, model.HasTopSections));

        State(first, WorkspaceState.Ready);
        Assert.Equal((false, false, false), (model.HasCompleted, model.HasRunning, model.HasTopSections));
        Opened(second.Id, 0);
    }

    [Fact]
    public async Task Finished_AreMarkedAsOpenedOnceTheirWorkspaceIsFocused()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second) with { Finished = [Done(first, 1), Done(second, 2)] });
        await model.Start(focusFirst: false);
        Opened(first.Id, 0);

        model.ShowTopRowCommand.Execute(model.Completed[0]);

        Opened(first.Id, 1);
        Assert.Equal(["b done"], TopRows());

        model.IsDrawerOpen = true;
        model.SelectedEntry = model.Entries.Single(entry => entry.Workspace!.Id == second.Id);

        Opened(second.Id, 1);
        Assert.Empty(TopRows());
    }

    [Theory]
    [InlineData("on screen", false)]
    [InlineData("drawer open", true)]
    [InlineData("covered", true)]
    [InlineData("in the background", true)]
    public async Task Finished_TheFocusedWorkspaceCountsAsOpenedOnlyWhileItIsToBeSeen(string how, bool stays)
    {
        await model.Start(first.Id);
        model.IsDrawerOpen = how == "drawer open";
        model.IsOnScreen = how != "covered";
        model.IsInFront = how != "in the background";

        Finished(first, DateTimeOffset.UtcNow);

        Assert.Equal(stays ? ["a done!"] : [], TopRows());
        Opened(first.Id, stays ? 0 : 1);

        model.IsDrawerOpen = false;
        model.IsOnScreen = true;
        model.IsInFront = true;

        Assert.Empty(TopRows());
        Opened(first.Id, 1);
    }

    [Fact]
    public async Task Finished_ReadingTheListAgainWithTheDrawerOpenDoesNotCountAsOpeningTheFocusedWorkspace()
    {
        await model.Start(first.Id);
        model.IsDrawerOpen = true;
        Finished(first, DateTimeOffset.UtcNow);
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second) with { Finished = [Done(first, 1)] });
        connection.Setup(x => x.ShiftGroup(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Moving a group reads the list again, which closes the drawer for a moment behind the scenes.
        model.ShiftGroupUpCommand.Execute(new WorkspaceGroup { Id = Guid.NewGuid(), Name = "G" });
        await Task.Delay(50);

        Assert.Equal((true, first.Id), (model.IsDrawerOpen, model.Selected!.Id));
        Assert.Equal(["a done!"], TopRows());
        Opened(first.Id, 0);
    }

    [Fact]
    public async Task Finished_ThatTheServerCouldNotBeToldOfIsToldAgainOnceTheListSaysSoAgain()
    {
        connection.Setup(x => x.MarkOpened(first.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("down"));
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second) with { Finished = [Done(first, 1)] });
        await model.Start(first.Id);
        Assert.Empty(TopRows());
        Opened(first.Id, 1);

        connection.Raise(x => x.Reconnected += null);
        await Task.Delay(50);

        Assert.Empty(TopRows());
        Opened(first.Id, 2);
    }

    [Fact]
    public async Task Finished_WhatIsHeardWhileTheListIsOnItsWayIsNewerThanTheList()
    {
        TaskCompletionSource<WorkspaceCatalog> slow = new();
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).Returns(slow.Task);
        Task starting = model.Start(focusFirst: false);

        Finished(first, null);
        Finished(second, DateTimeOffset.UtcNow);
        slow.SetResult(Catalog([], first, second) with { Finished = [Done(first, 1)] });
        await starting;

        Assert.Equal(["b done"], TopRows());
    }

    [Fact]
    public async Task WorkingWorkspaces_SayWhatTheyTakeWhileTheListShowsWithoutReplacingTheirRows()
    {
        ResourceUsage taken = new() { Memory = 3L * 512 * 1024 * 1024, Cpu = 35.2, Processes = 4 };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second) with { Busy = [first.Id] });
        connection.Setup(x => x.GetResources(It.IsAny<CancellationToken>())).ReturnsAsync(new ResourceReport
        {
            Supported = true,
            Workspaces =
            [
                new WorkspaceResources { Id = first.Id, Name = "a", IsWorking = true, Total = taken },
                new WorkspaceResources { Id = second.Id, Name = "b", Total = taken }
            ]
        });
        await model.Start(focusFirst: false);
        model.IsDrawerOpen = false;
        connection.Verify(x => x.GetResources(It.IsAny<CancellationToken>()), Times.AtMostOnce);
        DrawerEntry[] before = [.. model.Entries];

        model.IsDrawerOpen = true;

        Assert.Equal(["1.5 GB · 35% CPU", string.Empty], model.Entries.Select(entry => entry.Resources!.Text).ToList());
        Assert.Equal(before.Length, model.Entries.Count);
        Assert.All(before.Zip(model.Entries), pair => Assert.Same(pair.First, pair.Second));

        model.IsDrawerOpen = false;

        Assert.All(model.Entries, entry => Assert.False(entry.Resources!.HasText));
    }

    [Fact]
    public async Task Resources_ListTheFocusedWorkspaceAndAreReadWhileItsSettingsShowTheOpenSection()
    {
        connection.Setup(x => x.GetResources(It.IsAny<CancellationToken>())).ReturnsAsync(new ResourceReport { Supported = true });
        await model.Start(first.Id);
        model.IsDrawerOpen = false;
        connection.Invocations.Clear();

        model.Resources.IsExpanded = true;

        Assert.Equal(first.Id, model.Resources.Workspace);
        connection.Verify(x => x.GetResources(It.IsAny<CancellationToken>()), Times.Never);

        model.Active!.ToggleSettingsCommand.Execute(null);

        connection.Verify(x => x.GetResources(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Null(model.Resources.Notice);

        model.Active.ToggleSettingsCommand.Execute(null);

        Assert.Equal("Reading…", model.Resources.Notice);
        model.Selected = model.Entries.Select(entry => entry.Workspace).First(workspace => workspace?.Id == second.Id);
        Assert.Equal(second.Id, model.Resources.Workspace);
    }

    [Fact]
    public async Task GroupsHoldingAWorkingWorkspace_AreMarkedHoweverDeepAndKeepTheirOrder()
    {
        WorkspaceGroup quiet = new() { Id = Guid.NewGuid(), Name = "Quiet" };
        WorkspaceGroup outer = new() { Id = Guid.NewGuid(), Name = "Outer" };
        WorkspaceGroup inner = new() { Id = Guid.NewGuid(), Name = "Inner", ParentId = outer.Id };
        WorkspaceInfo deep = new() { Id = Guid.NewGuid(), Folder = "/work/deep", GroupId = inner.Id };
        WorkspaceInfo calm = new() { Id = Guid.NewGuid(), Folder = "/work/calm", GroupId = quiet.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([quiet, outer, inner], deep, calm) with { Busy = [deep.Id] });

        await model.Start(focusFirst: false);

        Assert.Equal(["Quiet", "Outer*"], Rows());

        model.SelectedEntry = model.Entries[1];

        Assert.Equal(["Quiet", "Outer*", ">Inner*"], Rows());

        State(deep, WorkspaceState.Ready);

        Assert.Equal(["Quiet", "Outer", ">Inner"], Rows());

        State(calm, WorkspaceState.Managing);

        Assert.Equal(["Quiet*", "Outer", ">Inner"], Rows());
    }

    [Fact]
    public async Task AStateHeardWhileTheListWasOnItsWay_WinsOverWhatTheListSays()
    {
        TaskCompletionSource<WorkspaceCatalog> listing = new();
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).Returns(listing.Task);
        Task starting = model.Start(focusFirst: false);

        State(first, WorkspaceState.Ready);
        State(second, WorkspaceState.Working);
        listing.SetResult(Catalog([], first, second) with { Busy = [first.Id] });
        await starting;

        Assert.Equal(["b*", "a"], Rows());
    }

    [Fact]
    public async Task ALoopOrAWaitHeardWhileTheListWasOnItsWay_WinsOverWhatTheListSays()
    {
        TaskCompletionSource<WorkspaceCatalog> listing = new();
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).Returns(listing.Task);
        Task starting = model.Start(focusFirst: false);

        Looping(first, true);
        Looping(second, false);
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = first.Id, Queue = new QueueStatus { Position = 1, Text = "x" } });
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = second.Id });
        listing.SetResult(Catalog([], first, second) with { Looping = [second.Id], Queued = [second.Id] });
        await starting;

        Assert.Equal([("a", true, true), ("b", false, false)], model.Entries.Select(entry => (entry.Workspace!.Name, entry.IsLooping, entry.IsQueued)).Order());
    }

    [Fact]
    public async Task ALoopHeardOfWhileAListWasOnItsWay_StillWinsWhenAnotherListWasAskedForMeanwhile()
    {
        await model.Start(focusFirst: false);
        TaskCompletionSource<WorkspaceCatalog> earlier = new();
        TaskCompletionSource<WorkspaceCatalog> later = new();
        connection.SetupSequence(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).Returns(earlier.Task).Returns(later.Task);
        Task first1 = model.Start(focusFirst: false);

        // The loop ends after the first list was made, and a second is asked for before the first arrives.
        Looping(first, false);
        Task second1 = model.Start(focusFirst: false);
        earlier.SetResult(Catalog([], first, second) with { Looping = [first.Id] });
        await first1;

        Assert.DoesNotContain(model.Entries, entry => entry.IsLooping);

        later.SetResult(Catalog([], first, second));
        await second1;

        Assert.DoesNotContain(model.Entries, entry => entry.IsLooping);
    }

    [Fact]
    public async Task ALoopReadThatArrivesAfterALaterOne_IsNotTaken()
    {
        TaskCompletionSource<LoopInfo?> earlier = new();
        connection.SetupSequence(x => x.GetLoop(first.Id, It.IsAny<CancellationToken>())).Returns(earlier.Task).ReturnsAsync((LoopInfo?)null);
        await model.Start();

        // A new connection reads it again, and that answer, that no loop runs any more, comes first.
        connection.Raise(x => x.Reconnected += null);
        await Task.Delay(50);
        earlier.SetResult(new LoopInfo { Settings = new LoopSettings { Prompt = "stale" }, StartedAt = DateTimeOffset.UnixEpoch });
        await Task.Delay(50);

        Assert.False(model.Active!.IsLooping);
    }

    [Fact]
    public async Task CancellingALoop_NamesTheOneThatIsShown()
    {
        await model.Start();
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = first.Id, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "go" }, StartedAt = startedAt } });

        model.Active!.CancelLoopCommand.Execute(null);

        connection.Verify(x => x.CancelLoop(first.Id, startedAt, It.IsAny<CancellationToken>()), Times.Once);

        // What is shown goes only by what the server tells.
        Assert.True(model.Active.IsLooping);
        Looping(first, false);
        Assert.Equal((false, false), (model.Active.IsLooping, model.Active.ShowCancelLoopButton));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALoopHeardOfWhileTheLoopWasRead_WinsOverWhatWasRead(bool runs)
    {
        TaskCompletionSource<LoopInfo?> reading = new();
        connection.Setup(x => x.GetLoop(first.Id, It.IsAny<CancellationToken>())).Returns(reading.Task);
        await model.Start();
        await Task.Delay(50);

        Looping(first, runs);
        reading.SetResult(runs ? null : new LoopInfo { Settings = new LoopSettings { Prompt = "stale" }, StartedAt = DateTimeOffset.UnixEpoch });
        await Task.Delay(50);

        Assert.Equal(runs, model.Active!.IsLooping);
    }

    [Fact]
    public async Task SwitchingToAnotherWorkspace_ClosesWhatIsOpenAboutTheOneLeft()
    {
        await model.Start();
        WorkspaceViewModel left = model.Active!;
        left.SendOptions.IsOpen = true;
        left.LoopEditor.IsOpen = true;

        model.Selected = second;

        Assert.NotSame(left, model.Active);
        Assert.Equal((false, false), (left.SendOptions.IsOpen, left.LoopEditor.IsOpen));
    }

    [Fact]
    public async Task SwitchingToAnotherWorkspace_AppliesTheSettingsEditsOfTheOneLeft()
    {
        connection.Setup(x => x.GetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.SetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, WorkspaceSettings given, CancellationToken _) => given);
        await model.Start();
        model.Active!.Settings.IsSandboxed = true;

        model.Selected = second;

        await Task.Delay(300);
        connection.Verify(x => x.SetWorkspaceSettings(first.Id, It.Is<WorkspaceSettings>(sent => sent.IsSandboxed), It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.SetWorkspaceSettings(second.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MovingTheWorkspaceToAFolder_AppliesTheSettingsEditsFirst()
    {
        connection.Setup(x => x.GetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.SetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, WorkspaceSettings given, CancellationToken _) => given);
        await model.Start();
        model.Active!.Settings.IsSandboxed = true;
        WorkspaceInfo? requested = null;
        model.MoveWorkspaceRequested += workspace => requested = workspace;

        model.MoveWorkspaceToFolderCommand.Execute(null);
        for (int attempt = 0; attempt < 500 && requested is null; attempt++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(first, requested);
        connection.Verify(x => x.SetWorkspaceSettings(first.Id, It.Is<WorkspaceSettings>(sent => sent.IsSandboxed), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task MovingTheWorkspaceToAFolder_WaitsForTheEditsToBeAcceptedAndDoesNotMoveWhenTheyAreNot()
    {
        connection.Setup(x => x.GetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.SetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("refused"));
        await model.Start();
        model.Active!.Settings.IsSandboxed = true;
        bool requested = false;
        model.MoveWorkspaceRequested += _ => requested = true;

        model.MoveWorkspaceToFolderCommand.Execute(null);
        await Task.Delay(300);

        Assert.False(requested);
        Assert.Equal("refused", model.Active.Settings.Error);
    }

    [Fact]
    public async Task Start_ListsWorkspacesAndFocusesFirst()
    {
        await model.Start();

        Assert.Equal([first, second], model.Entries.Select(entry => entry.Workspace));
        Assert.Equal(first, model.Selected);
        Assert.Equal("a", model.Title);
        Assert.NotNull(model.Active);
        Assert.False(model.IsDrawerOpen);
        Assert.Equal(first, model.SelectedEntry?.Workspace);
    }

    [Fact]
    public async Task Filter_KeepsMatchingWorkspacesWithTheirGroupsAndOpensCollapsedGroups()
    {
        WorkspaceGroup clients = new() { Id = Guid.NewGuid(), Name = "Clients" };
        WorkspaceGroup empty = new() { Id = Guid.NewGuid(), Name = "Empty" };
        WorkspaceInfo acme = new() { Id = Guid.NewGuid(), Folder = "/work/acme", GroupId = clients.Id };
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/other", GroupId = clients.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([clients, empty], acme, other, first));
        await model.Start();

        model.Filter = "ACM";

        Assert.Equal([(object)clients, acme], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));

        model.Filter = "client";

        Assert.Equal([(object)clients, acme, other], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));

        model.Filter = "/work/a";

        Assert.Equal([(object)clients, acme, first], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));

        model.Filter = "nothing";

        Assert.Empty(model.Entries);

        model.Filter = " ";

        Assert.Equal([(object)clients, empty, first], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
        Assert.True(model.Entries[0].IsCollapsed);
    }

    private void Working(WorkspaceInfo workspace, bool working) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = working });

    private async Task<(HomeViewModel Model, Mock<IReadyNotifier> Notifier)> Notifying()
    {
        Mock<IReadyNotifier> notifier = new();
        HomeViewModel notifying = new(connection.Object, ClientLayout.Tabs, null, null, null, notifier.Object);
        await notifying.Start();
        return (notifying, notifier);
    }

    [Fact]
    public async Task Notifier_SaysTheWorkspaceIsReadyOnceWhenWorkThisClientGaveEnds()
    {
        (HomeViewModel notifying, Mock<IReadyNotifier> notifier) = await Notifying();
        notifying.Active!.Chat.Input = "do it";

        notifying.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);
        Working(first, true);
        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        Working(first, false);

        notifier.Verify(x => x.Notify(first.Id, "a"), Times.Once);

        Working(first, true);
        Working(first, false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task Keeper_HoldsTheAppFromSubmittingAPromptUntilTheWorkspaceIsReady()
    {
        Mock<IWorkKeeper> keeper = new();
        HomeViewModel keeping = new(connection.Object, ClientLayout.Tabs, null, null, null, null, keeper.Object);
        await keeping.Start();
        keeping.Active!.Chat.Input = "do it";

        keeping.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);
        keeper.Verify(x => x.Hold(first.Id, "a"), Times.Once);
        keeper.Verify(x => x.Release(It.IsAny<Guid>()), Times.Never);

        Working(first, true);
        keeper.Verify(x => x.Release(It.IsAny<Guid>()), Times.Never);
        Working(first, false);

        keeper.Verify(x => x.Release(first.Id), Times.Once);
    }

    [Fact]
    public async Task Keeper_LetsGoWhenThePromptCouldNotBeSentAndIgnoresWorkAnotherClientGave()
    {
        Mock<IWorkKeeper> keeper = new();
        HomeViewModel keeping = new(connection.Object, ClientLayout.Tabs, null, null, null, null, keeper.Object);
        await keeping.Start();
        Working(first, true);
        Working(first, false);
        keeper.Verify(x => x.Hold(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        connection.Setup(x => x.Prompt(first.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("refused"));
        keeping.Active!.Chat.Input = "do it";

        keeping.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);

        keeper.Verify(x => x.Hold(first.Id, "a"), Times.Once);
        keeper.Verify(x => x.Release(first.Id), Times.Once);
    }

    [Fact]
    public async Task Notifier_WithdrawsTheReadyNotificationOfAWorkspaceTheMomentItWorksAgainWhoeverGaveTheWork()
    {
        (HomeViewModel notifying, Mock<IReadyNotifier> notifier) = await Notifying();
        notifying.Active!.Chat.Input = "do it";
        notifying.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);
        Working(first, true);
        Working(first, false);
        notifier.Verify(x => x.Notify(first.Id, first.Name), Times.Once);
        notifier.Invocations.Clear();

        Working(first, true);

        notifier.Verify(x => x.Clear(first.Id), Times.Once);
        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);

        Working(first, false);

        notifier.Verify(x => x.Clear(first.Id), Times.Once);
        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    private void Looping(WorkspaceInfo workspace, bool looping) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id, Loop = looping ? new LoopInfo { Settings = new LoopSettings { Prompt = "check" }, StartedAt = DateTimeOffset.UnixEpoch } : null });

    [Fact]
    public async Task Notifier_WaitsThroughTheRunsOfALoopUntilTheLoopIsOver()
    {
        Mock<IWorkKeeper> keeper = new();
        Mock<IReadyNotifier> notifier = new();
        HomeViewModel notifying = new(connection.Object, ClientLayout.Tabs, null, null, null, notifier.Object, keeper.Object);
        await notifying.Start();
        Looping(first, true);
        notifying.Active!.Chat.Input = "do it";

        notifying.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);
        Working(first, true);
        Working(first, false);
        Working(first, true);
        Working(first, false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        keeper.Verify(x => x.Release(It.IsAny<Guid>()), Times.Never);
        Assert.True(notifying.IsNotifying);

        Looping(first, false);

        notifier.Verify(x => x.Notify(first.Id, "a"), Times.Once);
        keeper.Verify(x => x.Release(first.Id), Times.Once);
        Assert.False(notifying.CanNotify);
    }

    [Fact]
    public async Task Notifier_SpeaksOnceTheLastRunEndsWhenTheLoopIsOverWhileItStillWorks()
    {
        (HomeViewModel notifying, Mock<IReadyNotifier> notifier) = await Notifying();
        Looping(first, true);
        Working(first, true);
        notifying.ToggleNotifyCommand.Execute(null);

        Looping(first, false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);

        Working(first, false);

        notifier.Verify(x => x.Notify(first.Id, "a"), Times.Once);
    }

    [Fact]
    public async Task NotifyButton_ShowsForWorkAnotherClientGaveAndTurnsItsNotificationOn()
    {
        Mock<IWorkKeeper> keeper = new();
        Mock<IReadyNotifier> notifier = new();
        HomeViewModel notifying = new(connection.Object, ClientLayout.Tabs, null, null, null, notifier.Object, keeper.Object);
        await notifying.Start();
        List<string?> changes = [];
        notifying.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        Assert.False(notifying.CanNotify);

        Working(first, true);

        Assert.True(notifying.CanNotify);
        Assert.False(notifying.IsNotifying);
        Assert.Equal("Notify me when this workspace is ready", notifying.NotifyTip);
        Assert.Contains(nameof(HomeViewModel.CanNotify), changes);
        keeper.Verify(x => x.Hold(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);

        notifying.ToggleNotifyCommand.Execute(null);

        Assert.True(notifying.IsNotifying);
        Assert.StartsWith("You will be notified", notifying.NotifyTip);
        keeper.Verify(x => x.Hold(first.Id, "a"), Times.Once);

        Working(first, false);

        notifier.Verify(x => x.Notify(first.Id, "a"), Times.Once);
        keeper.Verify(x => x.Release(first.Id), Times.Once);
        Assert.False(notifying.CanNotify);
        Assert.False(notifying.IsNotifying);
    }

    [Fact]
    public async Task NotifyButton_TurnsOffTheNotificationOfAPromptSentFromThisClient()
    {
        Mock<IWorkKeeper> keeper = new();
        Mock<IReadyNotifier> notifier = new();
        HomeViewModel notifying = new(connection.Object, ClientLayout.Tabs, null, null, null, notifier.Object, keeper.Object);
        await notifying.Start();
        notifying.Active!.Chat.Input = "do it";
        notifying.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);
        Working(first, true);
        Assert.True(notifying.IsNotifying);

        notifying.ToggleNotifyCommand.Execute(null);

        Assert.True(notifying.CanNotify);
        Assert.False(notifying.IsNotifying);
        keeper.Verify(x => x.Release(first.Id), Times.Once);

        Working(first, false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task NotifyButton_BelongsToTheFocusedWorkspaceAndWaitsWithItWhileAnotherIsFocused()
    {
        (HomeViewModel notifying, Mock<IReadyNotifier> notifier) = await Notifying();
        Working(first, true);
        notifying.ToggleNotifyCommand.Execute(null);

        notifying.Selected = notifying.Entries.Select(entry => entry.Workspace).First(workspace => workspace?.Id == second.Id);

        Assert.False(notifying.CanNotify);

        Working(first, false);

        notifier.Verify(x => x.Notify(first.Id, "a"), Times.Once);
    }

    [Fact]
    public async Task NotifyButton_ShowsWhileWorkWaitsInTheQueueAndBetweenTheRunsOfALoop()
    {
        (HomeViewModel notifying, _) = await Notifying();

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = first.Id, Queue = new QueueStatus { Position = 1 } });

        Assert.True(notifying.CanNotify);

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = first.Id });

        Assert.False(notifying.CanNotify);

        Looping(first, true);

        Assert.True(notifying.CanNotify);
    }

    [Fact]
    public async Task NotifyButton_IsNotOfferedByAClientThatCannotNotify()
    {
        await model.Start();

        Working(first, true);

        Assert.False(model.CanNotify);
    }

    [Fact]
    public async Task Notifier_KeepsWaitingForALoopWhenAFurtherPromptBetweenItsRunsCannotBeSent()
    {
        (HomeViewModel notifying, Mock<IReadyNotifier> notifier) = await Notifying();
        Looping(first, true);
        notifying.ToggleNotifyCommand.Execute(null);
        connection.Setup(x => x.Prompt(first.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("refused"));
        notifying.Active!.Chat.Input = "do it";

        notifying.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);

        Assert.True(notifying.IsNotifying);
        Looping(first, false);
        notifier.Verify(x => x.Notify(first.Id, "a"), Times.Once);
    }

    [Fact]
    public async Task Notifier_StaysQuietForWorkAnotherClientGave()
    {
        (_, Mock<IReadyNotifier> notifier) = await Notifying();

        Working(first, true);
        Working(first, false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Notifier_StaysQuietWhenThePromptCouldNotBeSent()
    {
        (HomeViewModel notifying, Mock<IReadyNotifier> notifier) = await Notifying();
        connection.Setup(x => x.Prompt(first.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("refused"));
        notifying.Active!.Chat.Input = "do it";

        notifying.Active.Chat.SendCommand.Execute(null);
        await Task.Delay(50);
        Working(first, true);
        Working(first, false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task StopAndCancel_AskFirstThenAskTheServerAndCloseWhenTheWorkEndsMeanwhile()
    {
        await model.Start();
        Working(first, true);
        Assert.True(model.BeginStopCommand.CanExecute(null));

        model.BeginStopCommand.Execute(null);
        Assert.True(model.IsStoppingWork);
        Assert.Equal("Keep Working", model.CancelEditText);
        connection.Verify(x => x.StopWorkspace(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        model.ConfirmHaltCommand.Execute(null);
        await Task.Delay(50);
        Assert.False(model.IsEditing);
        connection.Verify(x => x.StopWorkspace(first.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StopQuestion_ClosesWhenTheWorkEndsWhileItIsShowing()
    {
        await model.Start();
        Working(first, true);
        model.BeginStopCommand.Execute(null);
        Assert.True(model.IsStoppingWork);

        Working(first, false);

        Assert.False(model.IsEditing);
        Assert.False(model.BeginStopCommand.CanExecute(null));
    }

    [Fact]
    public async Task ARowsRename_RenamesThatWorkspaceAndLeavesTheFocusedOneWithTheListOpen()
    {
        await model.Start();
        model.IsDrawerOpen = true;
        connection.Setup(x => x.RenameWorkspace(second.Id, "renamed", It.IsAny<CancellationToken>())).ReturnsAsync(second with { Folder = "/work/renamed" });

        model.BeginRenameEntryCommand.Execute(new DrawerEntry { Workspace = second });

        Assert.Equal((true, "b", "b"), (model.IsRenaming, model.RenameText, model.EditedName));
        model.RenameText = "renamed";
        model.ConfirmRenameCommand.Execute(null);

        connection.Verify(x => x.RenameWorkspace(second.Id, "renamed", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal((first, true, false), (model.Selected, model.IsDrawerOpen, model.IsEditing));
    }

    [Fact]
    public async Task ARowsDelete_AsksAboutThatWorkspaceAndDeletesItLeavingTheFocusedOne()
    {
        WorkspaceInfo side = new() { Id = Guid.NewGuid(), Folder = "/sessions/side", Side = new SideSession { ParentId = second.Id, Name = "side", State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files } };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second) with { Sessions = [side] });
        await model.Start();
        model.IsDrawerOpen = true;
        model.DeleteFolder = false;

        model.BeginDeleteEntryCommand.Execute(new DrawerEntry { Workspace = second });

        Assert.Equal((true, "b", true, false, true), (model.IsDeleting, model.EditedName, model.HasEditedSideSessions, model.IsEditedIsolated, model.DeleteFolder));
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first));
        model.ConfirmDeleteCommand.Execute(null);

        connection.Verify(x => x.DeleteWorkspace(second.Id, true, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal((first, true, false), (model.Selected, model.IsDrawerOpen, model.IsEditing));
    }

    [Fact]
    public async Task ARowsRename_FocusesNoWorkspaceWhenNoneWas()
    {
        await model.Start(focusFirst: false);
        connection.Setup(x => x.RenameWorkspace(second.Id, "renamed", It.IsAny<CancellationToken>())).ReturnsAsync(second);

        model.BeginRenameEntryCommand.Execute(new DrawerEntry { Workspace = second });
        model.RenameText = "renamed";
        model.ConfirmRenameCommand.Execute(null);

        Assert.Equal(((WorkspaceInfo?)null, true, false), (model.Selected, model.IsDrawerOpen, model.IsEditing));
    }

    [Fact]
    public async Task ARowsActions_AreThoseOfAGroupWhenItIsOne()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "G" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([group], first, second));
        await model.Start();
        DrawerEntry row = model.Entries.First(entry => entry.IsGroup);

        model.BeginRenameEntryCommand.Execute(row);
        Assert.Equal((true, "G"), (model.IsRenamingGroup, model.EditedName));
        model.BeginMoveEntryCommand.Execute(row);
        Assert.Equal((true, "G"), (model.IsMovingGroup, model.EditedName));
        model.BeginDeleteEntryCommand.Execute(row);
        Assert.Equal((true, "G"), (model.IsDeletingGroup, model.EditedName));
    }

    [Fact]
    public async Task ADrawerRow_OffersActionsAsFarAsItsWorkspaceAllows()
    {
        await model.Start();
        DrawerEntry idle = model.Entries.First(entry => entry.Workspace == second);
        State(second, WorkspaceState.Working);
        DrawerEntry busy = model.Entries.First(entry => entry.Workspace == second);

        Assert.Equal((true, true, true, true), (model.OffersActions(idle), idle.ShowRename, idle.CanRename, idle.CanDelete));
        Assert.Equal((false, false), (busy.CanRename, busy.CanDelete));
        Assert.False((idle with { Workspace = second with { IsIsolated = true } }).ShowRename);
        Assert.Equal((false, true), ((idle with { DelegatedBy = "there" }).CanRename, (idle with { DelegatedBy = "there" }).CanDelete));
        Assert.False(model.OffersActions(new DrawerEntry { DelegatedTask = new SwarmTaskInfo { Id = Guid.NewGuid(), JobId = Guid.NewGuid(), Title = "t", State = SwarmTaskState.Running } }));

        connection.SetupGet(x => x.Guest).Returns(new GuestIdentity { WorkspaceId = first.Id, WorkspaceName = "a", Label = "g" });
        Assert.False(model.OffersActions(idle));
    }

    [Fact]
    public async Task Show_FocusesTheWorkspaceAndClosesTheDrawerAndDialogs()
    {
        await model.Start();
        model.IsDrawerOpen = true;
        model.BeginRenameCommand.Execute(null);

        await model.Show(second.Id);

        Assert.Equal(second, model.Selected);
        Assert.False(model.IsDrawerOpen);
        Assert.False(model.IsEditing);
    }

    [Fact]
    public async Task Show_ReadsTheWorkspacesAgainForOneItDoesNotKnowYet()
    {
        await model.Start();
        WorkspaceInfo added = new() { Id = Guid.NewGuid(), Folder = "/work/new" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second, added));

        await model.Show(added.Id);

        Assert.Equal(added, model.Selected);
    }

    private async Task Changed(WorkspaceCatalog catalog)
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(catalog);
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkspacesChanged, WorkspaceId = Guid.Empty });

        await Task.Delay(120);
    }

    [Fact]
    public async Task WorkspacesChanged_ShowsNewGroupsAndWorkspacesWithoutDisturbingTheOneOpen()
    {
        await model.Start();
        WorkspaceViewModel? open = model.Active;
        model.IsDrawerOpen = true;
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceInfo added = new() { Id = Guid.NewGuid(), Folder = "/work/new" };

        await Changed(Catalog([group], first with { GroupId = group.Id }, second, added));

        Assert.Equal([(object)group, second, added], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
        Assert.Same(open, model.Active);
        Assert.Equal(first.Id, model.Selected?.Id);
        Assert.True(model.IsDrawerOpen);
    }

    [Fact]
    public async Task WorkspacesChanged_ClearsTheViewWhenTheOpenWorkspaceWasDeletedElsewhere()
    {
        await model.Start();
        Assert.Equal(first, model.Selected);

        await Changed(Catalog([], second));

        Assert.Null(model.Selected);
        Assert.Null(model.Active);
        Assert.True(model.IsDrawerOpen);
        Assert.Equal([second], model.Entries.Select(entry => entry.Workspace));
    }

    [Fact]
    public async Task WorkspacesChanged_ReopensTheOpenWorkspaceWhenItWasRenamedOrReconfiguredElsewhere()
    {
        await model.Start();
        WorkspaceViewModel? old = model.Active;

        await Changed(Catalog([], first with { Folder = "/work/renamed" }, second));

        Assert.Equal("renamed", model.Title);
        Assert.NotSame(old, model.Active);
        Assert.Equal("/work/renamed", model.Active?.Workspace.Folder);

        WorkspaceViewModel? renamed = model.Active;
        await Changed(Catalog([], first with { Folder = "/work/renamed", Service = AiService.Codex }, second));

        Assert.NotSame(renamed, model.Active);
        Assert.Equal(AiService.Codex, model.Active?.Workspace.Service);
    }

    [Fact]
    public async Task WorkspacesChanged_ForgetsTheViewsOfWorkspacesThatWereDeleted()
    {
        await model.Start();
        model.Selected = second;
        model.Selected = first;

        await Changed(Catalog([], first));
        model.Selected = null;
        await Changed(Catalog([], first, second));
        model.Selected = second;

        Assert.Equal(second, model.Selected);
        Assert.Equal(second.Id, model.Active?.Workspace.Id);
    }

    [Fact]
    public async Task Reconnecting_ReadsTheWorkspacesAgainBecauseEventsWereMissed()
    {
        await model.Start();
        WorkspaceInfo added = new() { Id = Guid.NewGuid(), Folder = "/work/new" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second, added));

        connection.Raise(x => x.Reconnected += null);
        await Task.Delay(150);

        Assert.Contains(model.Entries, entry => entry.Workspace == added);
    }

    [Fact]
    public async Task WorkspacesChanged_UpdatesTheListInPlaceSoItsScrollPositionAndSelectionAreNotDisturbed()
    {
        WorkspaceInfo third = new() { Id = Guid.NewGuid(), Folder = "/work/c" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first, second, third));
        await model.Start();
        model.Selected = second;
        DrawerEntry[] before = [.. model.Entries];
        DrawerEntry? selectedBefore = model.SelectedEntry;
        List<string> collectionChanges = [];
        List<string> propertyChanges = [];
        model.Entries.CollectionChanged += (_, args) => collectionChanges.Add(args.Action.ToString());
        model.PropertyChanged += (_, args) => propertyChanges.Add(args.PropertyName ?? string.Empty);

        await Changed(Catalog([], first, second, third));

        Assert.Empty(collectionChanges);
        Assert.DoesNotContain(nameof(HomeViewModel.SelectedEntry), propertyChanges);
        Assert.Equal(before, model.Entries.ToArray());
        Assert.Same(selectedBefore, model.SelectedEntry);

        WorkspaceInfo added = new() { Id = Guid.NewGuid(), Folder = "/work/d" };
        collectionChanges.Clear();
        await Changed(Catalog([], first, second, third, added));

        Assert.Equal(["Add"], collectionChanges);
        Assert.Same(before[0], model.Entries[0]);
        Assert.Same(before[2], model.Entries[2]);
        Assert.Same(selectedBefore, model.SelectedEntry);

        Assert.Same(selectedBefore, model.SelectedEntry);
    }

    [Fact]
    public async Task NewGroup_AsksWhereToCreateItAndCreatesItThereAndOpensThatGroup()
    {
        WorkspaceGroup work = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceGroup inner = new() { Id = Guid.NewGuid(), Name = "Inner", ParentId = work.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([work, inner], first, second));
        connection.Setup(x => x.CreateGroup(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceGroup { Id = Guid.NewGuid(), Name = "New" });
        await model.Start();

        model.BeginNewGroupCommand.Execute(null);

        Assert.True(model.IsCreatingGroup);
        Assert.Equal(["Top level", "Work", "Work / Inner"], model.NewGroupParent.Choices.Select(choice => choice.Name));
        Assert.Null(model.NewGroupParent.GroupId);

        model.NewGroupParent.Selected = model.NewGroupParent.Choices[1];
        model.RenameText = "New";
        model.ConfirmNewGroupCommand.Execute(null);
        await Task.Delay(100);

        connection.Verify(x => x.CreateGroup("New", work.Id, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(model.Entries.First(entry => entry.Group == work).IsCollapsed);
    }

    [Fact]
    public async Task NewGroup_AtTheTopLevelIsTheDefault()
    {
        connection.Setup(x => x.CreateGroup(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceGroup { Id = Guid.NewGuid(), Name = "Top" });
        await model.Start();

        model.BeginNewGroupCommand.Execute(null);
        model.RenameText = "Top";
        model.ConfirmNewGroupCommand.Execute(null);
        await Task.Delay(100);

        connection.Verify(x => x.CreateGroup("Top", null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task FocusingAWorkspaceInACollapsedGroup_OpensTheGroupsAroundItSoItShows()
    {
        WorkspaceGroup work = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceGroup inner = new() { Id = Guid.NewGuid(), Name = "Inner", ParentId = work.Id };
        WorkspaceInfo deep = first with { GroupId = inner.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([work, inner], deep, second));
        await model.Start();
        Assert.Equal([(object)work, second], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));

        await model.Show(deep.Id);

        Assert.Equal([(object)work, inner, deep, second], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
        Assert.Equal(deep, model.SelectedEntry?.Workspace);
    }

    [Fact]
    public async Task Entries_OrderWorkspacesBySessionLastUpdateLatestFirstAndGroupsStayBeforeThem()
    {
        DateTimeOffset now = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
        WorkspaceInfo oldest = new() { Id = Guid.NewGuid(), Folder = "/work/zzz", LastUpdated = now.AddDays(-2) };
        WorkspaceInfo newest = new() { Id = Guid.NewGuid(), Folder = "/work/aaa", LastUpdated = now };
        WorkspaceInfo middle = new() { Id = Guid.NewGuid(), Folder = "/work/mmm", LastUpdated = now.AddDays(-1) };
        WorkspaceInfo unknown = new() { Id = Guid.NewGuid(), Folder = "/work/bbb" };
        WorkspaceGroup work = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceGroup sub = new() { Id = Guid.NewGuid(), Name = "Sub", ParentId = work.Id };
        WorkspaceInfo inWork = new() { Id = Guid.NewGuid(), Folder = "/work/in", GroupId = work.Id, LastUpdated = now.AddDays(-3) };
        WorkspaceInfo inWorkNewer = new() { Id = Guid.NewGuid(), Folder = "/work/out", GroupId = work.Id, LastUpdated = now.AddDays(-1) };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([work, sub], oldest, inWork, newest, middle, unknown, inWorkNewer));

        await model.Start();
        model.SelectedEntry = model.Entries[0];

        Assert.Equal([(object)work, sub, inWorkNewer, inWork, newest, middle, oldest, unknown], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
    }

    [Fact]
    public async Task Title_SaysWhenTheConnectionIsBeingReopened()
    {
        await model.Start();
        Assert.Equal("a", model.Title);

        connection.Raise(x => x.Lost += null);
        Assert.True(model.IsOffline);
        Assert.Equal("a (reconnecting…)", model.Title);

        connection.Raise(x => x.Reconnected += null);
        Assert.False(model.IsOffline);
        Assert.Equal("a", model.Title);
    }

    [Fact]
    public async Task Filter_IgnoresTapsOnGroupsSoTheirOpenStateIsKeptForWhenItIsCleared()
    {
        WorkspaceGroup clients = new() { Id = Guid.NewGuid(), Name = "Clients" };
        WorkspaceInfo acme = new() { Id = Guid.NewGuid(), Folder = "/work/acme", GroupId = clients.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([clients], acme, first));
        await model.Start();
        model.Filter = "acme";

        model.SelectedEntry = model.Entries.First(entry => entry.Group == clients);
        model.Filter = string.Empty;

        Assert.True(model.Entries.First(entry => entry.Group == clients).IsCollapsed);
        Assert.DoesNotContain(model.Entries, entry => entry.Workspace == acme);
    }

    [Fact]
    public async Task ShiftCommands_AskTheServerToMoveAGroupAndShowTheNewOrder()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceGroup other = new() { Id = Guid.NewGuid(), Name = "Play" };
        await model.Start();
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([other, group], second, first));

        model.ShiftGroupUpCommand.Execute(group);
        await Task.Delay(50);

        connection.Verify(x => x.ShiftGroup(group.Id, -1, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal([other, group, first, second], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));

        model.ShiftGroupDownCommand.Execute(group);

        connection.Verify(x => x.ShiftGroup(group.Id, 1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Start_WithoutFocusingFirst_StaysBlankWithTheDrawerOpen()
    {
        await model.Start(null, false);

        Assert.Equal([first, second], model.Entries.Select(entry => entry.Workspace));
        Assert.Null(model.Selected);
        Assert.Null(model.Active);
        Assert.True(model.IsDrawerOpen);
    }

    [Fact]
    public async Task Start_FocusesRequestedWorkspace()
    {
        await model.Start(second.Id);

        Assert.Equal(second, model.Selected);
    }

    [Fact]
    public async Task Start_WithNoWorkspaces_OpensDrawer()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([]));

        await model.Start();

        Assert.Null(model.Selected);
        Assert.True(model.IsDrawerOpen);
        Assert.False(model.HasSelection);
    }

    [Fact]
    public async Task Start_ShowsConnectionFailure()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("lost"));

        await model.Start();

        Assert.Equal("lost", model.Error);
    }

    [Fact]
    public async Task Selecting_SwitchesWorkspaceAndClosesDrawer()
    {
        await model.Start();
        model.IsDrawerOpen = true;

        model.Selected = second;

        Assert.Equal(second, model.Active?.Workspace);
        Assert.False(model.IsDrawerOpen);
    }

    [Fact]
    public async Task TappingAWorkspaceEntry_FocusesIt()
    {
        await model.Start();

        model.SelectedEntry = model.Entries.First(entry => entry.Workspace == second);

        Assert.Equal(second, model.Selected);
    }

    [Fact]
    public async Task Entries_ListGroupsFirstWithTheirWorkspacesThenUngrouped()
    {
        WorkspaceGroup work = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceInfo grouped = first with { GroupId = work.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([work], grouped, second));

        await model.Start();
        Assert.Equal([(object)work, second], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
        model.SelectedEntry = model.Entries[0];

        Assert.Equal(work, model.Entries[0].Group);
        Assert.Equal(grouped, model.Entries[1].Workspace);
        Assert.Equal(1, model.Entries[1].Depth);
        Assert.Equal(second, model.Entries[2].Workspace);
        Assert.Equal(0, model.Entries[2].Depth);
        Assert.Equal(second, model.Selected);
    }

    [Fact]
    public async Task TappingAGroupEntry_CollapsesAndExpandsIt()
    {
        WorkspaceGroup work = new() { Id = Guid.NewGuid(), Name = "Work" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([work], first with { GroupId = work.Id }, second));
        await model.Start();

        Assert.Equal(2, model.Entries.Count);
        Assert.True(model.Entries[0].IsCollapsed);
        Assert.StartsWith("▸", model.Entries[0].Text);

        model.SelectedEntry = model.Entries[0];
        Assert.Equal(3, model.Entries.Count);
        Assert.StartsWith("▾", model.Entries[0].Text);

        model.SelectedEntry = model.Entries[0];
        Assert.Equal(2, model.Entries.Count);
    }

    [Fact]
    public async Task Entries_NestGroupsRecursivelyWithSubgroupsBeforeWorkspaces()
    {
        WorkspaceGroup work = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceGroup inner = new() { Id = Guid.NewGuid(), Name = "Inner", ParentId = work.Id };
        WorkspaceGroup deepest = new() { Id = Guid.NewGuid(), Name = "Deepest", ParentId = inner.Id };
        WorkspaceInfo top = first with { GroupId = work.Id };
        WorkspaceInfo deep = second with { GroupId = deepest.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([work, inner, deepest], top, deep));

        await model.Start();
        model.SelectedEntry = model.Entries[0];
        model.SelectedEntry = model.Entries[1];
        model.SelectedEntry = model.Entries[2];

        Assert.Equal([(object)work, inner, deepest, deep, top], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
        Assert.Equal([0, 1, 2, 3, 1], model.Entries.Select(entry => entry.Depth));
        Assert.Equal(54, model.Entries[3].Indent.Left);

        model.SelectedEntry = model.Entries[1];
        Assert.Equal([(object)work, inner, top], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
    }

    [Fact]
    public async Task Entries_ShowWorkspacesWhoseGroupIsMissingAtTheTopLevel()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], first with { GroupId = Guid.NewGuid() }));

        await model.Start();

        Assert.Equal(0, Assert.Single(model.Entries).Depth);
    }

    [Fact]
    public async Task TopBar_TurnsAccentBlueWhileTheFocusedWorkspaceHasAiWorking()
    {
        await model.Start();
        List<string?> changed = [];
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        Assert.False(model.IsAiWorking);

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = first.Id, Working = true });
        Assert.True(model.IsAiWorking);
        Assert.Contains(nameof(HomeViewModel.IsAiWorking), changed);

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = second.Id, Working = false });
        Assert.True(model.IsAiWorking);

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = first.Id, Working = false });
        Assert.False(model.IsAiWorking);
    }

    [Fact]
    public async Task OpenedWorkspaces_StayOpenWhenYouLeaveReturnAndReload()
    {
        await model.Start();
        WorkspaceViewModel active = model.Active!;
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = first.Id, Working = true });

        model.Selected = second;
        model.Selected = first;
        Assert.Same(active, model.Active);
        Assert.True(model.Active!.IsAiWorking);

        await model.Start(first.Id);
        Assert.Same(active, model.Active);
        Assert.True(model.IsAiWorking);
    }

    [Fact]
    public async Task Start_StopsFollowingWorkspacesThatNoLongerExist()
    {
        await model.Start();
        WorkspaceViewModel gone = model.Active!;
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([], second));

        await model.Start();
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = first.Id, Working = true });

        Assert.False(gone.IsAiWorking);
        Assert.NotSame(gone, model.Active);
    }

    [Fact]
    public async Task Entries_PutWorkspacesThatLoopFirstInTheirListWithTheLoopFlagAndFollowTheLoopEvents()
    {
        DateTimeOffset now = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
        WorkspaceInfo newest = new() { Id = Guid.NewGuid(), Folder = "/work/aaa", LastUpdated = now };
        WorkspaceInfo older = new() { Id = Guid.NewGuid(), Folder = "/work/mmm", LastUpdated = now.AddDays(-1) };
        WorkspaceInfo oldest = new() { Id = Guid.NewGuid(), Folder = "/work/zzz", LastUpdated = now.AddDays(-2) };
        WorkspaceGroup work = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceInfo inWork = new() { Id = Guid.NewGuid(), Folder = "/work/in", GroupId = work.Id, LastUpdated = now };
        WorkspaceInfo inWorkLooping = new() { Id = Guid.NewGuid(), Folder = "/work/out", GroupId = work.Id, LastUpdated = now.AddDays(-5) };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(Catalog([work], newest, older, oldest, inWork, inWorkLooping) with { Looping = [oldest.Id, inWorkLooping.Id] });
        await model.Start();
        model.SelectedEntry = model.Entries[0];

        Assert.Equal([(object)work, inWorkLooping, inWork, oldest, newest, older], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
        Assert.Equal([inWorkLooping, oldest], model.Entries.Where(entry => entry.IsLooping).Select(entry => entry.Workspace));

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = older.Id, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "x", IntervalSeconds = 60 }, StartedAt = now } });

        Assert.Equal([(object)work, inWorkLooping, inWork, older, oldest, newest], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = older.Id, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "x", IntervalSeconds = 60 }, StartedAt = now, Runs = 2 } });
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = oldest.Id });

        Assert.Equal([(object)work, inWorkLooping, inWork, older, newest, oldest], model.Entries.Select(entry => (object?)entry.Group ?? entry.Workspace));
        Assert.Equal([older], model.Entries.Where(entry => entry.IsWorkspace && entry.IsLooping && entry.Depth == 0).Select(entry => entry.Workspace));
    }
}
