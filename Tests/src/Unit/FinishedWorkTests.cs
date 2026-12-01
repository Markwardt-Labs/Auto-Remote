namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class FinishedWorkTests : IAsyncLifetime
{
    public FinishedWorkTests()
    {
        workspaces.Setup(x => x.All(It.IsAny<CancellationToken>())).ReturnsAsync(() => known);
        workspaces.Setup(x => x.Sides(It.IsAny<Guid?>())).Returns([]);
        workspaces.Setup(x => x.Sides(main.Id)).Returns(() => [(side, new StoredSideSession { ParentId = main.Id, Name = "side", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files, Root = "/sessions", Folder = "/sessions/side" })]);
        workspaces.Setup(x => x.GetSide(side)).Returns(() => new StoredSideSession { ParentId = main.Id, Name = "side", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files, Root = "/sessions", Folder = "/sessions/side" });
        agenda.Setup(x => x.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid id, CancellationToken _) => agendas.GetValueOrDefault(id) ?? new Agenda());
        loops.Setup(x => x.Get(It.IsAny<Guid>())).Returns((Guid id) => looping.Contains(id) ? new LoopInfo { Settings = new LoopSettings { Prompt = "x" }, StartedAt = DateTimeOffset.UtcNow } : null);
        guard.Setup(x => x.Get(It.IsAny<Guid>())).Returns((Guid id) => paused.Contains(id) ? new LimitPause { Window = "5 hours", PercentUsed = 99, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow } : null);
        events.Subscribe(remoteEvent =>
        {
            if (remoteEvent.Kind == RemoteEventKind.FinishedChanged)
            {
                lock (told)
                {
                    told.Add(remoteEvent);
                }
            }
        });
        activity = new WorkspaceActivity(events);
        known = [main, new WorkspaceInfo { Id = side, Folder = "/sessions/side" }];
    }

    private readonly TempFolder temp = new();

    private readonly CancellationTokenSource stopping = new();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IAgendaService> agenda = new();

    private readonly Mock<IWorkspaceLoops> loops = new();

    private readonly Mock<IWindowGuard> guard = new();

    private readonly EventHub events = new();

    private readonly WorkspaceActivity activity;

    private readonly WorkspaceInfo main = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly Guid side = Guid.NewGuid();

    private readonly ConcurrentDictionary<Guid, Agenda> agendas = new();

    private readonly HashSet<Guid> looping = [];

    private readonly HashSet<Guid> paused = [];

    private readonly List<RemoteEvent> told = [];

    private readonly List<FinishedWork> opened = [];

    private IReadOnlyList<WorkspaceInfo> known = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await stopping.CancelAsync();

        // What was kept is written in the background, so the folder is only removed once that is done.
        foreach (FinishedWork finished in opened)
        {
            await finished.Flush();
        }

        temp.Dispose();
    }

    private async Task<FinishedWork> Open()
    {
        FinishedWork finished = new(workspaces.Object, agenda.Object, activity, loops.Object, guard.Object, events, null, TimeSpan.FromMilliseconds(10));
        opened.Add(finished);
        await finished.Open(temp.Path, stopping.Token);
        return finished;
    }

    private void Begin(Guid id)
    {
        Assert.True(activity.TryEnter(id, WorkspaceState.Working));
        events.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = id, Working = true });
    }

    private void End(Guid id)
    {
        events.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = id, Working = false });
        activity.Leave(id, WorkspaceState.Working);
    }

    private (Guid Id, bool Finished)[] Told()
    {
        lock (told)
        {
            return [.. told.Select(item => (item.WorkspaceId, item.Time is not null))];
        }
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 1000 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    // Long enough for work that is over to have been looked at many times.
    private Task Looked() => Task.Delay(150);

    [Fact]
    public async Task WorkOfTheAiThatIsOverCountsAsFinishedUntilTheWorkspaceIsOpenedOrWorksAgain()
    {
        FinishedWork finished = await Open();
        DateTimeOffset before = DateTimeOffset.UtcNow;

        Begin(main.Id);
        await Looked();
        Assert.Empty(finished.List());
        End(main.Id);

        await Until(() => finished.List().Count == 1);
        FinishedWorkspace done = finished.List()[0];
        Assert.Equal(main.Id, done.WorkspaceId);
        Assert.InRange(done.At, before, DateTimeOffset.UtcNow);
        Assert.Equal([(main.Id, true)], Told());

        finished.Opened(main.Id);
        finished.Opened(main.Id);

        Assert.Empty(finished.List());
        Assert.Equal([(main.Id, true), (main.Id, false)], Told());

        Begin(main.Id);
        End(main.Id);
        await Until(() => finished.List().Count == 1);
        Begin(main.Id);

        Assert.Empty(finished.List());
        Assert.Equal((main.Id, false), Told()[^1]);
    }

    [Fact]
    public async Task GitWorkAloneAsClientsStartByThemselvesDoesNotCountNorTakeAwayWhatFinished()
    {
        FinishedWork finished = await Open();

        Assert.True(activity.TryEnter(main.Id, WorkspaceState.Managing));
        activity.Leave(main.Id, WorkspaceState.Managing);
        await Looked();
        Assert.Empty(finished.List());

        Begin(main.Id);
        End(main.Id);
        await Until(() => finished.List().Count == 1);
        Assert.True(activity.TryEnter(main.Id, WorkspaceState.Managing));
        activity.Leave(main.Id, WorkspaceState.Managing);
        await Looked();

        Assert.Single(finished.List());
        Assert.Equal([(main.Id, true)], Told());
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("retry")]
    [InlineData("commit")]
    [InlineData("loop")]
    [InlineData("limit pause")]
    [InlineData("busy again")]
    public async Task WorkIsNotOverWhileSomethingOfItIsStillToRunByItself(string what)
    {
        FinishedWork finished = await Open();
        Begin(main.Id);

        switch (what)
        {
            case "loop":
                looping.Add(main.Id);
                break;
            case "limit pause":
                paused.Add(main.Id);
                break;
            case "busy again":
                break;
            default:
                agendas[main.Id] = new Agenda { Items = [new AgendaItem { Kind = what == "queued" ? AgendaKind.Queued : what == "retry" ? AgendaKind.Retry : AgendaKind.Commit, Title = "next" }] };
                break;
        }

        End(main.Id);

        if (what == "busy again")
        {
            Assert.True(activity.TryEnter(main.Id, WorkspaceState.Managing));
        }

        await Looked();
        Assert.Empty(finished.List());

        looping.Clear();
        paused.Clear();
        agendas.Clear();
        activity.Leave(main.Id, WorkspaceState.Managing);

        // Also what ends without the workspace becoming ready again, as a loop that reaches its end while it waits.
        await Until(() => finished.List().Count == 1);
    }

    [Fact]
    public async Task WorkTheUserStoppedIsOverAlsoWithInputsAndALoopThatWaitForResume()
    {
        FinishedWork finished = await Open();
        Begin(main.Id);
        looping.Add(main.Id);
        agendas[main.Id] = new Agenda { IsStopped = true, Items = [new AgendaItem { Kind = AgendaKind.Queued, Title = "next" }, new AgendaItem { Kind = AgendaKind.Loop, Title = "loop" }] };

        End(main.Id);

        await Until(() => finished.List().Count == 1);
    }

    [Fact]
    public async Task TheWorkOfASideSessionIsThatOfItsWorkspaceWhichFinishesOnceNothingOfItWorks()
    {
        FinishedWork finished = await Open();
        Begin(main.Id);
        Begin(side);

        End(main.Id);
        await Looked();
        Assert.Empty(finished.List());
        End(side);

        await Until(() => finished.List().Count == 1);
        Assert.Equal(main.Id, finished.List()[0].WorkspaceId);

        finished.Opened(side);

        Assert.Empty(finished.List());
    }

    [Fact]
    public async Task OpeningAWorkspaceWhoseWorkIsNotOverLeavesItToShowAsFinishedOnceItIs()
    {
        FinishedWork finished = await Open();
        Begin(main.Id);

        finished.Opened(main.Id);
        End(main.Id);

        await Until(() => finished.List().Count == 1);
    }

    [Fact]
    public async Task WhatFinishedAndWhatWasStillWorkingSurviveARestartAndTheLatestComesFirst()
    {
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/other" };
        WorkspaceInfo late = new() { Id = Guid.NewGuid(), Folder = "/work/late" };
        known = [main, other, late];
        FinishedWork first = await Open();
        Begin(main.Id);
        End(main.Id);
        await Until(() => first.List().Count == 1);
        await Task.Delay(20);
        Begin(other.Id);
        End(other.Id);
        await Until(() => first.List().Count == 2);
        // This one still works when the server stops, which ends its work for the time being.
        Begin(late.Id);
        await stopping.CancelAsync();
        End(late.Id);
        await Task.Delay(60);
        await first.Flush();
        Assert.Equal([other.Id, main.Id], first.List().Select(done => done.WorkspaceId));

        using CancellationTokenSource again = new();
        FinishedWork second = new(workspaces.Object, agenda.Object, new WorkspaceActivity(events), loops.Object, guard.Object, new EventHub(), null, TimeSpan.FromMilliseconds(10));
        opened.Add(second);
        agendas[late.Id] = new Agenda { Items = [new AgendaItem { Kind = AgendaKind.Retry, Title = "taken up again" }] };
        await second.Open(temp.Path, again.Token);
        await Looked();
        Assert.Equal([other.Id, main.Id], second.List().Select(done => done.WorkspaceId));

        agendas.Clear();

        await Until(() => second.List().Count == 3);
        Assert.Equal(late.Id, second.List()[0].WorkspaceId);
        await again.CancelAsync();
    }

    [Fact]
    public async Task AnErrorWhileLookingAtOneWorkspaceNeverEndsTheLookingAtTheOthers()
    {
        WorkspaceInfo broken = new() { Id = Guid.NewGuid(), Folder = "/work/broken" };
        known = [broken, main];
        bool failing = true;
        agenda.Setup(x => x.Get(broken.Id, It.IsAny<CancellationToken>())).Returns(() => failing ? Task.FromException<Agenda>(new InvalidOperationException("unexpected")) : Task.FromResult(new Agenda()));
        FinishedWork finished = await Open();
        Begin(broken.Id);
        Begin(main.Id);
        End(broken.Id);
        End(main.Id);

        await Until(() => finished.List().Any(done => done.WorkspaceId == main.Id));
        failing = false;

        await Until(() => finished.List().Count == 2);
    }

    [Fact]
    public async Task AWorkspaceThatIsGoneBeforeItsWorkWasOverNeverFinishes()
    {
        FinishedWork finished = await Open();
        Begin(main.Id);
        known = [];

        End(main.Id);
        await Looked();
        known = [main];
        await Looked();

        Assert.Empty(finished.List());
    }
}
