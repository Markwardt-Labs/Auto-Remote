namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class LoopCancelRaceTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IWorkQueue> queue = new();

    private readonly Mock<IFollowUps> following = new();

    private readonly Mock<IWindowGuard> guard = new();

    private readonly EventHub events = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Local };

    // Every announcement of the loop, in the order clients get them.
    private readonly ConcurrentQueue<LoopInfo?> told = new();

    private readonly TaskCompletionSource<WorkTicket> sending = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int submitted;

    private Action<RemoteEvent>? delivering;

    public LoopCancelRaceTests()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        queue.Setup(x => x.Submit(workspace.Id, "again", WorkSource.Loop, It.IsAny<CancellationToken>())).Returns(() =>
        {
            Interlocked.Increment(ref submitted);
            return sending.Task;
        });
        queue.Setup(x => x.CancelLoop(workspace.Id)).Returns(Task.CompletedTask);
        following.Setup(x => x.TryExpect(workspace.Id, It.IsAny<WorkStep>(), It.IsAny<Action<WorkEnd>?>(), It.IsAny<Func<string?>?>())).Returns(true);
        following.Setup(x => x.Describe(workspace.Id)).Returns(new FollowState(false, false, false, null, null, null, null, null, null));
        events.Subscribe(remoteEvent =>
        {
            if (remoteEvent.Kind == RemoteEventKind.LoopChanged)
            {
                delivering?.Invoke(remoteEvent);
                told.Enqueue(remoteEvent.Loop);
            }
        });
    }

    private WorkspaceLoops Create() => new(workspaces.Object, prompts.Object, new WorkspaceActivity(events), Mock.Of<IUsageService>(), events, TimeSpan.FromMilliseconds(10), guard: guard.Object, queue: queue.Object, following: () => following.Object);

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private Task Start(WorkspaceLoops loops) => loops.Start(workspace.Id, new LoopSettings { Prompt = "again", IntervalSeconds = 60 }, CancellationToken.None);

    // Nothing says that a loop runs once it was said to be gone.
    private void StaysGone(WorkspaceLoops loops)
    {
        Assert.Null(loops.Get(workspace.Id));
        Assert.DoesNotContain(told.SkipWhile(loop => loop is not null), loop => loop is not null);
        Assert.Null(told.Last());
    }

    // The start of a run in the line, which the line already ended with nothing when it was dropped.
    private Task<bool> Dropped(bool dropped) => dropped ? Task.FromResult(false) : new TaskCompletionSource<bool>().Task;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoopCancelledWhileItsRunIsBeingSent_IsNotSaidToRunAgainOnceItWasSent(bool waits)
    {
        WorkspaceLoops loops = Create();
        await Start(loops);
        await Until(() => submitted == 1);

        await loops.Cancel(workspace.Id);
        sending.SetResult(new WorkTicket(waits, waits ? new TaskCompletionSource<bool>().Task : Task.FromResult(true)));
        await Task.Delay(200);

        StaysGone(loops);
        Assert.Equal(1, submitted);
        // A run that came to wait in the line after the loop was cancelled is taken out of it again, or it would be sent later.
        queue.Verify(x => x.CancelLoop(workspace.Id), Times.Exactly(waits ? 2 : 1));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ALoopCancelledWhileItsRunIsBeingSent_LeavesNoStepWaitingForWorkThatWasTakenOutOfTheLine(bool droppedMeanwhile, int closed)
    {
        WorkspaceLoops loops = Create();
        await Start(loops);
        await Until(() => submitted == 1);

        await loops.Cancel(workspace.Id);
        // The line dropped the run while it was being added, so no event is left that would say the work is not coming.
        sending.SetResult(new WorkTicket(true, Dropped(droppedMeanwhile)));
        await Task.Delay(200);

        StaysGone(loops);
        following.Verify(x => x.NotSent(workspace.Id, It.IsAny<Guid>()), Times.Exactly(closed));
    }

    [Fact]
    public async Task ALoopCancelledWhileItsRunIsBeingSent_IsNotSaidToRunAgainWhenTheSendFails()
    {
        WorkspaceLoops loops = Create();
        await Start(loops);
        await Until(() => submitted == 1);

        await loops.Cancel(workspace.Id);
        sending.SetException(new RequestException("The AI could not start."));
        await Task.Delay(200);

        StaysGone(loops);
        following.Verify(x => x.Tell(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ALoopCancelledWhileTheUsageIsCheckedBeforeARun_SendsNothingAnyMore()
    {
        TaskCompletionSource<bool> checking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int checks = 0;
        guard.Setup(x => x.Hold(workspace.Id, It.IsAny<AiService>(), It.IsAny<CancellationToken>(), It.IsAny<string?>())).Returns(() =>
        {
            Interlocked.Increment(ref checks);
            return checking.Task;
        });
        WorkspaceLoops loops = Create();
        await Start(loops);
        await Until(() => checks == 1);

        await loops.Cancel(workspace.Id);
        checking.SetResult(false);
        await Task.Delay(200);

        StaysGone(loops);
        Assert.Equal(0, submitted);
    }

    [Fact]
    public async Task CancellingWhereNoLoopRuns_TellsEveryClientThatNoneDoes()
    {
        WorkspaceLoops loops = Create();

        await loops.CancelShown(workspace.Id, DateTimeOffset.UtcNow);
        await loops.CancelShown(workspace.Id, null);

        Assert.Equal([null, null], told);
    }

    [Fact]
    public async Task ALoopThatTookThePlaceOfTheOneAClientShows_IsNeitherCancelledNorChangedByThatClientAndIsToldOfAgain()
    {
        WorkspaceLoops loops = Create();
        await Start(loops);
        await Until(() => submitted == 1);
        LoopInfo running = loops.Get(workspace.Id)!;
        DateTimeOffset shown = running.StartedAt.AddMinutes(-1);
        told.Clear();

        await loops.CancelShown(workspace.Id, shown);
        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => loops.Update(workspace.Id, new LoopSettings { Prompt = "other" }, shown, CancellationToken.None));

        Assert.Equal("The loop has ended.", refused.Message);
        Assert.Equal("again", loops.Get(workspace.Id)!.Settings.Prompt);
        Assert.Equal(running.StartedAt, Assert.Single(told)!.StartedAt);

        await loops.CancelShown(workspace.Id, running.StartedAt);

        Assert.Null(loops.Get(workspace.Id));
        Assert.Null(told.Last());
    }

    [Fact]
    public async Task ALoopCancelledWhileAChangeOfItIsBeingAnnounced_IsToldToBeGoneAfterTheChange()
    {
        WorkspaceLoops loops = Create();
        await Start(loops);
        await Until(() => submitted == 1);
        Task cancelled = Task.CompletedTask;
        delivering = remoteEvent =>
        {
            if (remoteEvent.Loop is { Settings.Prompt: "changed" })
            {
                cancelled = Task.Run(() => loops.Cancel(workspace.Id));
                Thread.Sleep(150);
            }
        };

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "changed", IntervalSeconds = 60 }, null, CancellationToken.None);
        await cancelled;

        StaysGone(loops);
    }

    // The cancel arrives on another thread while an announcement of the loop is on its way out.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ALoopCancelledWhileItIsBeingAnnounced_IsToldToBeGoneAfterThatAnnouncement(int announcement)
    {
        WorkspaceLoops loops = Create();
        int announced = 0;
        Task cancelled = Task.CompletedTask;
        delivering = remoteEvent =>
        {
            if (remoteEvent.Loop is not null && Interlocked.Increment(ref announced) == announcement)
            {
                cancelled = Task.Run(() => loops.Cancel(workspace.Id));
                Thread.Sleep(150);
            }
        };

        await Start(loops);
        await Until(() => announced >= announcement);
        await cancelled;
        sending.TrySetResult(new WorkTicket(false, Task.FromResult(true)));
        await Task.Delay(200);

        StaysGone(loops);
    }
}
