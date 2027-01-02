namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class AgendaServiceTests
{
    public AgendaServiceTests()
    {
        followUps.Setup(x => x.Describe(workspace.Id)).Returns(() => state);
        savedInputs.Setup(x => x.HasQueued(workspace.Id)).Returns(() => inputs.Any(input => input.IsQueued));
        savedInputs.Setup(x => x.List(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => inputs);
        loops.Setup(x => x.Get(workspace.Id)).Returns(() => loop);
        prompts.Setup(x => x.Waiting(workspace.Id)).Returns(() => local);
        workspaces.Setup(x => x.All(It.IsAny<CancellationToken>())).ReturnsAsync([workspace]);
        events.Setup(x => x.Publish(It.IsAny<RemoteEvent>())).Callback<RemoteEvent>(remoteEvent =>
        {
            lock (published)
            {
                published.Add(remoteEvent);
            }
        });
        agenda = new AgendaService(workspaces.Object, followUps.Object, savedInputs.Object, loops.Object, prompts.Object, Mock.Of<IWindowGuard>(), new WorkspaceActivity(events.Object), events.Object, _ => bringIns, TimeSpan.FromMilliseconds(10), _ => updating);
    }

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IFollowUps> followUps = new();

    private readonly Mock<ISavedInputs> savedInputs = new();

    private readonly Mock<IWorkspaceLoops> loops = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IEventHub> events = new();

    private readonly List<RemoteEvent> published = [];

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly AgendaService agenda;

    private FollowState state = new(false, false, false, null, null, null, null, null, null);

    private IReadOnlyList<SavedInput> inputs = [];

    private IReadOnlyList<BringInItem> bringIns = [];

    private LoopInfo? loop;

    private QueueStatus? local;

    private bool updating;

    private SavedInput Queued(string text) => new() { Id = Guid.NewGuid(), Text = text, Time = DateTimeOffset.UtcNow, IsQueued = true };

    private LoopInfo Loop() => new() { Settings = new LoopSettings { Prompt = "review" }, StartedAt = DateTimeOffset.UtcNow, NextRunAt = DateTimeOffset.UtcNow.AddHours(1) };

    private Task<Agenda> Get() => agenda.Get(workspace.Id, CancellationToken.None);

    [Fact]
    public async Task NothingUpNext_HasNothingToSay()
    {
        Agenda current = await Get();

        Assert.Empty(current.Items);
        Assert.Null(current.Status);
        Assert.False(current.IsPending);
    }

    [Fact]
    public async Task WorkPausedForAServerUpdate_IsStillToComeAndGoesFirst()
    {
        updating = true;
        inputs = [Queued("next")];
        state = state with { IsStopped = false };

        Agenda current = await Get();

        Assert.Equal([AgendaKind.Resume, AgendaKind.Queued], current.Items.Select(item => item.Kind).ToList());
        Assert.True(current.IsPending);
        Assert.Equal("Paused for a server update · 1 up next", current.Status);
    }

    [Fact]
    public async Task Items_ComeInTheOrderTheyRun()
    {
        state = state with { IsCommitDue = true, Retry = new WorkStep { Source = ActivitySource.Queue, Text = "again" }, RetryAt = DateTimeOffset.UtcNow.AddMinutes(4), RetryReason = "usage limit reached" };
        bringIns = [new BringInItem(Guid.NewGuid(), "Bring in docs", true)];
        inputs = [Queued("first\nmore"), Queued("second"), new SavedInput { Id = Guid.NewGuid(), Text = "a draft", Time = DateTimeOffset.UtcNow }];
        loop = Loop();

        Agenda current = await Get();

        Assert.Equal([AgendaKind.Commit, AgendaKind.Retry, AgendaKind.BringIn, AgendaKind.Loop, AgendaKind.Queued, AgendaKind.Queued], current.Items.Select(item => item.Kind).ToList());
        Assert.Equal("first", current.Items[4].Title);
        Assert.True(current.IsPending);
        Assert.Equal("4 up next", current.Status);
    }

    [Fact]
    public async Task TheNextRunOfALoop_StandsWhereItIsQueuedAndWhatIsBehindItWaitsForTheLoop()
    {
        SavedInput run = Queued("review") with { IsLoop = true };
        inputs = [Queued("ahead"), run, Queued("behind"), Queued("last")];
        loop = Loop() with { IsRunning = true };

        Agenda current = await Get();

        Assert.Equal([AgendaKind.Queued, AgendaKind.Loop, AgendaKind.Queued, AgendaKind.Queued], current.Items.Select(item => item.Kind).ToList());
        Assert.Equal([null, "After this run", "After the loop ends", null], current.Items.Select(item => item.Waiting).ToList());
        Assert.Equal((run.Id, loop.NextRunAt), (current.Items[1].Id, current.Items[1].At));
        Assert.Equal("3 up next", current.Status);
    }

    [Fact]
    public async Task AChatThatTheUserPaused_SaysSoAndKeepsWhatWaitsHeld()
    {
        state = state with { IsStopped = true, IsPaused = true };
        inputs = [Queued("first")];

        Agenda current = await Get();

        Assert.True(current.IsPaused);
        Assert.True(current.IsStopped);
        Assert.False(current.IsPending);
        Assert.Equal("Paused · 1 up next", current.Status);
    }

    [Fact]
    public async Task AChatPausedByAnError_SaysTheErrorAndKeepsWhatWaitsInOrder()
    {
        state = state with { IsStopped = true, Error = "Failed to authenticate", Retry = new WorkStep { Source = ActivitySource.Queue, Text = "again" }, RetryAt = DateTimeOffset.UtcNow, RetryReason = "Failed to authenticate" };
        inputs = [Queued("first")];

        Agenda current = await Get();

        Assert.True(current.IsStopped);
        Assert.False(current.IsPending);
        Assert.Equal("Failed to authenticate", current.Error);
        Assert.Equal([AgendaKind.Retry, AgendaKind.Queued], current.Items.Select(item => item.Kind).ToList());
        Assert.Null(current.Items[0].At);
        Assert.StartsWith("Paused after an error: Failed to authenticate", current.Status);
    }

    [Fact]
    public async Task AStoppedChat_SaysSoAndHasNothingToWaitFor()
    {
        state = state with { IsStopped = true };
        inputs = [Queued("next")];

        Agenda current = await Get();

        Assert.Equal("Stopped · 1 up next", current.Status);
        Assert.True(current.IsStopped);
        Assert.False(current.IsPending);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "1 up next")]
    public async Task TheStatus_SaysWhatTheQueueWaitsFor(bool queuedInput, string? expected)
    {
        inputs = queuedInput ? [Queued("next")] : [];

        Assert.Equal(expected, (await Get()).Status);
    }

    [Fact]
    public async Task WorkWaitingForTheLocalAi_IsSaidWithItsPlaceInTheLineAndWhatIsUpNext()
    {
        local = new QueueStatus { Position = 2 };
        state = state with { Step = new WorkStep { Source = ActivitySource.Send, Text = "write\nmore", Started = true } };

        Agenda current = await Get();

        Assert.Equal("Waiting for Local AI, position 2", current.Status);
        AgendaItem item = Assert.Single(current.Items);
        Assert.Equal((AgendaKind.LocalAi, "write", "Waiting for the local AI, position 2"), (item.Kind, item.Title, item.Waiting));

        inputs = [Queued("next")];

        Assert.Equal("Waiting for Local AI, position 2 · 1 up next", (await Get()).Status);

        local = null;

        Assert.Equal([AgendaKind.Queued], (await Get()).Items.Select(waiting => waiting.Kind));
    }

    [Fact]
    public async Task ALoopBetweenItsRuns_ShowsNoStatusAndDoesNotCountAsPending()
    {
        loop = Loop();

        Agenda current = await Get();

        Assert.Null(current.Status);
        Assert.False(current.IsPending);
        Assert.Equal("Loop: review", Assert.Single(current.Items).Title);
    }

    [Fact]
    public async Task Open_TellsClientsOnlyWhatChanges()
    {
        using CancellationTokenSource stopping = new();
        agenda.Open(stopping.Token);
        await Task.Delay(80);

        lock (published)
        {
            Assert.DoesNotContain(published, item => item.Kind == RemoteEventKind.AgendaChanged);
        }

        inputs = [Queued("next")];
        await Task.Delay(150);
        inputs = [];
        await Task.Delay(150);
        await stopping.CancelAsync();

        lock (published)
        {
            Assert.Equal([1, 0], published.Where(item => item.Kind == RemoteEventKind.AgendaChanged).Select(item => item.Agenda!.Items.Count).ToList());
        }
    }
}
