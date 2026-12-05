namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class WorkspaceLoopsTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IWorkspaceStore> store = new();

    private readonly Mock<IWorkspaceSnapshots> snapshots = new();

    private readonly Mock<IUsageService> usage = new();

    private readonly FakePrompter prompter = new();

    private readonly HostMock host;

    private readonly EventHub hub = new();

    private readonly List<RemoteEvent> events = [];

    private readonly IDisposable subscription;

    private readonly WorkspaceActivity activity;

    private readonly PromptService prompts;

    private readonly CancellationTokenSource stopping = new();

    private readonly WorkspaceInfo workspace;

    public WorkspaceLoopsTests()
    {
        workspace = new WorkspaceInfo { Id = Guid.NewGuid(), Folder = temp.Path };
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => workspace);
        workspaces.Setup(x => x.AttachSession(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        subscription = hub.Subscribe(remoteEvent =>
        {
            lock (events)
            {
                events.Add(remoteEvent);
            }
        });
        activity = new WorkspaceActivity(hub);
        host = new HostMock(prompter);
        prompts = new PromptService(workspaces.Object, store.Object, host.Object, hub, activity, snapshots.Object);
        prompts.Configure(stopping.Token);
        prompter.OnCreate = session => session.ReplyWith(prompt => [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        usage.Setup(x => x.Get(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(10));
        usage.Setup(x => x.Refresh(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(10));
    }

    public void Dispose()
    {
        stopping.Cancel();
        subscription.Dispose();
        temp.Dispose();
    }

    private FakePromptSession Session => prompter.Sessions[^1];

    private WorkspaceLoops Create(TimeSpan? windowInterval = null, TimeSpan? limitInterval = null, IWindowGuard? guard = null) => new(workspaces.Object, prompts, activity, usage.Object, hub, TimeSpan.FromMilliseconds(10), windowInterval ?? TimeSpan.FromMilliseconds(30), limitInterval, guard);

    private UsageStatus Status(double percent) => new() { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "5 hours", PercentUsed = percent, WindowMinutes = 300 }] };

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 250 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private List<RemoteEvent> Changes()
    {
        lock (events)
        {
            return [.. events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.LoopChanged)];
        }
    }

    // A loop is gone a moment before its end is announced.
    private string? Ended()
    {
        SpinWait.SpinUntil(() => Changes().Any(change => change.Loop is null), TimeSpan.FromSeconds(5));
        return Changes().LastOrDefault(change => change.Loop is null)?.Text;
    }

    [Fact]
    public async Task Start_SendsTheRunsOneAfterAnotherPublishesTheirCountAndEndsWithTheReason()
    {
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "  again  ", Condition = LoopCondition.Runs, Runs = 3 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["again", "again", "again"], Session.Prompts.Select(prompt => prompt.Text).ToList());
        // Each run is said to be under way before its prompt is sent, then counted, and said to be over before the next one.
        Assert.Equal([(0, false), (0, true), (1, true), (1, false), (1, true), (2, true), (2, false), (2, true), (3, true)], Changes().Where(change => change.Loop is not null).Select(change => (change.Loop!.Runs, change.Loop.IsRunning)).ToList());
        Assert.Equal("The loop made all its runs.", Ended());
        Assert.False(prompts.IsBusy(workspace.Id));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Start_SendsNothingWhileTheWorkspaceIsPausedBecauseOfAUsageWindowAndGoesOnOnceThePauseEnds()
    {
        bool paused = true;
        Mock<IWindowGuard> guard = new();
        guard.Setup(x => x.IsPaused(workspace.Id)).Returns(() => paused);
        WorkspaceLoops loops = Create(guard: guard.Object);

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Task.Delay(300);
        Assert.Empty(prompter.Sessions);

        paused = false;
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["again"], Session.Prompts.Select(prompt => prompt.Text).ToList());
    }

    [Theory]
    [InlineData(LoopCondition.UntilWindow)]
    [InlineData(LoopCondition.ForDuration)]
    public async Task Start_WhilePausedAtTheUsageLimitNeitherTheFullWindowNorTheTimeWaitedEndsTheLoopBeforeItsFirstRun(LoopCondition condition)
    {
        bool paused = true;
        double used = 99;
        Mock<IWindowGuard> guard = new();
        guard.Setup(x => x.IsPaused(workspace.Id)).Returns(() => paused);
        usage.Setup(x => x.Get(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(() => Status(used));
        WorkspaceLoops loops = Create(guard: guard.Object);

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again", IntervalSeconds = 60, Condition = condition, Window = "5 hours", Percent = 90, DurationSeconds = 1 }, CancellationToken.None);
        await Task.Delay(1300);

        Assert.NotNull(loops.Get(workspace.Id));
        Assert.Empty(prompter.Sessions);

        used = 5;
        paused = false;
        await Until(() => prompter.Sessions.Count > 0 && Session.Prompts.Count > 0);

        Assert.Equal(["again"], Session.Prompts.Select(prompt => prompt.Text).ToList());

        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Start_AsksTheGuardBeforeEveryPromptAndSendsNothingWhileItHoldsTheWorkspaceBecauseAUsageWindowIsAtTheMaximum()
    {
        bool hold = true;
        Mock<IWindowGuard> guard = new();
        guard.Setup(x => x.Hold(workspace.Id, It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => hold);
        WorkspaceLoops loops = Create(guard: guard.Object);

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again", Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Task.Delay(300);
        Assert.Empty(prompter.Sessions);
        Assert.NotNull(loops.Get(workspace.Id));

        hold = false;
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["again", "again"], Session.Prompts.Select(prompt => prompt.Text).ToList());
        guard.Verify(x => x.Hold(workspace.Id, It.IsAny<AiService>(), It.IsAny<CancellationToken>()), Times.AtLeast(3));
    }

    [Fact]
    public async Task Start_WaitsTheIntervalFromTheStartOfEachRun()
    {
        WorkspaceLoops loops = Create();
        DateTime begin = DateTime.UtcNow;

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "again", IntervalSeconds = 1, Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.True(DateTime.UtcNow - begin >= TimeSpan.FromMilliseconds(950));
        Assert.Equal(2, Session.Prompts.Count);
    }

    [Theory]
    [InlineData("", 0, "The loop's prompt is empty.")]
    [InlineData("   ", 0, "The loop's prompt is empty.")]
    [InlineData("go", -1, "The interval must be between 0 seconds and 24 hours.")]
    [InlineData("go", 86401, "The interval must be between 0 seconds and 24 hours.")]
    public async Task Start_RefusesSettingsThatAreNotValid(string prompt, int interval, string message)
    {
        WorkspaceLoops loops = Create();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => loops.Start(workspace.Id, new LoopSettings { Prompt = prompt, IntervalSeconds = interval }, CancellationToken.None));

        Assert.Equal(message, exception.Message);
        Assert.Null(loops.Get(workspace.Id));
    }

    [Theory]
    [InlineData(LoopCondition.Runs, null, null, "Choose how many runs the loop makes.")]
    [InlineData(LoopCondition.Runs, 0, null, "Choose how many runs the loop makes.")]
    [InlineData(LoopCondition.UntilTime, null, null, "Choose when the loop ends.")]
    [InlineData(LoopCondition.ForDuration, null, null, "Choose how long the loop runs.")]
    [InlineData(LoopCondition.ForDuration, null, 0, "The loop must run for a time between a second and 24 days.")]
    [InlineData(LoopCondition.ForDuration, null, 3000000, "The loop must run for a time between a second and 24 days.")]
    [InlineData(LoopCondition.UntilWindow, null, null, "Choose the usage window to watch.")]
    public async Task Start_RefusesAConditionThatIsNotComplete(LoopCondition condition, int? runs, int? duration, string message)
    {
        WorkspaceLoops loops = Create();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = condition, Runs = runs, DurationSeconds = duration }, CancellationToken.None));

        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public async Task Start_RefusesAnEndTimeInThePastOrTooFarAhead()
    {
        WorkspaceLoops loops = Create();

        await Assert.ThrowsAsync<RequestException>(() => loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.UntilTime, Until = DateTimeOffset.UtcNow.AddMinutes(-1) }, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.UntilTime, Until = DateTimeOffset.UtcNow.AddDays(30) }, CancellationToken.None));
    }

    [Theory]
    [InlineData(null, 50.0, "Choose the usage window to watch.")]
    [InlineData("5 hours", null, "The share of the usage limit must be between 1 and 100.")]
    [InlineData("5 hours", 0.0, "The share of the usage limit must be between 1 and 100.")]
    [InlineData("5 hours", 101.0, "The share of the usage limit must be between 1 and 100.")]
    [InlineData("Weekly", 50.0, "Claude Code reports no usage window named Weekly.")]
    public async Task Start_RefusesAWindowConditionThatCannotBeWatched(string? window, double? percent, string message)
    {
        WorkspaceLoops loops = Create();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.UntilWindow, Window = window, Percent = percent }, CancellationToken.None));

        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public async Task Start_RefusesASecondLoopInTheSameWorkspace()
    {
        prompter.OnCreate = session => session.Hang();
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None);

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None));

        Assert.Equal("A loop already runs in this workspace.", exception.Message);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Start_RefusesAWorkspaceThatIsBusyWithSomethingOtherThanTheAi()
    {
        WorkspaceLoops loops = Create();
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);

        await Assert.ThrowsAsync<RequestException>(() => loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None));

        Assert.Null(loops.Get(workspace.Id));
    }

    [Fact]
    public async Task Get_DescribesTheRunningLoop()
    {
        prompter.OnCreate = session => session.Hang();
        WorkspaceLoops loops = Create();
        LoopSettings settings = new() { Prompt = "go", IntervalSeconds = 5, Condition = LoopCondition.ForDuration, DurationSeconds = 600 };

        await loops.Start(workspace.Id, settings, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id)?.Runs == 1);

        LoopInfo info = loops.Get(workspace.Id)!;
        Assert.Equal(settings, info.Settings);
        Assert.Equal(1, info.Runs);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Start_EndsWhenTheTimeItWasGivenIsUp()
    {
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 60, Condition = LoopCondition.ForDuration, DurationSeconds = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal("The loop ran for the time it was given.", Ended());
    }

    [Fact]
    public async Task Start_EndsAtTheChosenTime()
    {
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 60, Condition = LoopCondition.UntilTime, Until = DateTimeOffset.UtcNow.AddSeconds(1) }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal("The loop reached its end time.", Ended());
    }

    [Fact]
    public async Task Start_NeverCutsOffTheRunInProgressWhenTheTimeIsUpAndOnlyStopsSendingMore()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => Slow(release.Task, "done"));
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.ForDuration, DurationSeconds = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);
        await Task.Delay(300);

        Assert.Equal("The loop ran for the time it was given.", Ended());
        Assert.True(prompts.IsBusy(workspace.Id));
        Assert.Equal(WorkspaceState.Working, activity.Get(workspace.Id));

        release.SetResult();
        await Until(() => !prompts.IsBusy(workspace.Id));

        Assert.Single(Session.Prompts);
        Assert.Equal(["done"], Messages());
    }

    [Fact]
    public async Task Start_EndsBeforeTheNextRunWhenTheWindowHasReachedItsShare()
    {
        usage.Setup(x => x.Get(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Status(prompter.Sessions.Count > 0 && Session.Prompts.Count >= 2 ? 80 : 10));
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 1, Condition = LoopCondition.UntilWindow, Window = "5 hours", Percent = 75 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(2, Session.Prompts.Count);
        Assert.Equal("5 hours reached 75% of its limit, so the loop ended.", Ended());
    }

    [Fact]
    public async Task Start_NeverCutsOffTheRunInProgressWhenTheWindowReachesItsShare()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => Slow(release.Task, "done"));
        double used = 10;
        usage.Setup(x => x.Get(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Status(used));
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.UntilWindow, Window = "5 hours", Percent = 50 }, CancellationToken.None);
        await Until(() => prompts.IsBusy(workspace.Id));

        used = 60;
        await Until(() => loops.Get(workspace.Id) is null);
        await Task.Delay(300);

        Assert.StartsWith("5 hours reached 50%", Ended());
        Assert.True(prompts.IsBusy(workspace.Id));

        release.SetResult();
        await Until(() => !prompts.IsBusy(workspace.Id));

        Assert.Single(Session.Prompts);
        Assert.Equal(["done"], Messages());
    }

    [Fact]
    public async Task Start_KeepsGoingWhenTheUsageCannotBeRead()
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.UntilWindow, Window = "5 hours", Percent = 50 }, CancellationToken.None);
        usage.Setup(x => x.Get(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("offline"));

        await Until(() => Session.Prompts.Count >= 3);

        Assert.NotNull(loops.Get(workspace.Id));
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Cancel_LetsTheRunInProgressFinishAndStartsNoOther()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => Slow(release.Task, "done"));
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None);
        await Until(() => prompts.IsBusy(workspace.Id));

        await loops.Cancel(workspace.Id);

        Assert.Null(loops.Get(workspace.Id));
        Assert.True(prompts.IsBusy(workspace.Id));
        Assert.Null(Ended());
        Assert.Contains(Changes(), change => change.Loop is null && change.Text is null);

        release.SetResult();
        await Until(() => !prompts.IsBusy(workspace.Id));
        await Task.Delay(150);

        Assert.Single(Session.Prompts);
    }

    [Fact]
    public async Task Cancel_WithoutALoopDoesNothing()
    {
        WorkspaceLoops loops = Create();

        await loops.Cancel(workspace.Id);

        Assert.Empty(Changes());
    }

    [Fact]
    public async Task Start_AfterACancelStartsAFreshLoop()
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None);
        await loops.Cancel(workspace.Id);

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "second", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null && Session.Prompts.Any(prompt => prompt.Text == "second"));

        Assert.Equal("The loop made all its runs.", Ended());
    }

    [Fact]
    public async Task Start_WaitsForTheAiToBeFreeBeforeTheFirstRun()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "busy" ? Slow(release.Task, "free") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        WorkspaceLoops loops = Create();
        await prompts.Prompt(workspace.Id, "busy", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Task.Delay(200);

        Assert.Single(Session.Prompts);

        release.SetResult();
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["busy", "go"], Session.Prompts.Select(prompt => prompt.Text).ToList());
    }

    [Fact]
    public async Task Start_WaitsBetweenRunsWhileAGitActionHoldsTheWorkspace()
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 1, Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1 && !prompts.IsBusy(workspace.Id) && activity.Get(workspace.Id) == WorkspaceState.Ready);
        Assert.True(activity.TryEnter(workspace.Id, WorkspaceState.Managing));

        await Task.Delay(1400);

        Assert.Single(Session.Prompts);

        activity.Leave(workspace.Id, WorkspaceState.Managing);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(2, Session.Prompts.Count);
    }

    [Fact]
    public async Task Start_SteersAPromptSentDuringARunIntoItAndFollowsItUpBeforeTheNextRun()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "go" && release.Task.IsCompleted is false ? Slow(release.Task, "first run") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 1, Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);

        await prompts.Prompt(workspace.Id, "also this", CancellationToken.None);
        await Until(() => Session.Prompts[0].Steered.Count == 1);
        release.SetResult();
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["go", "also this", "go"], Session.Prompts.Select(prompt => prompt.Text).ToList());
    }

    [Fact]
    public async Task Start_NeverGivesThePromptWhileTheAiAlreadyWorksNorBeforeTheIntervalPassed()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "own" ? Slow(release.Task, "own reply") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 1, Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1 && !prompts.IsBusy(workspace.Id));
        await prompts.Prompt(workspace.Id, "own", CancellationToken.None);

        await Task.Delay(1400);

        Assert.Equal(["go", "own"], Session.Prompts.Select(prompt => prompt.Text).ToList());
        Assert.Empty(Session.Prompts.SelectMany(prompt => prompt.Steered));

        release.SetResult();
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["go", "own", "go"], Session.Prompts.Select(prompt => prompt.Text).ToList());
    }

    [Fact]
    public async Task Get_ReportsWhenTheNextPromptIsDueOnceARunStarted()
    {
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 60 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id)?.Runs == 1);
        DateTimeOffset after = DateTimeOffset.UtcNow;

        LoopInfo info = loops.Get(workspace.Id)!;
        Assert.Null(Changes().First(change => change.Loop is not null).Loop!.NextRunAt);
        Assert.InRange(info.NextRunAt!.Value, after.AddSeconds(59) - TimeSpan.FromSeconds(5), after.AddSeconds(61));
        Assert.Equal(info.NextRunAt, Changes().Last(change => change.Loop is not null).Loop!.NextRunAt);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Start_HoldsTheSessionOpenWhileTheLoopRunsAndReleasesItAfterwards()
    {
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 1, Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => prompter.Sessions.Count == 1 && Session.Prompts.Count == 1);
        await Until(() => !prompts.IsBusy(workspace.Id));

        Assert.False(Session.IsDisposed);

        await Until(() => loops.Get(workspace.Id) is null);

        Assert.False(Session.IsDisposed);
        Assert.False(prompts.IsBusy(workspace.Id));
    }

    [Fact]
    public async Task ARunThatFails_NeverEndsTheLoop()
    {
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptFailureEvent { Message = "boom" }]);
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 3 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal("The loop made all its runs.", Ended());
        Assert.Equal(3, Session.Prompts.Count);
    }

    [Fact]
    public async Task ARunThatIsRefused_IsTriedAgainLaterWithoutEndingTheLoop()
    {
        int reads = 0;
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => Interlocked.Increment(ref reads) == 2 ? throw new RequestException("busy elsewhere") : workspace);
        WorkspaceLoops loops = Create(limitInterval: TimeSpan.FromMilliseconds(50));

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal("The loop made all its runs.", Ended());
        Assert.True(Waiting());
        Assert.Single(Session.Prompts);
    }

    [Fact]
    public async Task Cancel_FollowedByAnInterruptLeavesNoLoopAndNoRun()
    {
        prompter.OnCreate = session => session.Hang().Reply("fine");
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None);
        await Until(() => prompts.IsBusy(workspace.Id));

        await loops.Cancel(workspace.Id);
        await prompts.Interrupt(workspace.Id);
        await Task.Delay(150);

        Assert.Null(loops.Get(workspace.Id));
        Assert.False(prompts.IsBusy(workspace.Id));
        Assert.Single(Session.Prompts);
    }

    private List<string> Messages()
    {
        lock (events)
        {
            return [.. events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded && remoteEvent.Message!.Role == MessageRole.Assistant).Select(remoteEvent => remoteEvent.Message!.Text)];
        }
    }

    private IEnumerable<PromptEvent> Slow(Task gate, string text)
    {
        gate.GetAwaiter().GetResult();
        return [new PromptMessageEvent { Text = text }];
    }

    private bool Waiting() => Changes().Any(change => change.Loop?.LimitCheckAt is not null);

    // What follows the work, which tells the loop how each of its runs ended.
    private Mock<IFollowUps> Following(ConcurrentQueue<WorkEnd> ends, List<WorkStep>? asked = null)
    {
        Mock<IFollowUps> followed = new();
        followed.Setup(x => x.TryExpect(workspace.Id, It.IsAny<WorkStep>(), It.IsAny<Action<WorkEnd>?>(), It.IsAny<Func<string?>?>())).Returns((Guid _, WorkStep step, Action<WorkEnd>? ended, Func<string?>? _) =>
        {
            asked?.Add(step);
            ended!(ends.TryDequeue(out WorkEnd? end) ? end : new WorkEnd(ActivityOutcome.Done));
            return true;
        });
        return followed;
    }

    private WorkspaceLoops Followed(Mock<IFollowUps> followed, TimeSpan? limitInterval = null) => new(workspaces.Object, prompts, activity, usage.Object, hub, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(30), limitInterval, following: () => followed.Object);

    [Fact]
    public async Task ARunTheAiCouldNotMake_IsNotCountedAndIsTriedAgainLater()
    {
        ConcurrentQueue<WorkEnd> ends = new([new WorkEnd(ActivityOutcome.Waiting, true, "usage limit"), new WorkEnd(ActivityOutcome.Waiting, true, "usage limit")]);
        WorkspaceLoops loops = Followed(Following(ends), TimeSpan.FromMilliseconds(60));

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal("The loop made all its runs.", Ended());
        Assert.Equal(3, Session.Prompts.Count);
        Assert.True(Waiting());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, null)]
    public async Task EachRun_IsFollowedWithTheCommitTheLoopAsksFor(bool commits, bool? expected)
    {
        List<WorkStep> asked = [];
        WorkspaceLoops loops = Followed(Following(new ConcurrentQueue<WorkEnd>(), asked));

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1, AutoCommit = commits }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        WorkStep step = Assert.Single(asked);
        Assert.Equal((ActivitySource.Loop, "go", expected), (step.Source, step.Text, step.Commit));
    }

    [Fact]
    public async Task ARunWaitsWhileOtherWorkIsStillOnItsWayToTheAi()
    {
        bool onItsWay = true;
        int asked = 0;
        Mock<IFollowUps> followed = new();
        followed.Setup(x => x.TryExpect(workspace.Id, It.IsAny<WorkStep>(), It.IsAny<Action<WorkEnd>?>(), It.IsAny<Func<string?>?>())).Returns((Guid _, WorkStep _, Action<WorkEnd>? ended, Func<string?>? _) =>
        {
            Interlocked.Increment(ref asked);

            if (Volatile.Read(ref onItsWay))
            {
                return false;
            }

            ended!(new WorkEnd(ActivityOutcome.Done));
            return true;
        });
        WorkspaceLoops loops = Followed(followed);
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Until(() => Volatile.Read(ref asked) > 2);
        Assert.Empty(prompter.Sessions);

        Volatile.Write(ref onItsWay, false);

        await Until(() => loops.Get(workspace.Id) is null);
        Assert.Single(Session.Prompts);
        followed.Verify(x => x.NotSent(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task ALoopWaitsWhileWhatFollowsTheWorkSaysSo()
    {
        bool waiting = true;
        Mock<IFollowUps> followed = Following(new ConcurrentQueue<WorkEnd>());
        followed.Setup(x => x.IsWaiting(workspace.Id)).Returns(() => waiting);
        WorkspaceLoops loops = Followed(followed);
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Task.Delay(150);
        Assert.Empty(prompter.Sessions);

        waiting = false;

        await Until(() => loops.Get(workspace.Id) is null);
        Assert.Single(Session.Prompts);
    }

    [Fact]
    public async Task TheLoopKeepsWhatItsPromptIsMadeOfAlsoAcrossARestartButOnlyPartsThatMakeIt()
    {
        using TempFolder data = new();
        using CancellationTokenSource server = new();
        WorkspaceLoops loops = Create();
        await loops.Open(data.Path, server.Token);
        PromptPart[] parts = [new PromptPart { SavedPromptId = Guid.NewGuid(), Name = "Ship", Text = "ship it" }, new PromptPart { Text = "test it" }];

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "  ship it\n\ntest it ", Parts = parts, IntervalSeconds = 3600 }, CancellationToken.None);

        Assert.Equal(parts, loops.Get(workspace.Id)!.Settings.Parts!);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });
        await server.CancelAsync();
        await Task.Delay(100);
        using CancellationTokenSource again = new();
        WorkspaceLoops restarted = Create();
        await restarted.Open(data.Path, again.Token);
        Assert.Equal(parts, restarted.Get(workspace.Id)!.Settings.Parts!);

        await restarted.Update(workspace.Id, new LoopSettings { Prompt = "ship it", Parts = [parts[0]], IntervalSeconds = 3600 }, null, CancellationToken.None);
        Assert.Equal([parts[0]], restarted.Get(workspace.Id)!.Settings.Parts!);

        // Parts that say something else than the prompt would name what is not sent.
        await restarted.Update(workspace.Id, new LoopSettings { Prompt = "delete it", Parts = [parts[0]], IntervalSeconds = 3600 }, null, CancellationToken.None);
        Assert.Null(restarted.Get(workspace.Id)!.Settings.Parts);

        await restarted.Update(workspace.Id, new LoopSettings { Prompt = "typed", Parts = [new PromptPart { Text = "typed" }], IntervalSeconds = 3600 }, null, CancellationToken.None);
        Assert.Null(restarted.Get(workspace.Id)!.Settings.Parts);
        await restarted.Cancel(workspace.Id);
        await again.CancelAsync();
    }

    [Fact]
    public async Task ALoopSurvivesARestartAndGoesOnWhereItWas()
    {
        using TempFolder data = new();
        using CancellationTokenSource server = new();
        WorkspaceLoops loops = Create();
        await loops.Open(data.Path, server.Token);
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 2, IntervalSeconds = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });
        await server.CancelAsync();
        await Task.Delay(100);
        using CancellationTokenSource again = new();
        WorkspaceLoops restarted = Create();

        await restarted.Open(data.Path, again.Token);

        Assert.Equal(1, restarted.Get(workspace.Id)?.Runs);
        await Until(() => restarted.Get(workspace.Id) is null);
        Assert.Equal(2, Session.Prompts.Count);
        await again.CancelAsync();
    }

    [Fact]
    public async Task Cancel_EndsALoopThatWaitsToTryAgainAtOnce()
    {
        ConcurrentQueue<WorkEnd> ends = new([new WorkEnd(ActivityOutcome.Waiting, true, "offline")]);
        WorkspaceLoops loops = Followed(Following(ends), TimeSpan.FromMinutes(10));
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None);
        await Until(Waiting);

        await loops.Cancel(workspace.Id);
        await Task.Delay(100);

        Assert.Null(loops.Get(workspace.Id));
        Assert.Single(Session.Prompts);
    }

    [Fact]
    public async Task ALoopThatWaitsToTryAgain_StillEndsWhenItsTimeIsUp()
    {
        ConcurrentQueue<WorkEnd> ends = new([new WorkEnd(ActivityOutcome.Waiting, true, "offline")]);
        WorkspaceLoops loops = Followed(Following(ends), TimeSpan.FromMinutes(10));

        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.ForDuration, DurationSeconds = 1 }, CancellationToken.None);
        await Until(Waiting);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal("The loop ran for the time it was given.", Ended());
        Assert.Single(Session.Prompts);
    }

    private IEnumerable<string> Sent() => prompter.Sessions.SelectMany(session => session.Prompts).Select(prompt => prompt.Text);

    // The prompt of each run is held back until the test lets it go.
    private TaskCompletionSource Held()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => release.Task.IsCompleted ? [new PromptMessageEvent { Text = "reply" }] : Slow(release.Task, "held reply"));
        return release;
    }

    [Fact]
    public async Task Update_ChangesWhatTheRunsAfterTheOneUnderWaySendAndKeepsTheSameLoop()
    {
        TaskCompletionSource release = Held();
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "first", Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1 } && prompter.Sessions.Count == 1 && Session.Prompts.Count == 1);
        DateTimeOffset started = loops.Get(workspace.Id)!.StartedAt;

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "  second  ", Condition = LoopCondition.Runs, Runs = 3 }, null, CancellationToken.None);

        LoopInfo info = loops.Get(workspace.Id)!;
        Assert.Equal(("second", 3, 1, true, started), (info.Settings.Prompt, info.Settings.Runs, info.Runs, info.IsRunning, info.StartedAt));
        Assert.Equal("second", Changes().Last().Loop!.Settings.Prompt);
        Assert.Equal(["first"], Sent());
        Assert.Empty(Session.Prompts[0].Steered);

        release.SetResult();
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["first", "second", "second"], Sent());
        Assert.Equal("The loop made all its runs.", Ended());
    }

    [Fact]
    public async Task Update_ShorteningTheIntervalEndsTheWaitUnderWayAndMovesWhenTheNextRunIsDue()
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600, Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });
        DateTimeOffset due = loops.Get(workspace.Id)!.NextRunAt!.Value;

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 1800, Condition = LoopCondition.Runs, Runs = 2 }, null, CancellationToken.None);
        Assert.Equal(due.AddSeconds(-1800), loops.Get(workspace.Id)!.NextRunAt);
        await Task.Delay(100);
        Assert.Single(Sent());

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 0, Condition = LoopCondition.Runs, Runs = 2 }, null, CancellationToken.None);

        await Until(() => loops.Get(workspace.Id) is null);
        Assert.Equal(2, Sent().Count());
    }

    [Fact]
    public async Task Update_LengtheningTheIntervalHoldsBackTheRunThatWasAboutDue()
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600 }, null, CancellationToken.None);
        await Task.Delay(1400);

        Assert.Single(Sent());
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Update_KeepsTheEndOfAWayOfEndingLeftAsItWasAndCountsAChangedOneFromNow()
    {
        using TempFolder data = new();
        using CancellationTokenSource server = new();
        TaskCompletionSource release = Held();
        WorkspaceLoops loops = Create();
        await loops.Open(data.Path, server.Token);
        DateTimeOffset? Deadline() => JsonNode.Parse(File.ReadAllText(Path.Combine(data.Path, "loops.json")))!["loops"]![workspace.Id.ToString()]!["deadline"]?.GetValue<DateTimeOffset>();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.ForDuration, DurationSeconds = 600 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1 });
        DateTimeOffset first = Deadline()!.Value;
        await Task.Delay(50);

        // What another way of ending went by says nothing about this one.
        await loops.Update(workspace.Id, new LoopSettings { Prompt = "other", Condition = LoopCondition.ForDuration, DurationSeconds = 600, Runs = 9 }, null, CancellationToken.None);

        Assert.Equal(first, Deadline());
        DateTimeOffset before = DateTimeOffset.UtcNow;

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "other", Condition = LoopCondition.ForDuration, DurationSeconds = 1200 }, null, CancellationToken.None);

        Assert.InRange(Deadline()!.Value, before.AddSeconds(1200), DateTimeOffset.UtcNow.AddSeconds(1200));
        DateTimeOffset chosen = DateTimeOffset.UtcNow.AddHours(2);

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "other", Condition = LoopCondition.UntilTime, Until = chosen }, null, CancellationToken.None);
        Assert.Equal(chosen, Deadline());

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "other", Condition = LoopCondition.Forever }, null, CancellationToken.None);
        Assert.Null(Deadline());

        // Once the server stops nothing more is written, so the folder can go.
        await server.CancelAsync();
        release.SetResult();
        await Task.Delay(100);
    }

    [Fact]
    public async Task Update_ToAShorterLengthOfTimeEndsTheLoopThen()
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600, Condition = LoopCondition.ForDuration, DurationSeconds = 600 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600, Condition = LoopCondition.ForDuration, DurationSeconds = 1 }, null, CancellationToken.None);

        await Until(() => loops.Get(workspace.Id) is null);
        Assert.Equal("The loop ran for the time it was given.", Ended());
    }

    [Theory]
    [InlineData(" ", 0, LoopCondition.Forever, null, "The loop's prompt is empty.")]
    [InlineData("new", 86401, LoopCondition.Forever, null, "The interval must be between 0 seconds and 24 hours.")]
    [InlineData("new", 0, LoopCondition.Runs, null, "Choose how many runs the loop makes.")]
    [InlineData("new", 0, LoopCondition.Runs, 0, "Choose how many runs the loop makes.")]
    [InlineData("new", 0, LoopCondition.UntilTime, null, "Choose when the loop ends.")]
    [InlineData("new", 0, LoopCondition.ForDuration, null, "Choose how long the loop runs.")]
    [InlineData("new", 0, LoopCondition.UntilWindow, null, "Choose the usage window to watch.")]
    public async Task Update_RefusesSettingsThatAreNotValidAndLeavesTheLoopAsItWas(string prompt, int interval, LoopCondition condition, int? runs, string message)
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600 }, CancellationToken.None);
        LoopSettings before = loops.Get(workspace.Id)!.Settings;

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => loops.Update(workspace.Id, new LoopSettings { Prompt = prompt, IntervalSeconds = interval, Condition = condition, Runs = runs }, null, CancellationToken.None));

        Assert.Equal(message, refused.Message);
        Assert.Equal(before, loops.Get(workspace.Id)!.Settings);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Update_RefusesANumberOfRunsThatWasReachedUnlessItsLastRunIsUnderWay()
    {
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => loops.Update(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, null, CancellationToken.None));
        await loops.Update(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600, Condition = LoopCondition.Runs, Runs = 2 }, null, CancellationToken.None);

        Assert.Equal("The loop has made 1 run already. Choose more than that, or cancel the loop.", refused.Message);
        Assert.Equal(2, loops.Get(workspace.Id)!.Settings.Runs);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task Update_ToAsManyRunsAsWereMadeMakesTheRunUnderWayTheLast()
    {
        TaskCompletionSource release = Held();
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go" }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: true } && prompter.Sessions.Count == 1);

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, null, CancellationToken.None);
        release.SetResult();

        await Until(() => loops.Get(workspace.Id) is null);
        Assert.Equal("The loop made all its runs.", Ended());
        Assert.Single(Sent());
    }

    [Fact]
    public async Task Update_RefusesWithoutALoopAlsoForOneThatEndedWhileTheWindowsWereRead()
    {
        WorkspaceLoops loops = Create();
        RequestException none = await Assert.ThrowsAsync<RequestException>(() => loops.Update(workspace.Id, new LoopSettings { Prompt = "go" }, null, CancellationToken.None));
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600 }, CancellationToken.None);
        TaskCompletionSource<UsageStatus> reading = new();
        usage.Setup(x => x.Get(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).Returns(reading.Task);
        Task changing = loops.Update(workspace.Id, new LoopSettings { Prompt = "new", Condition = LoopCondition.UntilWindow, Window = "5 hours", Percent = 50 }, null, CancellationToken.None);

        await loops.Cancel(workspace.Id);
        reading.SetResult(Status(10));
        RequestException ended = await Assert.ThrowsAsync<RequestException>(() => changing);

        Assert.Equal(("No loop runs in this workspace.", "The loop has ended."), (none.Message, ended.Message));
        Assert.Null(loops.Get(workspace.Id));
        Assert.Null(Changes().Last().Loop);
    }

    [Fact]
    public async Task Update_EndsTheWaitOfALoopThatCouldNotRunAndTriesWithWhatItWasChangedTo()
    {
        ConcurrentQueue<WorkEnd> ends = new([new WorkEnd(ActivityOutcome.Waiting, true, "offline")]);
        WorkspaceLoops loops = Followed(Following(ends), TimeSpan.FromMinutes(10));
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id)?.LimitCheckAt is not null);

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "try this", Condition = LoopCondition.Runs, Runs = 1 }, null, CancellationToken.None);

        await Until(() => loops.Get(workspace.Id) is null);
        Assert.Equal(["go", "try this"], Sent());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, null)]
    public async Task Update_ChangesWhetherTheRunsAfterItAreCommitted(bool commits, bool? expected)
    {
        List<WorkStep> asked = [];
        WorkspaceLoops loops = Followed(Following(new ConcurrentQueue<WorkEnd>(), asked));
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600, Condition = LoopCondition.Runs, Runs = 2, AutoCommit = !commits }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });

        await loops.Update(workspace.Id, new LoopSettings { Prompt = "go", Condition = LoopCondition.Runs, Runs = 2, AutoCommit = commits }, null, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal([commits ? null : (bool?)true, expected], asked.Select(step => step.Commit));
    }

    private SavedPrompt Saved(string name, string text) => new() { Id = Guid.NewGuid(), Name = name, Prompt = text };

    // Its prompt is made of the saved prompts as they are given and one of the user's own.
    private LoopSettings MadeOf(int runs, params SavedPrompt[] saved)
    {
        List<PromptPart> parts = [.. saved.Select(PromptPart.From), new PromptPart { Text = "and mine" }];
        return new LoopSettings { Prompt = PromptPart.Join(parts), Parts = parts, Condition = LoopCondition.Runs, Runs = runs };
    }

    private void Keeps(IReadOnlyList<SavedPrompt> global, params SavedPrompt[] own)
    {
        host.Mock.Setup(x => x.Get()).Returns(new AiEnvironment { SavedPrompts = global });
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { SavedPrompts = own, DisabledPrompts = [.. global.Select(prompt => prompt.Id)] });
    }

    [Fact]
    public async Task FollowSavedPrompts_TakesTheirNewNamesAndTextsIntoTheLoopFromTheNextRunOn()
    {
        TaskCompletionSource release = Held();
        SavedPrompt global = Saved("Review", "review it");
        SavedPrompt own = Saved("Ship", "ship it");
        Keeps([global], own);
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, MadeOf(2, global, own), CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1 } && prompter.Sessions.Count == 1 && Session.Prompts.Count == 1);

        // The global one was turned off by the workspace, which leaves it the one the loop uses.
        Keeps([global with { Prompt = "review all of it" }], own with { Name = "Release", Prompt = "release it" });
        await loops.FollowSavedPrompts();

        LoopSettings followed = loops.Get(workspace.Id)!.Settings;
        Assert.Equal("review all of it\n\nrelease it\n\nand mine", followed.Prompt);
        Assert.Equal(["Review", "Release", "Custom"], followed.Parts!.Select(part => part.Title));
        Assert.Equal(followed, Changes().Last().Loop!.Settings);

        release.SetResult();
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["review it\n\nship it\n\nand mine", "review all of it\n\nrelease it\n\nand mine"], Sent());
    }

    [Fact]
    public async Task FollowSavedPrompts_LeavesADeletedOneAsItWasAndSaysNothingWhenNothingChanged()
    {
        SavedPrompt saved = Saved("Ship", "ship it");
        Keeps([], saved);
        WorkspaceLoops loops = Create();
        await loops.Start(workspace.Id, MadeOf(5, saved) with { IntervalSeconds = 3600 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });
        int told = Changes().Count;

        await loops.FollowSavedPrompts();
        Keeps([]);
        await loops.FollowSavedPrompts();

        Assert.Equal("ship it\n\nand mine", loops.Get(workspace.Id)!.Settings.Prompt);
        Assert.Equal(told, Changes().Count);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task FollowSavedPrompts_ForANewNameAloneKeepsWaitingAfterARunThatCouldNotBeMade()
    {
        ConcurrentQueue<WorkEnd> ends = new([new WorkEnd(ActivityOutcome.Waiting, true, "offline")]);
        SavedPrompt saved = Saved("Ship", "ship it");
        Keeps([], saved);
        WorkspaceLoops loops = Followed(Following(ends), TimeSpan.FromMinutes(10));
        await loops.Start(workspace.Id, MadeOf(1, saved), CancellationToken.None);
        await Until(() => loops.Get(workspace.Id)?.LimitCheckAt is not null);

        Keeps([], saved with { Name = "Release" });
        await loops.FollowSavedPrompts();
        await Task.Delay(200);

        Assert.Equal("Release", loops.Get(workspace.Id)!.Settings.Parts![0].Name);
        Assert.NotNull(loops.Get(workspace.Id)!.LimitCheckAt);
        Assert.Single(Sent());

        // A new text is something else to try.
        Keeps([], saved with { Prompt = "release it" });
        await loops.FollowSavedPrompts();
        await Until(() => loops.Get(workspace.Id) is null);

        Assert.Equal(["ship it\n\nand mine", "release it\n\nand mine"], Sent());
    }

    [Fact]
    public async Task StartAndUpdate_TakeASavedPromptAsItIsNowAlsoWhenTheClientSentAnOlderText()
    {
        SavedPrompt saved = Saved("Ship", "ship it");
        Keeps([], saved with { Prompt = "release it" });
        WorkspaceLoops loops = Create();

        await loops.Start(workspace.Id, MadeOf(5, saved) with { IntervalSeconds = 3600 }, CancellationToken.None);
        Assert.Equal("release it\n\nand mine", loops.Get(workspace.Id)!.Settings.Prompt);

        await loops.Update(workspace.Id, MadeOf(6, saved) with { IntervalSeconds = 3600 }, null, CancellationToken.None);
        Assert.Equal("release it\n\nand mine", loops.Get(workspace.Id)!.Settings.Prompt);
        await loops.Cancel(workspace.Id);
    }

    [Fact]
    public async Task ARestoredLoop_TakesItsSavedPromptsAsTheyAreNow()
    {
        using TempFolder data = new();
        using CancellationTokenSource server = new();
        SavedPrompt saved = Saved("Ship", "ship it");
        Keeps([], saved);
        WorkspaceLoops loops = Create();
        await loops.Open(data.Path, server.Token);
        await loops.Start(workspace.Id, MadeOf(5, saved) with { IntervalSeconds = 3600 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });
        await server.CancelAsync();
        await Task.Delay(100);
        Keeps([], saved with { Prompt = "release it" });
        using CancellationTokenSource again = new();
        WorkspaceLoops restarted = Create();

        await restarted.Open(data.Path, again.Token);

        Assert.Equal("release it\n\nand mine", restarted.Get(workspace.Id)!.Settings.Prompt);
        await again.CancelAsync();
    }

    [Fact]
    public async Task AChangedLoopGoesOnAsChangedAfterARestart()
    {
        using TempFolder data = new();
        using CancellationTokenSource server = new();
        WorkspaceLoops loops = Create();
        await loops.Open(data.Path, server.Token);
        await loops.Start(workspace.Id, new LoopSettings { Prompt = "go", IntervalSeconds = 3600 }, CancellationToken.None);
        await Until(() => loops.Get(workspace.Id) is { Runs: 1, IsRunning: false });
        await loops.Update(workspace.Id, new LoopSettings { Prompt = "changed", IntervalSeconds = 1800, Condition = LoopCondition.Runs, Runs = 5 }, null, CancellationToken.None);
        LoopInfo changed = loops.Get(workspace.Id)!;
        await server.CancelAsync();
        await Task.Delay(100);
        using CancellationTokenSource again = new();
        WorkspaceLoops restarted = Create();

        await restarted.Open(data.Path, again.Token);

        LoopInfo restored = restarted.Get(workspace.Id)!;
        Assert.Equal((changed.Settings, 1, changed.NextRunAt), (restored.Settings, restored.Runs, restored.NextRunAt));
        await again.CancelAsync();
    }
}
