namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class QueuedLoopTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly EventHub events = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Local };

    private readonly ConcurrentQueue<string?> ends = new();

    private Action<WorkEnd>? over;

    private readonly WorkspaceLoops loops;

    private readonly WorkspaceActivity activity;

    private readonly ConcurrentQueue<string> texts = new();

    private readonly Mock<IFollowUps> following = new();

    private volatile bool goesFirst;

    private int submitted;

    public QueuedLoopTests()
    {
        activity = new WorkspaceActivity(events);
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        // The run waits for the local AI, which is work of the workspace from the start.
        prompts.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), true, It.IsAny<CancellationToken>())).Returns((Guid _, string text, bool _, CancellationToken _) =>
        {
            texts.Enqueue(text);
            activity.TryEnter(workspace.Id, WorkspaceState.Working);
            Interlocked.Increment(ref submitted);
            return Task.CompletedTask;
        });
        events.Subscribe(remoteEvent =>
        {
            if (remoteEvent.Kind == RemoteEventKind.LoopChanged && remoteEvent.Loop is null)
            {
                ends.Enqueue(remoteEvent.Text);
            }
        });
        following.Setup(x => x.GoesFirst(workspace.Id)).Returns(() => goesFirst);
        following.Setup(x => x.TryExpect(workspace.Id, It.IsAny<WorkStep>(), It.IsAny<Action<WorkEnd>?>(), It.IsAny<Func<string?>?>())).Callback((Guid _, WorkStep _, Action<WorkEnd>? end, Func<string?>? _) => over = end).Returns(true);
        following.Setup(x => x.Describe(workspace.Id)).Returns(new FollowState(false, false, false, null, null, null, null, null, null));
        loops = new WorkspaceLoops(workspaces.Object, prompts.Object, activity, Mock.Of<IUsageService>(), events, TimeSpan.FromMilliseconds(10), following: () => following.Object);
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private void Finish(ActivityOutcome outcome = ActivityOutcome.Done)
    {
        activity.Leave(workspace.Id, WorkspaceState.Working);
        over!(new WorkEnd(outcome));
    }

    private Task Start() => loops.Start(workspace.Id, new LoopSettings { Prompt = "again", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);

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
    public async Task ARunThatWaitsForTheLocalAiCountsAsRunningAndNoOtherIsSentUntilItIsOver()
    {
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again", Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => submitted == 1 && loops.Get(workspace.Id)?.Runs == 1);
        await Task.Delay(100);

        Assert.True(loops.IsRunning(workspace.Id));
        Assert.Equal(1, submitted);

        Finish();
        await Until(() => submitted == 2);
        Finish();
        await Until(() => loops.Get(workspace.Id) is null && !ends.IsEmpty);

        Assert.Equal("The loop made all its runs.", Assert.Single(ends));
    }

    [Fact]
    public async Task AChangeOfTheLoopWhileItsRunWaitsIsForTheNextRun()
    {
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None);
        await Until(() => submitted == 1);

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "changed", Condition = LoopCondition.Runs, Runs = 2 }, null, CancellationToken.None);
        await Task.Delay(100);
        Assert.Equal(1, submitted);

        Finish();
        await Until(() => submitted == 2);

        Assert.Equal(["again", "changed"], texts);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task AWaitingRunOfACancelledLoopIsFollowedByNoOther()
    {
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id)?.Runs == 1);

        await loops.Cancel(workspace.Id);
        Finish(ActivityOutcome.Stopped);
        await Task.Delay(100);

        Assert.Null(loops.Get(workspace.Id));
        Assert.Equal(1, submitted);
    }
}
