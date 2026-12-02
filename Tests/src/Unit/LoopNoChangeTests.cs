namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class LoopNoChangeTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IWorkQueue> queue = new();

    private readonly Mock<IWorkspaceSnapshots> snapshots = new();

    private readonly Mock<IFollowUps> following = new();

    private readonly EventHub events = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Local };

    private readonly ConcurrentQueue<string?> ends = new();

    private readonly WorkspaceLoops loops;

    private Action<WorkEnd>? expected;

    private ActivityOutcome outcome = ActivityOutcome.Done;

    private int submitted;

    private int fingerprints;

    public LoopNoChangeTests()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        queue.Setup(x => x.CancelLoop(workspace.Id)).Returns(Task.CompletedTask);
        queue.Setup(x => x.Submit(workspace.Id, "again", WorkSource.Loop, It.IsAny<CancellationToken>())).Returns(async () =>
        {
            await Task.Delay(20);
            Interlocked.Increment(ref submitted);
            expected?.Invoke(new WorkEnd(outcome));
            return new WorkTicket(true, Task.FromResult(true));
        });
        following.Setup(x => x.GoesFirst(workspace.Id)).Returns(false);
        following.Setup(x => x.TryExpect(workspace.Id, It.IsAny<WorkStep>(), It.IsAny<Action<WorkEnd>?>(), It.IsAny<Func<string?>?>())).Callback((Guid _, WorkStep _, Action<WorkEnd>? end, Func<string?>? _) => expected = end).Returns(true);
        following.Setup(x => x.Describe(workspace.Id)).Returns(new FollowState(false, false, false, false, null, null, null, null, null, null));
        events.Subscribe(remoteEvent =>
        {
            if (remoteEvent.Kind == RemoteEventKind.LoopChanged && remoteEvent.Loop is null)
            {
                ends.Enqueue(remoteEvent.Text);
            }
        });
        loops = new WorkspaceLoops(workspaces.Object, prompts.Object, new WorkspaceActivity(events), Mock.Of<IUsageService>(), events, TimeSpan.FromMilliseconds(10), queue: queue.Object, following: () => following.Object, snapshots: snapshots.Object);
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private void Fingerprint(Func<int, string?> value) => snapshots.Setup(x => x.Fingerprint(workspace, It.IsAny<CancellationToken>())).ReturnsAsync(() => value(Interlocked.Increment(ref fingerprints)));

    [Fact]
    public async Task ALoopWithNoIntervalStopsAfterThreeRunsThatChangedNothingAndSaysSoInTheChat()
    {
        Fingerprint(_ => "same");

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null && !ends.IsEmpty);
        await Task.Delay(100);

        Assert.Equal(3, submitted);
        Assert.Null(Assert.Single(ends));
        prompts.Verify(x => x.NoteNotice(workspace.Id, It.Is<string>(text => text.Contains("automatically stopped") && text.Contains('3'))), Times.Once);
    }

    [Fact]
    public async Task ARunThatChangedSomethingStartsTheCountOver()
    {
        Fingerprint(count => count switch { <= 4 => "same", _ => $"changed {count}" });

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None);
        await Until(() => submitted >= 5);
        await loops.Cancel(workspace.Id);

        Assert.True(submitted >= 5);
        Assert.DoesNotContain(ends, text => text is not null);
        prompts.Verify(x => x.NoteNotice(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ALoopKeepsRunningWhenItCannotTellWhetherAnythingChanged()
    {
        Fingerprint(_ => null);

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None);
        await Until(() => submitted >= 6);
        await loops.Cancel(workspace.Id);

        prompts.Verify(x => x.NoteNotice(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ALoopWithAnIntervalIsNotCheckedForChanges()
    {
        Fingerprint(_ => "same");

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again", IntervalSeconds = 1 }, CancellationToken.None);
        await Until(() => submitted >= 1);
        await Task.Delay(100);
        await loops.Cancel(workspace.Id);

        snapshots.Verify(x => x.Fingerprint(It.IsAny<WorkspaceInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.NoteNotice(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ARunTheAiCouldNotFinishAlsoCountsAsOneThatChangedNothing()
    {
        outcome = ActivityOutcome.Unfinished;
        Fingerprint(_ => "same");

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null && !ends.IsEmpty);

        Assert.Equal(3, submitted);
        prompts.Verify(x => x.NoteNotice(workspace.Id, It.IsAny<string>()), Times.Once);
    }
}
