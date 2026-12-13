namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class QueuedLoopTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IWorkQueue> queue = new();

    private readonly EventHub events = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Local };

    private readonly ConcurrentQueue<string?> ends = new();

    private readonly TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly WorkspaceLoops loops;

    private readonly Mock<IFollowUps> following = new();

    private volatile bool goesFirst;

    private int submitted;

    public QueuedLoopTests()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        queue.Setup(x => x.Submit(workspace.Id, "again", WorkSource.Loop, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            Interlocked.Increment(ref submitted);
            return new WorkTicket(true, started.Task);
        });
        queue.Setup(x => x.CancelLoop(workspace.Id)).Returns(Task.CompletedTask);
        events.Subscribe(remoteEvent =>
        {
            if (remoteEvent.Kind == RemoteEventKind.LoopChanged && remoteEvent.Loop is null)
            {
                ends.Enqueue(remoteEvent.Text);
            }
        });
        following.Setup(x => x.GoesFirst(workspace.Id)).Returns(() => goesFirst);
        following.Setup(x => x.TryExpect(workspace.Id, It.IsAny<WorkStep>(), It.IsAny<Action<WorkEnd>?>(), It.IsAny<Func<string?>?>())).Returns(true);
        following.Setup(x => x.Describe(workspace.Id)).Returns(new FollowState(false, false, false, false, null, null, null, null, null, null));
        loops = new WorkspaceLoops(workspaces.Object, prompts.Object, new WorkspaceActivity(events), Mock.Of<IUsageService>(), events, TimeSpan.FromMilliseconds(10), queue: queue.Object, following: () => following.Object);
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private Task Start() => loops.Start(workspace.Id, new LoopSettings { Prompt = "again", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);

    [Fact]
    public async Task AQueuedRunCountsOnlyOnceItStartsAndNoOtherRunIsSubmittedWhileItWaits()
    {
        await Start();
        await Until(() => submitted == 1);
        await Task.Delay(100);

        Assert.Equal((1, 0), (submitted, loops.Get(workspace.Id)?.Runs));

        started.SetResult(true);
        await Until(() => loops.Get(workspace.Id) is null && !ends.IsEmpty);

        Assert.Equal(1, submitted);
        Assert.Equal("The loop made all its runs.", Assert.Single(ends));
        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AWaitingRunGivesItsPlaceToWhatGoesFirstAndTakesANewOneOnceThatIsDone()
    {
        TaskCompletionSource<bool> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Setup(x => x.Submit(workspace.Id, "again", WorkSource.Loop, It.IsAny<CancellationToken>())).ReturnsAsync(() => new WorkTicket(true, Interlocked.Increment(ref submitted) == 1 ? started.Task : second.Task));
        queue.Setup(x => x.YieldLoop(workspace.Id)).Returns(() =>
        {
            started.TrySetResult(false);
            return Task.CompletedTask;
        });
        await Start();
        await Until(() => submitted == 1);
        Assert.True(loops.IsRunning(workspace.Id));

        goesFirst = true;

        await Until(() => !loops.IsRunning(workspace.Id));
        await Task.Delay(100);
        Assert.Equal((1, 0), (submitted, loops.Get(workspace.Id)?.Runs));
        Assert.Empty(ends);

        goesFirst = false;

        await Until(() => submitted == 2);
        second.SetResult(true);
        await Until(() => loops.Get(workspace.Id) is null && !ends.IsEmpty);
        Assert.Equal("The loop made all its runs.", Assert.Single(ends));
        queue.Verify(x => x.YieldLoop(workspace.Id), Times.Once);
    }

    [Theory]
    [InlineData("changed", false)]
    [InlineData("again", true)]
    public async Task ARunThatWaitsForTheLocalAiIsMadeAnewWithWhatTheLoopWasChangedTo(string prompt, bool commits)
    {
        TaskCompletionSource<bool> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> texts = [];
        queue.Setup(x => x.Submit(workspace.Id, It.IsAny<string>(), WorkSource.Loop, It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, string text, WorkSource _, CancellationToken _) =>
        {
            texts.Add(text);
            return new WorkTicket(true, Interlocked.Increment(ref submitted) == 1 ? started.Task : second.Task);
        });
        queue.Setup(x => x.YieldLoop(workspace.Id)).Returns(() =>
        {
            started.TrySetResult(false);
            return Task.CompletedTask;
        });
        await Start();
        await Until(() => submitted == 1);

        // A change of when it ends leaves the waiting run in its place.
        await loops.Update(workspace.Id, new LoopSettings { Prompt = "again", IntervalSeconds = 60, Condition = LoopCondition.Runs, Runs = 1 }, null, CancellationToken.None);
        await Task.Delay(100);
        Assert.Equal(1, submitted);

        await loops.Update(workspace.Id, new LoopSettings { Prompt = prompt, AutoCommit = commits, Condition = LoopCondition.Runs, Runs = 1 }, null, CancellationToken.None);

        await Until(() => submitted == 2);
        second.SetResult(true);
        await Until(() => loops.Get(workspace.Id) is null && !ends.IsEmpty);
        Assert.Equal(["again", prompt], texts);
        Assert.Equal("The loop made all its runs.", Assert.Single(ends));
        queue.Verify(x => x.YieldLoop(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task ARunThatStillWaitsToStartIsNotAmongTheRunsALoopCanBeCutTo()
    {
        TaskCompletionSource<bool> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Setup(x => x.Submit(workspace.Id, "again", WorkSource.Loop, It.IsAny<CancellationToken>())).ReturnsAsync(() => new WorkTicket(true, Interlocked.Increment(ref submitted) == 1 ? started.Task : second.Task));
        following.Setup(x => x.TryExpect(workspace.Id, It.IsAny<WorkStep>(), It.IsAny<Action<WorkEnd>?>(), It.IsAny<Func<string?>?>())).Returns((Guid _, WorkStep _, Action<WorkEnd>? ended, Func<string?>? _) =>
        {
            ended!(new WorkEnd(ActivityOutcome.Done));
            return true;
        });
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None);
        await Until(() => submitted == 1);
        started.SetResult(true);
        await Until(() => submitted == 2 && loops.IsRunning(workspace.Id));
        Assert.Equal(1, loops.Get(workspace.Id)!.Runs);

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => loops.Update(workspace.Id, new LoopSettings { Prompt = "again", Condition = LoopCondition.Runs, Runs = 1 }, null, CancellationToken.None));

        Assert.StartsWith("The loop has made 1 run already.", refused.Message);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task NoRunIsMadeWhileAQueuedInputGoesFirst()
    {
        goesFirst = true;
        await Start();
        await Task.Delay(150);

        Assert.Equal(0, submitted);
        Assert.False(loops.IsRunning(workspace.Id));

        goesFirst = false;

        await Until(() => submitted == 1);
    }

    [Fact]
    public async Task CancellingTheWaitingRunEndsTheLoop()
    {
        await Start();
        await Until(() => submitted == 1);

        started.SetResult(false);
        await Until(() => loops.Get(workspace.Id) is null && !ends.IsEmpty);

        Assert.Equal("The loop stopped: its waiting run was cancelled.", Assert.Single(ends));
    }

    [Fact]
    public async Task CancellingTheLoopRemovesItsWaitingRunFromTheQueue()
    {
        await Start();
        await Until(() => submitted == 1);

        await loops.Cancel(workspace.Id);

        Assert.Null(loops.Get(workspace.Id));
        queue.Verify(x => x.CancelLoop(workspace.Id), Times.Once);
    }
}
