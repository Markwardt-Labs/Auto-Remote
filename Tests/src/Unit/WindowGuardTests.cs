namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class WindowGuardTests : IDisposable
{
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan span) => now += span;
    }

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IUsageService> usage = new();

    private readonly Mock<IPrompterHost> host = new();

    private readonly EventHub hub = new();

    private readonly ManualTime time = new();

    private readonly CancellationTokenSource stopping = new();

    private readonly List<RemoteEvent> published = [];

    private readonly List<(bool Resumed, string Text)> marked = [];

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.ClaudeCode };

    private readonly WindowGuard guard;

    private bool busy = true;

    private UsageStatus? reading;

    private UsageStatus? fresh;

    private bool unfinished;

    public WindowGuardTests()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        host.Setup(x => x.Get()).Returns(new AiEnvironment());
        prompts.Setup(x => x.IsBusy(workspace.Id)).Returns(() => busy);
        prompts.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        // What is shown in place of a prompt is shown as soon as it is announced, as if the prompt was on its way at once.
        prompts.Setup(x => x.ShowAs(workspace.Id, It.IsAny<string>(), It.IsAny<Action>())).Callback<Guid, string, Action>((_, _, shown) => shown());
        usage.Setup(x => x.Get(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(() => reading!);
        usage.Setup(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(() => fresh);
        hub.Subscribe(published.Add);
        guard = new WindowGuard(workspaces.Object, prompts.Object, usage.Object, host.Object, hub, time, null, (_, _) => Task.FromResult(unfinished), mark: (_, resumed, text) => marked.Add((resumed, text))) { CheckEvery = TimeSpan.FromDays(1) };
        guard.Open(stopping.Token);
    }

    public void Dispose() => stopping.Cancel();

    // The windows are to reset before a check 15 minutes on and after the first one, unless a test says otherwise.
    private UsageStatus Status(double five, double week = 10) => Resetting(five, week, TimeSpan.FromMinutes(14));

    private UsageStatus Resetting(double five, double week, TimeSpan? within)
    {
        DateTimeOffset? reset = time.GetUtcNow() + within;
        return new() { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "5h", PercentUsed = five, WindowMinutes = 300, ResetsAt = reset }, new UsagePeriod { Name = "7d", PercentUsed = week, WindowMinutes = 10080, ResetsAt = reset }] };
    }

    private int Resumes() => prompts.Invocations.Count(call => call.Method.Name == nameof(IPromptService.Prompt) && call.Arguments[1] is "resume unfinished work");

    private async Task After(TimeSpan span)
    {
        time.Advance(span);
        await guard.Sweep(CancellationToken.None);
    }

    private void Works(bool working = true) => hub.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = working });

    private void Said(string text) => hub.Publish(new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspace.Id, Message = new ChatMessage { Role = MessageRole.User, Text = text } });

    private async Task Paused(double percent = 96)
    {
        reading = Status(percent);
        Works();
        await guard.Sweep(CancellationToken.None);
    }

    private IEnumerable<LimitPause?> Changes() => published.Where(item => item.Kind == RemoteEventKind.LimitPauseChanged).Select(item => item.LimitPause);

    [Fact]
    public async Task Sweep_TellsTheAiToPauseWhenAWindowIsAtTheMaximumWhileItWorks()
    {
        await Paused(96);

        prompts.Verify(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>()), Times.Once);
        LimitPause pause = guard.Get(workspace.Id)!;
        Assert.Equal(("5h", 96d, 95d), (pause.Window, pause.PercentUsed, pause.MaxPercent));
        Assert.Equal((time.GetUtcNow(), time.GetUtcNow().AddMinutes(2)), (pause.PausedAt, pause.NextCheckAt));
        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal([pause], Changes());
    }

    [Theory]
    [InlineData(95, true)]
    [InlineData(94.9, false)]
    public async Task Sweep_PausesFromExactlyTheMaximumOn(double percent, bool paused)
    {
        await Paused(percent);

        Assert.Equal(paused, guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task Sweep_UsesTheMaximumOfTheProviderOfTheWorkspaceAndTheFullestWindowThatIsPastIt()
    {
        host.Setup(x => x.Get()).Returns(new AiEnvironment { ClaudeMaxWindowPercent = 70, CodexMaxWindowPercent = 99 });
        reading = Status(71, 80);
        Works();

        await guard.Sweep(CancellationToken.None);

        Assert.Equal(("7d", 80d, 70d), (guard.Get(workspace.Id)!.Window, guard.Get(workspace.Id)!.PercentUsed, guard.Get(workspace.Id)!.MaxPercent));
    }

    [Fact]
    public async Task Sweep_HoldsEachProviderToItsOwnMaximum()
    {
        host.Setup(x => x.Get()).Returns(new AiEnvironment { ClaudeMaxWindowPercent = 99, CodexMaxWindowPercent = 80 });
        WorkspaceInfo codex = workspace with { Id = Guid.NewGuid(), Service = AiService.Codex };
        workspaces.Setup(x => x.Get(codex.Id, It.IsAny<CancellationToken>())).ReturnsAsync(codex);
        prompts.Setup(x => x.Prompt(codex.Id, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        reading = Status(90);
        usage.Setup(x => x.Get(AiService.Codex, It.IsAny<CancellationToken>())).ReturnsAsync(Status(90));
        Works();
        hub.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = codex.Id, Working = true });

        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.True(guard.IsPaused(codex.Id));
        Assert.Equal(80d, guard.Get(codex.Id)!.MaxPercent);
    }

    [Theory]
    [InlineData("opus", "go", true)]
    [InlineData("claude-opus-5-5", "go", true)]
    [InlineData("sonnet", "go", false)]
    [InlineData("sonnet", "go\nRun with model: opus", true)]
    [InlineData("opus", "go\nRun with model: haiku", false)]
    [InlineData(null, "go", true)]
    public async Task Hold_CountsTheWindowOfAModelOnlyForThatModel(string? model, string text, bool holds)
    {
        busy = false;
        prompts.Setup(x => x.Model(workspace.Id, true, It.IsAny<CancellationToken>())).ReturnsAsync(model);
        reading = new() { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "Week (Opus)", Scope = "Opus", PercentUsed = 99, WindowMinutes = 10080, ResetsAt = time.GetUtcNow().AddDays(1) }] };

        Assert.Equal(holds, await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None, text));
    }

    [Fact]
    public async Task AWorkspaceOfAProviderThatReportsNoUsageIsNeverReadOrHeld()
    {
        WorkspaceInfo local = workspace with { Id = Guid.NewGuid(), Service = AiService.Local };
        workspaces.Setup(x => x.Get(local.Id, It.IsAny<CancellationToken>())).ReturnsAsync(local);
        usage.Setup(x => x.Get(AiService.Local, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.Local, Windows = [new UsagePeriod { Name = "odd", PercentUsed = 100, WindowMinutes = 60 }] });
        hub.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = local.Id, Working = true });

        await guard.Sweep(CancellationToken.None);

        Assert.False(await guard.Hold(local.Id, AiService.Local, CancellationToken.None));
        Assert.Null(await guard.Over(local.Id, AiService.Local, "go", CancellationToken.None));
        Assert.False(guard.IsPaused(local.Id));
        usage.Verify(x => x.Get(AiService.Local, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Hold_PausesAnIdleWorkspaceWithoutSendingAnythingWhenAWindowIsAtTheMaximumAndLetsItGoOnceTheyAreBelowIt()
    {
        busy = false;
        reading = Status(96);

        bool held = await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None);

        Assert.True(held);
        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal(("5h", 96d, 95d), (guard.Get(workspace.Id)!.Window, guard.Get(workspace.Id)!.PercentUsed, guard.Get(workspace.Id)!.MaxPercent));
        Assert.NotNull(Changes().Single());
        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.True(await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None));

        fresh = Status(96);
        time.Advance(TimeSpan.FromMinutes(15));
        await guard.Sweep(CancellationToken.None);
        Assert.True(guard.IsPaused(workspace.Id));

        fresh = Status(60);
        time.Advance(TimeSpan.FromMinutes(15));
        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Null(Changes().Last());
        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Hold_LeavesAWorkspaceAloneWhenNoWindowIsAtTheMaximumOrTheWindowsCannotBeRead()
    {
        reading = Status(94);
        Assert.False(await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None));

        usage.Setup(x => x.Get(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ThrowsAsync(new PromptException(PromptFailureKind.Connection, "offline"));
        Assert.False(await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None));

        Assert.False(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task Sweep_LeavesAWorkspaceAloneWhoseAiDoesNotWorkOrWhoseProviderReportsNoWindows()
    {
        reading = Status(99);
        await guard.Sweep(CancellationToken.None);
        Works();
        Works(false);
        await guard.Sweep(CancellationToken.None);
        Works();
        reading = new UsageStatus { Service = AiService.ClaudeCode };
        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Sweep_PausesOnlyOnceAndReadsTheWindowsOncePerProvider()
    {
        await Paused();
        await guard.Sweep(CancellationToken.None);

        prompts.Verify(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(Changes());
    }

    [Fact]
    public async Task Sweep_DoesNotPauseWhenThePausePromptIsRefusedAndTriesAgainNextTime()
    {
        prompts.SetupSequence(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The workspace is stopping.")).Returns(Task.CompletedTask);

        await Paused();
        Assert.False(guard.IsPaused(workspace.Id));
        await guard.Sweep(CancellationToken.None);

        Assert.True(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task Sweep_ReadsTheWindowsAgainOnlyWhenTheTwoMinutesAreOverAndKeepsThePauseWhileTheyAreStillPastTheMaximum()
    {
        await Paused(96);
        fresh = Status(97);

        time.Advance(TimeSpan.FromSeconds(119));
        await guard.Sweep(CancellationToken.None);
        usage.Verify(x => x.Refresh(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>()), Times.Never);

        time.Advance(TimeSpan.FromSeconds(1));
        await guard.Sweep(CancellationToken.None);

        usage.Verify(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>()), Times.Once);
        LimitPause pause = guard.Get(workspace.Id)!;
        Assert.Equal((97d, time.GetUtcNow().AddMinutes(2)), (pause.PercentUsed, pause.NextCheckAt));
        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(2, Changes().Count());
    }

    [Fact]
    public async Task Sweep_TellsTheAiToResumeOnceNoWindowIsPastTheMaximumAndEndsThePause()
    {
        await Paused(96);
        busy = false;
        fresh = Status(60);
        time.Advance(TimeSpan.FromMinutes(15));

        await guard.Sweep(CancellationToken.None);

        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", true, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Null(guard.Get(workspace.Id));
        Assert.Null(Changes().Last());
    }

    [Fact]
    public async Task Sweep_NotesThePauseAndTheResumeInPlaceOfWhatTheAiIsTold()
    {
        await Paused(96);
        busy = false;
        fresh = Status(60);
        await After(TimeSpan.FromMinutes(15));

        Assert.Equal([(false, "Paused automatically: the 5h usage window is at 96%, at or past the maximum of 95%."), (true, "Resumed automatically: the 5h usage window no longer holds the work back.")], marked);
        prompts.Verify(x => x.ShowAs(workspace.Id, "pause current work", It.IsAny<Action>()), Times.Once);
        prompts.Verify(x => x.ShowAs(workspace.Id, "resume unfinished work", It.IsAny<Action>()), Times.Once);
    }

    [Fact]
    public async Task Hold_NotesThePauseAndTheResumeOfWorkThatWasOnlyHeldBackOnce()
    {
        busy = false;
        reading = Status(96);
        await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None);
        await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None);
        fresh = Status(60);
        await After(TimeSpan.FromMinutes(15));

        Assert.Equal([false, true], marked.Select(note => note.Resumed));
    }

    [Fact]
    public async Task Continue_NotesThatTheUserLetTheWorkGoOnPastTheMaximum()
    {
        await WentOn();

        Assert.Equal((true, "Resumed past the maximum of the 5h usage window, as you asked."), marked[^1]);
    }

    [Fact]
    public async Task Sweep_TakesBackWhatItWasToShowWhenThePausePromptIsRefused()
    {
        prompts.Setup(x => x.ShowAs(workspace.Id, It.IsAny<string>(), It.IsAny<Action>()));
        prompts.Setup(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("no"));

        await Paused(96);

        prompts.Verify(x => x.Forget(workspace.Id, "pause current work"), Times.Once);
        Assert.Empty(marked);
    }

    [Fact]
    public async Task Sweep_WaitsForTheAiToBeIdleBeforeTellingItToResumeWithoutReadingTheWindowsAgainMeanwhile()
    {
        await Paused(96);
        fresh = Status(60);
        time.Advance(TimeSpan.FromMinutes(15));

        await guard.Sweep(CancellationToken.None);

        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.True(guard.IsPaused(workspace.Id));

        busy = false;
        time.Advance(TimeSpan.FromDays(1));
        await guard.Sweep(CancellationToken.None);

        usage.Verify(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>()), Times.Once);
        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", true, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task Sweep_KeepsThePauseWhenTheWindowsCannotBeReadAndTriesTheResumeAgainWhenItIsRefused()
    {
        await Paused(96);
        busy = false;
        fresh = null;
        time.Advance(TimeSpan.FromMinutes(15));
        await guard.Sweep(CancellationToken.None);
        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal(time.GetUtcNow().AddMinutes(2), guard.Get(workspace.Id)!.NextCheckAt);

        fresh = Status(10);
        prompts.SetupSequence(x => x.Prompt(workspace.Id, "resume unfinished work", true, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("Git is running.")).Returns(Task.CompletedTask);
        time.Advance(TimeSpan.FromMinutes(15));
        await guard.Sweep(CancellationToken.None);
        Assert.True(guard.IsPaused(workspace.Id));

        time.Advance(TimeSpan.FromDays(1));
        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", true, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task AMessageTheUserSendsDoesNotEndThePauseBecauseOnlyAConfirmedPromptLetsTheWorkspaceIgnoreTheMaximum()
    {
        await Paused();

        Said("pause current work");
        Said("resume unfinished work");
        Said("do something else");

        Assert.True(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task Over_RefusesAPromptWhileAWindowIsAtTheMaximumShowingThePauseOrTheWindowButNeverThePausePrompt()
    {
        reading = Status(96);
        LimitPause fresh = (await guard.Over(workspace.Id, AiService.ClaudeCode, "go", CancellationToken.None))!;
        Assert.Equal(("5h", 96d, 95d), (fresh.Window, fresh.PercentUsed, fresh.MaxPercent));
        Assert.False(guard.IsPaused(workspace.Id));

        await Paused(97);
        LimitPause paused = (await guard.Over(workspace.Id, AiService.ClaudeCode, "go", CancellationToken.None))!;
        Assert.Equal(guard.Get(workspace.Id), paused);

        Assert.Null(await guard.Over(workspace.Id, AiService.ClaudeCode, "pause current work", CancellationToken.None));
        reading = Status(10);
        guard.Cancel(workspace.Id);
        Assert.Null(await guard.Over(workspace.Id, AiService.ClaudeCode, "go", CancellationToken.None));
    }

    [Fact]
    public async Task Exempt_EndsThePauseWithoutResumingAndKeepsTheAiFromBeingPausedUntilTheWorkIsDone()
    {
        await Paused(96);

        guard.Exempt(workspace.Id);

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Null(Changes().Last());
        Assert.Null(await guard.Over(workspace.Id, AiService.ClaudeCode, "go", CancellationToken.None));
        Assert.False(await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None));
        prompts.Verify(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>()), Times.Once);

        await guard.Sweep(CancellationToken.None);
        Assert.False(guard.IsPaused(workspace.Id));
        prompts.Verify(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>()), Times.Once);

        Works(false);
        Works();
        await guard.Sweep(CancellationToken.None);

        Assert.True(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task Exempt_LastsUntilTheWorkTheNextPromptStartsIsDoneAndUnexemptTakesItBack()
    {
        reading = Status(99);
        guard.Exempt(workspace.Id);
        Works(false);
        Works();
        await guard.Sweep(CancellationToken.None);
        Assert.False(guard.IsPaused(workspace.Id));
        Works(false);
        Works();
        await guard.Sweep(CancellationToken.None);
        Assert.True(guard.IsPaused(workspace.Id));

        guard.Cancel(workspace.Id);
        guard.Exempt(workspace.Id);
        guard.Unexempt(workspace.Id);
        Works(false);
        Works();
        await guard.Sweep(CancellationToken.None);

        Assert.True(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task Cancel_EndsThePauseWithoutResumingAndDoesNotPauseTheAiAgainWhileItFinishesWhatItIsDoing()
    {
        await Paused(96);
        busy = false;
        fresh = Status(10);

        guard.Cancel(workspace.Id);
        time.Advance(TimeSpan.FromMinutes(30));
        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Null(Changes().Last());
        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>()), Times.Once);

        reading = Status(99);
        await guard.Sweep(CancellationToken.None);
        Assert.False(guard.IsPaused(workspace.Id));

        Works(false);
        Works();
        await guard.Sweep(CancellationToken.None);
        Assert.True(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task StoppingTheWorkEndsThePauseSoNothingResumesWhatTheUserStopped()
    {
        await Paused();

        hub.Publish(new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = workspace.Id, State = WorkspaceState.Stopping });

        Assert.False(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task AWorkspaceThatIsGoneIsForgottenAndItsPauseEnds()
    {
        await Paused();
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("No such workspace."));

        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Null(Changes().Last());
    }

    [Fact]
    public async Task Sweep_SkipsAProviderWhoseWindowsCannotBeRead()
    {
        usage.Setup(x => x.Get(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ThrowsAsync(new PromptException(PromptFailureKind.Connection, "offline"));
        Works();

        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
    }

    // Paused at 96% while its AI works, and let go on while the window is still there.
    private async Task WentOn()
    {
        await Paused(96);
        fresh = Status(96);
        await guard.Continue(workspace.Id, CancellationToken.None);
    }

    // The AI ends its work, with nothing busy afterwards.
    private void Ends()
    {
        busy = false;
        Works(false);
    }

    // Whether the maximum of the settings holds the idle workspace at 96%, which it does not while it was let go on.
    private async Task<bool> IsHeldAgain()
    {
        reading = Status(96);
        return await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None);
    }

    private void Resumed(Times times) => prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", It.IsAny<bool>(), It.IsAny<CancellationToken>()), times);

    [Fact]
    public async Task Continue_RefusesAWorkspaceThatIsNotPaused()
    {
        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => guard.Continue(workspace.Id, CancellationToken.None));

        Assert.Contains("not paused", refused.Message);
        usage.Verify(x => x.Refresh(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>()), Times.Never);
        Resumed(Times.Never());
    }

    [Fact]
    public async Task Continue_TellsThePausedAiToResumeAtOnceAlsoWhileItStillWorksAndEndsThePause()
    {
        await WentOn();

        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", false, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Null(Changes().Last());
    }

    [Fact]
    public async Task Continue_ReleasesWorkThatWasOnlyHeldBackWithoutSendingAnything()
    {
        reading = Status(96);
        Assert.True(await guard.Hold(workspace.Id, AiService.ClaudeCode, CancellationToken.None));
        fresh = Status(96);

        await guard.Continue(workspace.Id, CancellationToken.None);

        Assert.False(await IsHeldAgain());
        Resumed(Times.Never());
    }

    [Fact]
    public async Task AWorkspaceThatWentOnIsOnlyPausedOnceAWindowIsUsedUp()
    {
        await WentOn();
        Works();

        reading = Status(99.9);
        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Null(await guard.Over(workspace.Id, AiService.ClaudeCode, "more", CancellationToken.None));

        reading = Status(100);
        LimitPause? over = await guard.Over(workspace.Id, AiService.ClaudeCode, "more", CancellationToken.None);
        await guard.Sweep(CancellationToken.None);

        Assert.Equal((100d, 100d, false), (over!.PercentUsed, over.MaxPercent, over.CanContinue));
        Assert.Equal((100d, 100d, false), (guard.Get(workspace.Id)!.PercentUsed, guard.Get(workspace.Id)!.MaxPercent, guard.Get(workspace.Id)!.CanContinue));
        await Assert.ThrowsAsync<RequestException>(async () =>
        {
            fresh = Status(100);
            await guard.Continue(workspace.Id, CancellationToken.None);
        });
    }

    [Fact]
    public async Task APauseAtAUsedUpWindowOfAWorkspaceThatWentOnResumesItAfterTheReset()
    {
        await WentOn();
        Works();
        reading = Status(100);
        await guard.Sweep(CancellationToken.None);
        busy = false;
        fresh = Status(0);
        time.Advance(TimeSpan.FromMinutes(15));

        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        Resumed(Times.Exactly(2));
        // The window has reset, so the maximum of the settings is back.
        Assert.True(await IsHeldAgain());
    }

    [Fact]
    public async Task Continue_RefusesOnceTheWindowIsUsedUpByNowAndThePauseShowsTheNewReading()
    {
        await Paused(96);
        fresh = Status(100);

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => guard.Continue(workspace.Id, CancellationToken.None));

        Assert.Contains("5h usage window is used up", refused.Message);
        Assert.Equal((100d, false), (guard.Get(workspace.Id)!.PercentUsed, guard.Get(workspace.Id)!.CanContinue));
        Assert.Equal(100d, Changes().Last()!.PercentUsed);
        Resumed(Times.Never());
    }

    [Theory]
    [InlineData(96, true)]
    [InlineData(100, false)]
    public async Task Continue_GoesByTheReadingOfThePauseWhenTheWindowsCannotBeRead(double percent, bool goes)
    {
        await Paused(percent);
        fresh = null;

        Exception? refused = await Record.ExceptionAsync(() => guard.Continue(workspace.Id, CancellationToken.None));

        Assert.Equal((goes, !goes), (refused is null, guard.IsPaused(workspace.Id)));
        Resumed(goes ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task Continue_ThatTheAiCannotBeToldKeepsThePauseAndTheMaximum()
    {
        await Paused(96);
        fresh = Status(96);
        prompts.Setup(x => x.Prompt(workspace.Id, "resume unfinished work", It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("Git is running."));

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => guard.Continue(workspace.Id, CancellationToken.None));

        Assert.Equal(("Git is running.", true), (refused.Message, guard.IsPaused(workspace.Id)));
        hub.Publish(new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = Guid.NewGuid() });
        Ends();
        Works();
        reading = Status(96);
        Assert.NotNull(await guard.Over(workspace.Id, AiService.ClaudeCode, "more", CancellationToken.None));
    }

    [Fact]
    public async Task TheMaximumComesBackOnceNothingIsLeftToRunAtTwoChecksInARow()
    {
        await WentOn();
        unfinished = true;
        Ends();

        await guard.Sweep(CancellationToken.None);
        await guard.Sweep(CancellationToken.None);
        Assert.False(await IsHeldAgain());

        unfinished = false;
        await guard.Sweep(CancellationToken.None);
        Assert.False(await IsHeldAgain());
        await guard.Sweep(CancellationToken.None);

        Assert.True(await IsHeldAgain());
    }

    [Fact]
    public async Task WorkThatStartsAgainBetweenTwoChecksKeepsTheWorkspaceGoing()
    {
        await WentOn();
        Ends();
        await guard.Sweep(CancellationToken.None);

        Works();
        Works(false);
        await guard.Sweep(CancellationToken.None);

        Assert.False(await IsHeldAgain());
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task APromptJoinsWhatTheWorkspaceWentOnForAndOneThatComesAfterItIsHeldToTheMaximumAtOnce(bool working, bool toCome, bool refused)
    {
        await WentOn();
        unfinished = toCome;

        if (!working)
        {
            Ends();
        }

        reading = Status(96);
        LimitPause? over = await guard.Over(workspace.Id, AiService.ClaudeCode, "more", CancellationToken.None);

        Assert.Equal(refused ? 95d : null, over?.MaxPercent);
    }

    [Theory]
    [InlineData(10, 10, true)]
    [InlineData(null, 10, false)]
    [InlineData(10, 99, false)]
    [InlineData(95, 10, false)]
    public async Task TheMaximumComesBackOnceTheWindowItWasPausedForIsReadBelowItAndNoOtherIsPastIt(int? five, int week, bool back)
    {
        await WentOn();
        Works();
        reading = Status(five ?? 0, week);

        if (five is null)
        {
            reading = reading with { Windows = [reading.Windows[1]] };
        }

        await guard.Sweep(CancellationToken.None);

        Assert.False(guard.IsPaused(workspace.Id));
        Ends();
        unfinished = true;
        Assert.Equal(back, await IsHeldAgain());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppingTheWorkOrCancellingEndsGoingOn(bool stopped)
    {
        await WentOn();

        if (stopped)
        {
            hub.Publish(new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = workspace.Id, State = WorkspaceState.Stopping });
        }
        else
        {
            guard.Cancel(workspace.Id);
        }

        Ends();
        unfinished = true;

        Assert.True(await IsHeldAgain());
    }

    [Fact]
    public async Task ACheckThatIsDueWhileTheUserLetsTheWorkspaceGoOnDoesNotTellTheAiToResumeAgain()
    {
        await Paused(96);
        busy = false;
        time.Advance(TimeSpan.FromMinutes(15));
        TaskCompletionSource<UsageStatus?> first = new();
        usage.SetupSequence(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>())).Returns(first.Task).ReturnsAsync(Status(10));

        Task going = guard.Continue(workspace.Id, CancellationToken.None);
        Task checking = guard.Sweep(CancellationToken.None);
        Assert.False(checking.IsCompleted);
        first.SetResult(Status(96));
        await going;
        await checking;

        Resumed(Times.Once());
        Assert.False(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task AReadingBelowTheMaximumBeforeTheWindowIsToResetDoesNotResumeAndTheNextCheckIsAMinuteAfterTheReset()
    {
        reading = Resetting(96, 10, TimeSpan.FromMinutes(3));
        Works();
        await guard.Sweep(CancellationToken.None);
        busy = false;
        DateTimeOffset paused = time.GetUtcNow();
        Assert.Equal(paused.AddMinutes(2), guard.Get(workspace.Id)!.NextCheckAt);
        fresh = Resetting(10, 10, TimeSpan.FromMinutes(1));

        await After(TimeSpan.FromMinutes(2));

        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal(0, Resumes());
        Assert.Equal(paused.AddMinutes(4), guard.Get(workspace.Id)!.NextCheckAt);

        await After(TimeSpan.FromMinutes(1));
        Assert.Equal(0, Resumes());
        usage.Verify(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>()), Times.Once);

        await After(TimeSpan.FromMinutes(1));

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Equal(1, Resumes());
        usage.Verify(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task AWindowThatResetsWithinTheUsualWaitIsReadAMinuteAfterwards()
    {
        reading = Resetting(96, 10, TimeSpan.FromSeconds(30));
        Works();
        await guard.Sweep(CancellationToken.None);
        busy = false;
        Assert.Equal(time.GetUtcNow().AddSeconds(90), guard.Get(workspace.Id)!.NextCheckAt);
        fresh = Status(2);

        await After(TimeSpan.FromSeconds(89));
        Assert.Equal(0, Resumes());
        await After(TimeSpan.FromSeconds(1));

        Assert.Equal(1, Resumes());
    }

    [Fact]
    public async Task AReadingWithoutAnyWindowIsNotTakenForAReset()
    {
        await Paused();
        busy = false;
        fresh = new UsageStatus { Service = AiService.ClaudeCode };

        await After(TimeSpan.FromMinutes(15));

        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal(0, Resumes());
    }

    [Fact]
    public async Task AWindowThatIsStillPastTheMaximumAfterItWasToResetKeepsThePause()
    {
        await Paused();
        busy = false;
        fresh = Resetting(96, 10, null);

        await After(TimeSpan.FromMinutes(15));

        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal(time.GetUtcNow().AddMinutes(2), guard.Get(workspace.Id)!.NextCheckAt);
        Assert.Equal(0, Resumes());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutAKnownResetOrWithOneThatCameEarlyTwoReadingsAMinuteApartHaveToAgree(bool early)
    {
        reading = Resetting(96, 10, early ? TimeSpan.FromHours(2) : null);
        Works();
        await guard.Sweep(CancellationToken.None);
        busy = false;
        fresh = Resetting(1, 10, early ? TimeSpan.FromMinutes(299) : null);

        await After(TimeSpan.FromMinutes(15));
        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal(time.GetUtcNow().AddMinutes(1), guard.Get(workspace.Id)!.NextCheckAt);

        // The second reading disagrees, so it starts over.
        fresh = Resetting(97, 10, early ? TimeSpan.FromHours(2) : null);
        await After(TimeSpan.FromMinutes(1));
        Assert.True(guard.IsPaused(workspace.Id));
        fresh = Resetting(1, 10, early ? TimeSpan.FromMinutes(299) : null);
        await After(TimeSpan.FromMinutes(15));
        Assert.Equal(0, Resumes());

        await After(TimeSpan.FromMinutes(1));

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Equal(1, Resumes());
    }

    [Fact]
    public async Task AResetTimeFurtherOffThanTheWindowIsLongIsNotBelieved()
    {
        await Paused();
        busy = false;
        // What a time of day that has just passed is read as: that of the next day.
        fresh = Resetting(96, 10, TimeSpan.FromHours(24));
        await After(TimeSpan.FromMinutes(15));
        fresh = Status(3);

        await After(TimeSpan.FromMinutes(15));

        Assert.Equal(1, Resumes());
    }

    [Fact]
    public async Task RaisingTheMaximumPastWhatPausedTheWorkResumesItWithoutWaitingForTheReset()
    {
        reading = Resetting(96, 10, TimeSpan.FromHours(3));
        Works();
        await guard.Sweep(CancellationToken.None);
        busy = false;
        host.Setup(x => x.Get()).Returns(new AiEnvironment { ClaudeMaxWindowPercent = 99 });
        fresh = Resetting(96, 10, TimeSpan.FromHours(3));

        await After(TimeSpan.FromMinutes(15));

        Assert.False(guard.IsPaused(workspace.Id));
        Assert.Equal(1, Resumes());
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(90, false)]
    public async Task AWindowEmptiedLongBeforeItIsToResetResumesOnceASecondReadingAgreesButASmallDropDoesNot(double read, bool resumes)
    {
        // The week, since a reset days off is not believed of a window of 5 hours.
        reading = Resetting(10, 96, TimeSpan.FromDays(3));
        Works();
        await guard.Sweep(CancellationToken.None);
        busy = false;
        fresh = Resetting(10, read, null);

        await After(TimeSpan.FromMinutes(15));
        Assert.Equal(0, Resumes());
        await After(resumes ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(15));

        Assert.Equal(resumes ? 1 : 0, Resumes());
        Assert.Equal(!resumes, guard.IsPaused(workspace.Id));
    }

    // Another workspace of the provider whose AI works and is not busy once paused.
    private WorkspaceInfo Another(AiService service = AiService.ClaudeCode)
    {
        WorkspaceInfo another = workspace with { Id = Guid.NewGuid(), Service = service };
        workspaces.Setup(x => x.Get(another.Id, It.IsAny<CancellationToken>())).ReturnsAsync(another);
        prompts.Setup(x => x.Prompt(another.Id, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return another;
    }

    private async Task PausedToo(WorkspaceInfo another)
    {
        hub.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = another.Id, Working = true });
        await guard.Sweep(CancellationToken.None);
        Assert.True(guard.IsPaused(another.Id));
    }

    private void Read(Times times) => usage.Verify(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>()), times);

    [Fact]
    public async Task ThePausedWorkspacesOfAProviderShareOneReadingAndAreCheckedInStepFromThenOn()
    {
        WorkspaceInfo another = Another();
        await Paused();
        await After(TimeSpan.FromMinutes(1));
        await PausedToo(another);
        busy = false;
        fresh = Resetting(97, 10, TimeSpan.FromHours(1));

        await After(TimeSpan.FromMinutes(1));

        Read(Times.Once());
        Assert.Equal((97d, 97d), (guard.Get(workspace.Id)!.PercentUsed, guard.Get(another.Id)!.PercentUsed));
        Assert.Equal((time.GetUtcNow().AddMinutes(2), time.GetUtcNow().AddMinutes(2)), (guard.Get(workspace.Id)!.NextCheckAt, guard.Get(another.Id)!.NextCheckAt));

        await After(TimeSpan.FromMinutes(1));
        Read(Times.Once());
        await After(TimeSpan.FromMinutes(1));
        Read(Times.Exactly(2));
    }

    [Fact]
    public async Task OneReadingResumesEveryWorkspaceOfTheProviderThatWasPaused()
    {
        WorkspaceInfo another = Another();
        await Paused();
        await PausedToo(another);
        busy = false;
        fresh = Status(3);

        await After(TimeSpan.FromMinutes(15));

        Read(Times.Once());
        Assert.False(guard.IsPaused(workspace.Id));
        Assert.False(guard.IsPaused(another.Id));
        prompts.Verify(x => x.Prompt(another.Id, "resume unfinished work", true, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(2, Resumes());
    }

    [Fact]
    public async Task EachProviderIsReadByItself()
    {
        WorkspaceInfo codex = Another(AiService.Codex);
        usage.Setup(x => x.Get(AiService.Codex, It.IsAny<CancellationToken>())).ReturnsAsync(() => reading!);
        usage.Setup(x => x.Refresh(AiService.Codex, It.IsAny<CancellationToken>())).ReturnsAsync(() => fresh);
        await Paused();
        await PausedToo(codex);
        fresh = Status(97);

        await After(TimeSpan.FromMinutes(2));

        Read(Times.Once());
        usage.Verify(x => x.Refresh(AiService.Codex, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AReadingTakenForAnotherWorkspaceDoesNotConfirmALowOneBeforeItsTime()
    {
        WorkspaceInfo another = Another();
        reading = Resetting(96, 10, null);
        Works();
        await guard.Sweep(CancellationToken.None);
        busy = false;
        await After(TimeSpan.FromSeconds(90));
        await PausedToo(another);
        fresh = Resetting(1, 10, null);
        await After(TimeSpan.FromSeconds(30));
        DateTimeOffset low = time.GetUtcNow();
        Assert.Equal(low.AddMinutes(1), guard.Get(workspace.Id)!.NextCheckAt);

        // Another workspace, held at a window that is about to count as reset, has the windows read in between.
        WorkspaceInfo third = Another();
        reading = Resetting(96, 10, TimeSpan.FromSeconds(-30));
        await PausedToo(third);
        await After(TimeSpan.FromSeconds(30));
        Read(Times.Exactly(2));
        Assert.False(guard.IsPaused(third.Id));
        Assert.True(guard.IsPaused(workspace.Id));
        Assert.Equal(low.AddMinutes(1), guard.Get(workspace.Id)!.NextCheckAt);

        await After(TimeSpan.FromSeconds(30));

        Assert.False(guard.IsPaused(workspace.Id));
    }

    [Fact]
    public async Task AResumeCancelledWhileTheWindowsAreReadIsNotSent()
    {
        await Paused();
        busy = false;
        TaskCompletionSource<UsageStatus?> read = new();
        usage.Setup(x => x.Refresh(AiService.ClaudeCode, It.IsAny<CancellationToken>())).Returns(read.Task);
        time.Advance(TimeSpan.FromMinutes(15));
        Task checking = guard.Sweep(CancellationToken.None);

        guard.Cancel(workspace.Id);
        read.SetResult(Status(3));
        await checking;

        Assert.Equal(0, Resumes());
    }
}
