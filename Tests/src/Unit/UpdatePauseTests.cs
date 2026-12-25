namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class UpdatePauseTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IWorkQueue> queue = new();

    private readonly Mock<IWindowGuard> guard = new();

    private readonly Mock<IFollowUps> followUps = new();

    private readonly EventHub events = new();

    private readonly WorkspaceActivity activity;

    private readonly CancellationTokenSource stopping = new();

    private readonly List<(Guid Id, string Text)> sent = [];

    private readonly List<WorkspaceInfo> known = [];

    private readonly List<Guid> sides = [];

    // The work each workspace is followed with.
    private readonly ConcurrentDictionary<Guid, WorkStep> steps = new();

    public UpdatePauseTests()
    {
        activity = new WorkspaceActivity(events);
        workspaces.Setup(x => x.All(It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. known.Where(workspace => !sides.Contains(workspace.Id))]);
        workspaces.Setup(x => x.Sides(It.IsAny<Guid?>())).Returns(() => [.. sides.Select(side => (side, (StoredSideSession)null!))]);
        workspaces.Setup(x => x.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns((Guid id, CancellationToken _) => known.FirstOrDefault(workspace => workspace.Id == id) is { } found ? Task.FromResult(found) : Task.FromException<WorkspaceInfo>(new RequestException("No such workspace.")));
        prompts.Setup(x => x.IsBusy(It.IsAny<Guid>())).Returns((Guid id) => activity.Get(id) == WorkspaceState.Working);
        prompts.Setup(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns((Guid id, string text, bool _, CancellationToken _) =>
        {
            lock (sent)
            {
                sent.Add((id, text));
            }

            if (text == "resume unfinished work")
            {
                Works(id);
            }

            return Task.CompletedTask;
        });
        followUps.Setup(x => x.Describe(It.IsAny<Guid>())).Returns((Guid id) => new FollowState(false, false, false, steps.GetValueOrDefault(id), null, null, null, null, null));
    }

    public void Dispose()
    {
        stopping.Cancel();
        stopping.Dispose();
        temp.Dispose();
    }

    private async Task<UpdatePause> Open(TimeSpan? patience = null)
    {
        UpdatePause pause = new(workspaces.Object, prompts.Object, queue.Object, activity, guard.Object, () => followUps.Object, events, Mock.Of<ILog>()) { CheckEvery = TimeSpan.FromMilliseconds(10), Patience = patience ?? TimeSpan.FromSeconds(20) };
        await pause.Open(temp.Path, stopping.Token);
        return pause;
    }

    private WorkspaceInfo Workspace(AiService service = AiService.ClaudeCode)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = service };
        known.Add(workspace);
        return workspace;
    }

    private void Works(Guid id, ActivitySource source = ActivitySource.Queue)
    {
        activity.TryEnter(id, WorkspaceState.Working);
        steps[id] = new WorkStep { Source = steps.GetValueOrDefault(id)?.Source ?? source, Text = "job", Started = true };
        events.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = id, Working = true });
    }

    // The AI ends its turn, which leaves the work suspended when it was paused.
    private void Ends(Guid id, bool suspended = true)
    {
        steps[id] = steps[id] with { IsSuspended = suspended };
        activity.Leave(id, WorkspaceState.Working);
    }

    private List<(Guid Id, string Text)> Sent()
    {
        lock (sent)
        {
            return [.. sent];
        }
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Pause_TellsEveryWorkingAiToPauseAndReturnsOnceNothingIsBusy()
    {
        WorkspaceInfo working = Workspace();
        WorkspaceInfo idle = Workspace();
        WorkspaceInfo side = Workspace();
        sides.Add(side.Id);
        Works(working.Id);
        Works(side.Id);
        UpdatePause pause = await Open();

        Task pausing = pause.Pause();
        await Until(() => Sent().Count == 2);

        Assert.True(pause.IsHolding);
        Assert.True(pause.IsSuspended(working.Id));
        Assert.True(pause.IsSuspended(side.Id));
        Assert.False(pause.IsSuspended(idle.Id));
        Assert.All(Sent(), message => Assert.Equal("pause current work", message.Text));
        queue.Verify(x => x.Suspend(), Times.Once);
        Ends(working.Id);
        await Task.Delay(60);
        Assert.False(pausing.IsCompleted);
        Ends(side.Id);
        await pausing;
        Assert.Equal(2, Sent().Count);
    }

    [Fact]
    public async Task Pause_WaitsForAGitActionWithoutTellingTheAiAnything()
    {
        WorkspaceInfo committing = Workspace();
        activity.TryEnter(committing.Id, WorkspaceState.Managing);
        UpdatePause pause = await Open();

        Task pausing = pause.Pause();
        await Task.Delay(60);

        Assert.False(pausing.IsCompleted);
        activity.Leave(committing.Id, WorkspaceState.Managing);
        await pausing;
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task WorkStoppedWhileTheUpdateWaits_IsNotResumed()
    {
        WorkspaceInfo stopped = Workspace();
        Works(stopped.Id);
        UpdatePause pause = await Open();
        Task pausing = pause.Pause();
        await Until(() => Sent().Count == 1);

        activity.Halt(stopped.Id, WorkspaceState.Stopping);
        steps.TryRemove(stopped.Id, out _);
        activity.Leave(stopped.Id, WorkspaceState.Stopping);
        await pausing;

        Assert.False(pause.IsSuspended(stopped.Id));
        Assert.False((await Open()).IsSuspended(stopped.Id));
    }

    [Fact]
    public async Task AfterARestart_TheWorkThatPausedIsToldToResumeAndNothingElse()
    {
        WorkspaceInfo paused = Workspace();
        WorkspaceInfo over = Workspace();
        WorkspaceInfo bringing = Workspace();
        Works(paused.Id);
        Works(over.Id);
        Works(bringing.Id, ActivitySource.BringIn);
        UpdatePause pause = await Open();
        Task pausing = pause.Pause();
        await Until(() => Sent().Count == 3);
        Ends(paused.Id);
        Ends(over.Id, false);
        Ends(bringing.Id);
        await pausing;

        UpdatePause restarted = await Open();

        Assert.True(restarted.IsSuspended(paused.Id));
        Assert.False(restarted.IsSuspended(over.Id));
        Assert.False(restarted.IsSuspended(bringing.Id));
        Assert.False(restarted.IsHolding);
        restarted.Resume();
        await Until(() => !restarted.IsSuspended(paused.Id));
        Assert.Equal((paused.Id, "resume unfinished work"), Sent()[^1]);
        Assert.Equal(4, Sent().Count);
        await Task.Delay(60);
        Assert.False((await Open()).IsSuspended(paused.Id));
    }

    [Fact]
    public async Task WorkPausedAtTheUsageLimitIsCarriedOverTheRestartAndResumedOnceTheLimitAllowsIt()
    {
        WorkspaceInfo limited = Workspace();
        steps[limited.Id] = new WorkStep { Source = ActivitySource.Queue, Text = "job", Started = true, IsSuspended = true };
        bool held = true;
        guard.Setup(x => x.IsSuspended(limited.Id)).Returns(true);
        guard.Setup(x => x.Hold(limited.Id, AiService.ClaudeCode, It.IsAny<CancellationToken>(), It.IsAny<string?>())).ReturnsAsync(() => held);
        await (await Open()).Pause();

        UpdatePause restarted = await Open();
        restarted.Resume();
        await Task.Delay(60);

        Assert.Empty(Sent());
        Assert.True(restarted.IsSuspended(limited.Id));
        held = false;
        await Until(() => Sent().Count == 1);
        Assert.Equal((limited.Id, "resume unfinished work"), Sent()[0]);
    }

    [Fact]
    public async Task WorkOfTheLocalAiTakesItsTurnInTheQueueToResume()
    {
        WorkspaceInfo local = Workspace(AiService.Local);
        Works(local.Id);
        UpdatePause pause = await Open();
        Task pausing = pause.Pause();
        await Until(() => Sent().Count == 1);
        Ends(local.Id);
        await pausing;
        queue.Setup(x => x.SubmitWhenFree(local.Id, "resume unfinished work", WorkSource.Direct, It.IsAny<Action>(), It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            Works(local.Id);
            return new WorkTicket(false, Task.FromResult(true));
        });

        UpdatePause restarted = await Open();
        restarted.Resume();

        await Until(() => !restarted.IsSuspended(local.Id));
        queue.Verify(x => x.SubmitWhenFree(local.Id, "resume unfinished work", WorkSource.Direct, It.IsAny<Action>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(Sent());
    }

    [Fact]
    public async Task Pause_GoesAheadAfterItsPatienceAndLeavesWhatDidNotPauseToTheRestart()
    {
        WorkspaceInfo stuck = Workspace();
        Works(stuck.Id);
        UpdatePause pause = await Open(TimeSpan.FromMilliseconds(50));

        await pause.Pause();

        Assert.False((await Open()).IsSuspended(stuck.Id));
    }

    [Fact]
    public async Task Pause_ThatFailsHoldsNothingAndResumesWhatItPaused()
    {
        WorkspaceInfo working = Workspace();
        Works(working.Id);
        int looks = 0;
        workspaces.Setup(x => x.All(It.IsAny<CancellationToken>())).Returns(() => ++looks == 1 ? Task.FromResult<IReadOnlyList<WorkspaceInfo>>([working]) : Task.FromException<IReadOnlyList<WorkspaceInfo>>(new IOException("gone")));
        prompts.Setup(x => x.Prompt(working.Id, "pause current work", false, It.IsAny<CancellationToken>())).Returns(() =>
        {
            Ends(working.Id);
            return Task.CompletedTask;
        });
        UpdatePause pause = await Open();

        await Assert.ThrowsAsync<IOException>(pause.Pause);

        Assert.False(pause.IsHolding);
        queue.Verify(x => x.Resume(), Times.Once);
        await Until(() => Sent().Any(message => message.Text == "resume unfinished work"));
    }
}
