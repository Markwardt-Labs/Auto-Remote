namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class FollowUpsTests : IAsyncLifetime
{
    public FollowUpsTests()
    {
        activity = new WorkspaceActivity(events);
        events.Subscribe(remoteEvent =>
        {
            lock (published)
            {
                published.Add(remoteEvent);
            }

            if (remoteEvent.Kind == RemoteEventKind.AutoCommitChanged)
            {
                Log($"commit:{remoteEvent.AutoCommit}");
            }
        });
        workspaces.Setup(x => x.All(It.IsAny<CancellationToken>())).ReturnsAsync(() => [workspace]);
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => workspace);
        store.Setup(x => x.LoadInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. inputs]);
        store.Setup(x => x.SaveInputs(workspace.Id, It.IsAny<IReadOnlyList<SavedInput>>(), It.IsAny<CancellationToken>())).Returns((Guid _, IReadOnlyList<SavedInput> saved, CancellationToken _) =>
        {
            inputs = [.. saved];
            return Task.CompletedTask;
        });
        savedInputs = new SavedInputs(store.Object, workspaces.Object, events, Mock.Of<ISpeechService>());
        prompts.Setup(x => x.IsBusy(workspace.Id)).Returns(() => busy);
        prompts.Setup(x => x.PromptWhenIdle(workspace.Id, It.IsAny<string>(), It.IsAny<Action>(), It.IsAny<CancellationToken>())).Returns((Guid _, string text, Action taken, CancellationToken _) =>
        {
            if (refusal is { } reason)
            {
                return Task.FromException(new RequestException(reason));
            }

            Take(text, taken);
            return Task.CompletedTask;
        });
        git.Setup(x => x.Status(workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync(() => status);
        git.Setup(x => x.HasChangesToCommit(workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        git.Setup(x => x.Commit(workspace.Folder, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback(() => Log("committed")).ReturnsAsync(true);
        git.Setup(x => x.IsPushed(workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync(() => pushed);
        versioning.Setup(x => x.PerformClaimed(workspace, It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>())).Returns(async (WorkspaceInfo _, Func<CancellationToken, Task> action, CancellationToken cancellation) =>
        {
            try
            {
                await action(cancellation);
            }
            finally
            {
                activity.Leave(workspace.Id, WorkspaceState.Managing);
            }
        });
        versioning.Setup(x => x.CommitMessage(workspace, It.IsAny<CancellationToken>())).ReturnsAsync("Add the thing");
        guard.Setup(x => x.IsSuspended(workspace.Id)).Returns(() => suspended);
        loops.Setup(x => x.IsRunning(workspace.Id)).Returns(() => loopRun);
        journal = new ActivityLog(events);
        followUps = Create();
    }

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IWorkspaceStore> store = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IWorkspaceVersioning> versioning = new();

    private readonly Mock<IGitService> git = new();

    private readonly Mock<IWorkspaceLoops> loops = new();

    private readonly Mock<IWindowGuard> guard = new();

    private readonly EventHub events = new();

    private readonly List<RemoteEvent> published = [];

    private readonly List<string> log = [];

    private readonly List<string> briefs = [];

    private readonly SavedInputs savedInputs;

    private readonly ActivityLog journal;

    private readonly WorkspaceActivity activity;

    private readonly TempFolder temp = new();

    private readonly CancellationTokenSource stopping = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private FollowUps followUps;

    private AutomationStore automation = new();

    private List<SavedInput> inputs = [];

    private volatile bool busy;

    private bool held;

    private bool suspended;

    private bool updating;

    private bool loopRun;

    private bool? pushed = true;

    private volatile string? refusal;

    private GitStatus status = new() { IsRepo = true, HasChanges = true, HasIdentity = true };

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await stopping.CancelAsync();
        stopping.Dispose();
        await Task.Delay(30);
        await automation.Flush();
        await journal.Flush();
        temp.Dispose();
    }

    private FollowUps Create(IWorkspaceLoops? looping = null)
    {
        automation = new AutomationStore();
        return new FollowUps(workspaces.Object, savedInputs, prompts.Object, activity, versioning.Object, git.Object, looping ?? loops.Object, guard.Object, events, journal, automation, _ => held, TimeSpan.FromMilliseconds(10), null, _ => updating);
    }

    private Task Open() => followUps.Open(temp.Path, stopping.Token);

    // Follows the workspace with loops that run for real, so their runs and the queued inputs take their turns.
    private async Task<WorkspaceLoops> OpenWithLoops()
    {
        prompts.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns((Guid _, string text, bool _, CancellationToken _) =>
        {
            Take(text, null);
            return Task.CompletedTask;
        });
        WorkspaceLoops real = new(workspaces.Object, prompts.Object, activity, Mock.Of<IUsageService>(), events, TimeSpan.FromMilliseconds(10), following: () => followUps, inputs: savedInputs);
        followUps = Create(real);
        await Open();
        await real.Open(temp.Path, stopping.Token);
        return real;
    }

    private async Task<IReadOnlyList<(string Text, bool IsLoop)>> Stored() => [.. (await savedInputs.List(workspace.Id, CancellationToken.None)).Select(input => (input.Text, input.IsLoop))];

    private void Log(string line)
    {
        lock (log)
        {
            log.Add(line);
        }
    }

    private List<string> Lines()
    {
        lock (log)
        {
            return [.. log];
        }
    }

    private List<string> Sent() => [.. Lines().Where(line => line.StartsWith("sent:", StringComparison.Ordinal)).Select(line => line[5..])];

    private int Commits() => Lines().Count(line => line == "committed");

    // What the AI service does when it takes a prompt.
    private void Take(string text, Action? taken)
    {
        Assert.True(activity.TryEnter(workspace.Id, WorkspaceState.Working));
        taken?.Invoke();
        string? brief = followUps.Brief(workspace.Id, text);
        busy = true;
        Log($"sent:{text}");

        lock (briefs)
        {
            briefs.Add(brief ?? string.Empty);
        }

        followUps.Began(workspace.Id, text);
    }

    // A message the user sends while the AI is free.
    private void Send(string text) => Take(text, null);

    private void End(bool answered = true, bool failed = false, bool stopped = false, string? error = null, PromptFailureKind? kind = null)
    {
        busy = false;

        if (!followUps.Complete(workspace.Id, new WorkResult(answered, failed || !stopped && !answered, stopped, error, answered ? "Done, assuming the default." : null, kind)))
        {
            activity.Leave(workspace.Id, WorkspaceState.Working);
        }
    }

    private async Task Stop()
    {
        activity.Halt(workspace.Id, WorkspaceState.Stopping);
        End(stopped: true);
        activity.Leave(workspace.Id, WorkspaceState.Stopping);
        await Task.Delay(50);
    }

    private Task<IReadOnlyList<SavedInput>> Queue(string text, bool commit = true) => followUps.Queue(workspace.Id, new InputOptions { Text = text, AutoCommit = commit }, null, CancellationToken.None);

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), string.Join(", ", Lines()));
    }

    private async Task<IReadOnlyList<ActivityEntry>> Entries()
    {
        // A commit is seen being made before its outcome is recorded.
        await Until(() => !followUps.IsCommitting(workspace.Id));
        await journal.Flush();
        return (await journal.Read(workspace.Id, null, 50, CancellationToken.None)).Entries;
    }

    [Fact]
    public async Task Send_NeverTurnsAutoCommitOnSoAQuestionIsNotCommitted()
    {
        await Open();

        Send("should we use sqlite?");
        End();
        await Task.Delay(50);

        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
        Assert.Equal(0, Commits());
        Assert.Equal([string.Empty], briefs);
        ActivityEntry entry = Assert.Single(await Entries());
        Assert.Equal((ActivitySource.Send, ActivityOutcome.Done, "Done, assuming the default."), (entry.Source, entry.Outcome, entry.Report));
    }

    [Fact]
    public async Task SendToCommit_CommitsTheWorkOfTheMessageEvenWhenItEndsBeforeSendingDoes()
    {
        await Open();

        await followUps.SendToCommit(workspace.Id, () =>
        {
            Send("do it");
            End();
            return Task.CompletedTask;
        });

        await Until(() => Commits() == 1);
        Assert.NotNull(Assert.Single(await Entries()).Commit);
    }

    [Fact]
    public async Task SendToCommit_CommitsNothingWithTrackingOff()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace with { IsTracked = false });
        await Open();

        await followUps.SendToCommit(workspace.Id, () =>
        {
            Send("do it");
            End();
            return Task.CompletedTask;
        });

        Assert.Null(Assert.Single(await Entries()).Commit);
        Assert.Equal(0, Commits());
        Assert.False(followUps.IsStopped(workspace.Id));
    }

    [Fact]
    public async Task SendToCommit_CommitsOnlyThatWorkSoTheNextSentMessageIsNot()
    {
        await Open();
        await followUps.SendToCommit(workspace.Id, () => Sending("do it"));
        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));
        End();
        await Until(() => Commits() == 1 && !followUps.IsCommitting(workspace.Id));
        await Until(() => activity.Get(workspace.Id) == WorkspaceState.Ready);

        Send("and a question?");
        End();
        await Task.Delay(80);

        Assert.Equal((1, AutoCommitState.Off), (Commits(), followUps.Get(workspace.Id)));
    }

    [Fact]
    public async Task SendToCommit_OfAMessageThatJoinsWorkHasThatWorkCommittedAlsoOverTheUsersEarlierChoice()
    {
        await Open();
        Send("long job");
        followUps.SetAutoCommit(workspace.Id, false);

        await followUps.SendToCommit(workspace.Id, () => Task.CompletedTask);
        followUps.Reconsider(workspace.Id);

        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));
        End();
        await Until(() => Commits() == 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendToCommit_WhoseSendFails_LeavesTheCommitAsItWas(bool committing)
    {
        await Open();
        Send("long job");

        if (committing)
        {
            followUps.SetAutoCommit(workspace.Id, true);
        }

        await Assert.ThrowsAsync<RequestException>(() => followUps.SendToCommit(workspace.Id, () => Task.FromException(new RequestException("refused"))));

        Assert.Equal(committing ? AutoCommitState.On : AutoCommitState.Off, followUps.Get(workspace.Id));
        End();
        await Until(() => activity.Get(workspace.Id) == WorkspaceState.Ready);
        await Task.Delay(80);
        Assert.Equal(committing ? 1 : 0, Commits());
    }

    [Fact]
    public async Task SendToCommit_DoesNotUndoACommitTheUserTurnedOffWhileTheMessageWasOnItsWay()
    {
        await Open();

        await followUps.SendToCommit(workspace.Id, () =>
        {
            Send("do it");
            followUps.SetAutoCommit(workspace.Id, false);
            return Task.CompletedTask;
        });

        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
    }

    private Task Sending(string text)
    {
        Send(text);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task QueueWithCommit_CommitsTheWorkUnderWayBeforeTheQueuedInputWhichGetsACommitOfItsOwn()
    {
        await Open();
        Send("build login");

        await Queue("add tests");

        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));
        End();
        await Until(() => Sent().Count == 2);
        Assert.Equal(1, Commits());
        List<string> lines = Lines();
        Assert.True(lines.IndexOf("committed") < lines.IndexOf("sent:add tests"));
        End();
        await Until(() => Commits() == 2);
        await Until(() => activity.Get(workspace.Id) == WorkspaceState.Ready);
        IReadOnlyList<ActivityEntry> entries = await Entries();
        Assert.Equal(["add tests", "build login"], entries.Select(entry => entry.Title).ToList());
        Assert.All(entries, entry => Assert.Equal((ActivityOutcome.Done, "Add the thing", true), (entry.Outcome, entry.Commit!, entry.Pushed!.Value)));
    }

    [Fact]
    public async Task QueueWithoutCommit_LeavesTheWorkUnderWayAsItIs()
    {
        await Open();
        Send("look around");

        await Queue("next", false);

        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
        End();
        await Until(() => Sent().Count == 2);
        End();
        await Task.Delay(50);
        Assert.Equal(0, Commits());
    }

    [Fact]
    public async Task QueueWithCommit_KeepsAnEarlierQueuedStepUncommittedSoTheTwoGoTogether()
    {
        await Open();
        await Queue("first part", false);
        await Until(() => Sent().Count == 1);

        await Queue("second part");

        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
        End();
        await Until(() => Sent().Count == 2);
        Assert.Equal(0, Commits());
        End();
        await Until(() => Commits() == 1);
    }

    [Fact]
    public async Task QueueWithCommit_NeverOverridesTheUserWhoTurnedTheCommitOff()
    {
        await Open();
        Send("experiment");
        followUps.SetAutoCommit(workspace.Id, true);
        followUps.SetAutoCommit(workspace.Id, false);

        await Queue("next");

        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
    }

    [Theory]
    [InlineData(false, AutoCommitState.Off)]
    [InlineData(true, AutoCommitState.On)]
    public async Task RemovingWhatWasQueued_TurnsOffOnlyACommitThatQueuingTurnedOn(bool chosen, AutoCommitState expected)
    {
        await Open();
        Send("build");

        if (chosen)
        {
            followUps.SetAutoCommit(workspace.Id, true);
        }

        SavedInput queued = Assert.Single(await Queue("next"));
        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));

        await savedInputs.Discard(workspace.Id, queued.Id, CancellationToken.None);
        followUps.Reconsider(workspace.Id);

        Assert.Equal(expected, followUps.Get(workspace.Id));
    }

    [Fact]
    public async Task QueuedWork_IsToldItRunsUnattendedAndTheNextTurnWhatWasNotFinished()
    {
        await Open();
        await Queue("needs a key");
        await Until(() => Sent().Count == 1);
        Assert.Contains("runs unattended", briefs[0]);
        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));

        followUps.Unfinished(workspace.Id, "There is no API key.");
        End();
        await Queue("something else");
        await Until(() => Sent().Count == 2);

        Assert.Equal(0, Commits());
        Assert.Contains("\"needs a key\" was not finished: There is no API key.", briefs[1]);
        ActivityEntry unfinished = (await Entries())[^1];
        Assert.Equal((ActivityOutcome.Unfinished, true, "There is no API key."), (unfinished.Outcome, unfinished.NeedsAttention, unfinished.Reason));

        // What the AI heard is not said again.
        End();
        await Until(() => Commits() == 1);
        Send("how is it going?");
        Assert.Equal(string.Empty, briefs[2]);
    }

    [Theory]
    [InlineData(false, "No answer.", PromptFailureKind.Connection, false)]
    [InlineData(false, "Sign in again.", PromptFailureKind.Authentication, false)]
    [InlineData(false, "The prompt is too long.", PromptFailureKind.InvalidRequest, true)]
    [InlineData(false, "usage limit reached", null, true)]
    [InlineData(true, "Sign in again.", PromptFailureKind.Authentication, true)]
    public async Task AnError_PausesTheChatAndLeavesTheQueueUntilTheUserResumes(bool answered, string error, PromptFailureKind? kind, bool isToCheck)
    {
        await Open();
        await Queue("first");
        await Until(() => Sent().Count == 1);
        await Queue("second");
        await Queue("third");

        End(answered, failed: true, error: error, kind: kind);
        await Task.Delay(150);

        Assert.Equal(["first"], Sent());
        Assert.True(followUps.IsStopped(workspace.Id));
        Assert.Equal(error, followUps.Describe(workspace.Id).Error);
        Assert.Equal(["second", "third"], inputs.Where(input => input.IsQueued).Select(input => input.Text).ToList());
        Assert.Equal(0, Commits());
        Assert.Contains(await Entries(), entry => entry is { Title: "first", Outcome: ActivityOutcome.Waiting, NeedsAttention: true });

        followUps.Resume(workspace.Id);
        await Until(() => Sent().Count == 2);

        Assert.Equal("first", Sent()[1]);
        // An AI that could not run did nothing there would be to check.
        Assert.Equal(isToCheck, briefs[1].Contains($"ended with an error: {error}", StringComparison.Ordinal));
        Assert.Null(followUps.Describe(workspace.Id).Error);
        End();
        await Until(() => Sent().Count == 3);
        Assert.Equal("second", Sent()[2]);
        Assert.Contains(await Entries(), entry => entry is { Title: "first", Outcome: ActivityOutcome.Done, NeedsAttention: false });
    }

    [Fact]
    public async Task AFailedMessage_IsDoneAgainOnResumeButNotOneSentWhileTheChatIsAlreadyPaused()
    {
        await Open();
        Send("hello");
        End(failed: true, error: "Failed to authenticate.");
        Send("are you there?");
        End(failed: true, error: "Failed to authenticate.");

        Assert.True(followUps.IsStopped(workspace.Id));
        Assert.Equal("hello", followUps.Describe(workspace.Id).Retry!.Text);

        followUps.Resume(workspace.Id);
        await Until(() => Sent().Count == 3);
        End();
        await Task.Delay(80);

        Assert.Equal(["hello", "are you there?", "hello"], Sent());
    }

    // The loop may have ended by itself or been cancelled meanwhile, so nothing but this would take the work up again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedRunOfALoop_IsDoneAgainOnResumeAlsoWhenNoLoopIsLeft(bool answered)
    {
        await Open();
        WorkStep run = new() { Source = ActivitySource.Loop, Text = "expand" };
        followUps.Expect(workspace.Id, run);
        Take("expand", null);
        followUps.Sent(workspace.Id, run.Id);

        // A loop that goes on waits for its run, and counts it as under way meanwhile.
        loops.Setup(x => x.IsRunning(workspace.Id)).Returns(true);
        End(answered, failed: true, error: "API Error: Can't reach the API server (EAI_AGAIN)", kind: PromptFailureKind.Connection);
        await Task.Delay(50);
        Assert.Single(Sent());
        Assert.Equal(run.Id, followUps.Describe(workspace.Id).Retry?.Id);

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);

        await Until(() => Sent().Count == 2);
        Assert.Equal("expand", Sent()[1]);
    }

    [Fact]
    public async Task AQueuedInputThatIsRepeated_StartsItsLoopAndTheQueueWaitsUntilThatEnds()
    {
        LoopInfo? running = null;
        LoopSettings? started = null;
        loops.Setup(x => x.Get(workspace.Id)).Returns(() => running);
        loops.Setup(x => x.Start(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Returns((Guid _, LoopSettings settings, CancellationToken _) =>
        {
            started = settings;
            running = new LoopInfo { Settings = settings, StartedAt = DateTimeOffset.UtcNow };
            return Task.CompletedTask;
        });
        await Open();

        await followUps.Queue(workspace.Id, new InputOptions { Text = "expand", AutoCommit = false, Repeat = new LoopSettings { Prompt = "expand", Condition = LoopCondition.Runs, Runs = 3 } }, null, CancellationToken.None);
        await Queue("after");
        await Until(() => started is not null);
        await Task.Delay(150);

        Assert.Equal(("expand", 3, false), (started!.Prompt, started.Runs, started.AutoCommit));
        Assert.Empty(Sent());
        Assert.Equal(["after"], (await savedInputs.List(workspace.Id, CancellationToken.None)).Select(input => input.Text).ToList());
        Assert.False(followUps.GoesFirst(workspace.Id));

        running = null;
        await Until(() => Sent().Count == 1);

        Assert.Equal(["after"], Sent());
    }

    [Fact]
    public async Task AnInputMovedAheadOfALoopsNextRun_IsSentAfterTheRunUnderWayAndBeforeTheNext()
    {
        WorkspaceLoops real = await OpenWithLoops();
        await real.Start(workspace.Id, new LoopSettings { Prompt = "round", Condition = LoopCondition.Runs, Runs = 3 }, CancellationToken.None);
        await Until(() => Sent().Count == 1);
        await Queue("after", false);
        IReadOnlyList<SavedInput> queued = await Queue("between", false);
        Assert.Equal([("round", true), ("after", false), ("between", false)], await Stored());

        await savedInputs.Move(workspace.Id, queued.Single(input => input.Text == "between").Id, -2, CancellationToken.None);
        await Task.Delay(100);
        Assert.Equal(["round"], Sent());

        End();
        await Until(() => Sent().Count == 2);
        await Task.Delay(100);
        Assert.Equal(["round", "between"], Sent());
        Assert.Equal([("round", true), ("after", false)], await Stored());

        End();
        await Until(() => Sent().Count == 3);
        await Task.Delay(100);
        Assert.Equal(["round", "between", "round"], Sent());

        End();
        await Until(() => Sent().Count == 4);
        // The last run has nothing to come after it.
        await Until(() => inputs.All(input => !input.IsLoop));
        Assert.Equal([("after", false)], await Stored());

        End();
        await Until(() => Sent().Count == 5);
        Assert.Equal(["round", "between", "round", "round", "after"], Sent());
        Assert.Null(real.Get(workspace.Id));
    }

    [Fact]
    public async Task AQueuedInputThatIsRepeated_LeavesItsNextRunAheadOfWhatWasQueuedBehindIt()
    {
        await OpenWithLoops();
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);
        await followUps.Queue(workspace.Id, new InputOptions { Text = "expand", AutoCommit = false, Repeat = new LoopSettings { Prompt = "expand", Condition = LoopCondition.Runs, Runs = 2 } }, null, CancellationToken.None);
        await Queue("after", false);
        activity.Leave(workspace.Id, WorkspaceState.Managing);

        await Until(() => Sent().Count == 1);
        await Until(() => inputs.Any(input => input.IsLoop));
        Assert.Equal([("expand", true), ("after", false)], await Stored());

        End();
        await Until(() => Sent().Count == 2);
        await Until(() => inputs.All(input => !input.IsLoop));
        End();
        await Until(() => Sent().Count == 3);

        Assert.Equal(["expand", "expand", "after"], Sent());
    }

    [Fact]
    public async Task AQueuedLoopWhoseEndHasPassed_GoesToTheDraftsAndTheQueueGoesOn()
    {
        await Open();

        await followUps.Queue(workspace.Id, new InputOptions { Text = "late", Repeat = new LoopSettings { Prompt = "late", Condition = LoopCondition.UntilTime, Until = DateTimeOffset.UtcNow.AddMinutes(-1) } }, null, CancellationToken.None);
        await Queue("next");
        await Until(() => Sent().Count == 1);

        Assert.Equal(["next"], Sent());
        Assert.Contains(await savedInputs.List(workspace.Id, CancellationToken.None), input => input is { Text: "late", IsQueued: false });
        loops.Verify(x => x.Start(It.IsAny<Guid>(), It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.NoteNotice(workspace.Id, "A queued loop was moved to the drafts: its end time passed before its turn."), Times.Once);
    }

    [Fact]
    public async Task SkippingFailedWork_LeavesTheQueuePausedUntilResumed()
    {
        await Open();
        await Queue("broken");
        await Until(() => Sent().Count == 1);
        await Queue("next");
        End(failed: true, error: "The AI crashed.");

        Assert.True(followUps.StopRetries(workspace.Id));
        await Task.Delay(80);

        Assert.True(followUps.IsStopped(workspace.Id));
        Assert.Null(followUps.Describe(workspace.Id).Error);
        Assert.Equal(["broken"], Sent());
        followUps.Resume(workspace.Id);
        await Until(() => Sent().Count == 2);
        Assert.Equal("next", Sent()[1]);
    }

    [Fact]
    public async Task AConfirmedUsageLimit_GoesOnByItself()
    {
        bool limited = false;
        int confirmed = 0;
        guard.Setup(x => x.Hold(workspace.Id, It.IsAny<AiService>(), It.IsAny<CancellationToken>(), It.IsAny<string?>())).Returns(() =>
        {
            bool holds = limited;
            limited = false;
            confirmed += holds ? 1 : 0;
            return Task.FromResult(holds);
        });
        await Open();
        await Queue("first");
        await Until(() => Sent().Count == 1);

        limited = true;
        End(answered: false, error: "No more for now.", kind: PromptFailureKind.UsageLimit);

        await Until(() => Sent().Count == 2);
        Assert.Equal(1, confirmed);
        Assert.Equal("first", Sent()[1]);
        Assert.False(followUps.IsStopped(workspace.Id));
    }

    [Fact]
    public async Task ACommitMessageTheAiCannotWrite_PausesTheQueue()
    {
        versioning.Setup(x => x.CommitMessage(It.IsAny<WorkspaceInfo>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("Failed to authenticate."));
        await Open();
        await Queue("first");
        await Until(() => Sent().Count == 1);
        await Queue("second");

        End();
        await Until(() => followUps.IsStopped(workspace.Id) && !followUps.IsCommitting(workspace.Id));
        await Task.Delay(100);

        Assert.Equal(["first"], Sent());
        Assert.Equal("Failed to authenticate.", followUps.Describe(workspace.Id).Error);
    }

    [Fact]
    public async Task Stop_HoldsTheQueueUntilTheUserResumesWhichASendAndQueuingDoNot()
    {
        await Open();
        await Queue("first");
        await Until(() => Sent().Count == 1);
        await Queue("second");

        await Stop();
        Assert.True(followUps.IsStopped(workspace.Id));
        Send("what happened?");
        End();
        await Queue("third");
        await Task.Delay(100);

        Assert.Equal(["first", "what happened?"], Sent());
        Assert.Equal(0, Commits());

        followUps.Resume(workspace.Id);

        await Until(() => Sent().Count == 3);
        Assert.Equal("second", Sent()[2]);
    }

    [Fact]
    public async Task Stop_WithWorkQueuedPausesTheQueueAndResumingGoesOnWithItAndNeverWithTheWorkThatWasCutOff()
    {
        await Open();
        await Queue("first");
        await Until(() => Sent().Count == 1);
        await Queue("second");

        await Stop();

        Assert.True(followUps.IsStopped(workspace.Id));
        Assert.True(followUps.IsPausedByUser(workspace.Id));
        Assert.True(followUps.Describe(workspace.Id).IsPaused);
        prompts.Verify(x => x.NoteUser(workspace.Id, false, "Stopped. What is queued is paused."), Times.Once);

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);

        await Until(() => Sent().Count == 2);
        Assert.Equal(["first", "second"], Sent());
        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.NoteUser(workspace.Id, true, "Resumed by you."), Times.Once);
        Assert.False(followUps.IsPausedByUser(workspace.Id));
    }

    [Fact]
    public async Task Stop_OfWorkThatTheUserWasPausingNeverTellsTheAiToResumeIt()
    {
        await Open();
        await Queue("first");
        await Until(() => Sent().Count == 1);
        await Queue("second");
        ShownAtOnce("pause current work");
        await followUps.PauseByUser(workspace.Id, CancellationToken.None);

        await Stop();
        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);

        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        await Until(() => Sent().Count == 2);
        Assert.Equal(["first", "second"], Sent());
    }

    [Fact]
    public async Task Stop_OfAMessageWithNothingThatRunsByItselfStopsNothingElse()
    {
        await Open();
        Send("hello");

        await Stop();

        Assert.False(followUps.IsStopped(workspace.Id));
    }

    [Theory]
    [InlineData("The connection to the service timed out.")]
    [InlineData("The attached file is gone.")]
    public async Task AQueuedInputThatCannotBeSent_StaysQueuedAndPausesTheChat(string error)
    {
        await Open();
        refusal = error;
        await Queue("next");
        await Until(() => followUps.IsStopped(workspace.Id));
        await Task.Delay(150);

        Assert.Equal(["next"], inputs.Where(input => input.IsQueued).Select(input => input.Text).ToList());
        Assert.Equal(error, followUps.Describe(workspace.Id).Error);
        lock (published)
        {
            Assert.Single(published, item => item.Kind == RemoteEventKind.Failed);
        }

        refusal = null;
        followUps.Resume(workspace.Id);

        await Until(() => Sent().Count == 1);
    }

    [Fact]
    public async Task AfterARestart_WorkThatWasUnderWayIsTakenUpAgainAndSaysSo()
    {
        await Open();
        await Queue("long job");
        await Until(() => Sent().Count == 1);
        await automation.Flush();
        await stopping.CancelAsync();
        busy = false;
        activity.Leave(workspace.Id, WorkspaceState.Working);
        using CancellationTokenSource again = new();
        followUps = Create();

        await followUps.Open(temp.Path, again.Token);

        await Until(() => Sent().Count == 2);
        Assert.Equal("long job", Sent()[1]);
        Assert.Contains("The server restarted while you were working on this", briefs[1]);
        End();
        await Until(() => Commits() == 1);
        await again.CancelAsync();
    }

    [Fact]
    public async Task WorkPausedForAnUpdate_StaysAsItWasThroughTheRestartAndIsCommittedOnceResumedAndEnded()
    {
        await Open();
        await Queue("long job");
        await Until(() => Sent().Count == 1);
        suspended = true;
        updating = true;
        followUps.Unfinished(workspace.Id, "The user asked to pause.");
        End();
        await automation.Flush();
        await stopping.CancelAsync();
        using CancellationTokenSource again = new();
        followUps = Create();

        await followUps.Open(temp.Path, again.Token);
        await Task.Delay(100);

        // Nothing of it is sent again or committed while it waits to be told to resume.
        Assert.Single(Sent());
        Assert.Equal(0, Commits());
        Assert.True(followUps.Describe(workspace.Id).Step is { IsSuspended: true, Text: "long job" });
        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));
        ActivityEntry paused = Assert.Single(await Entries());
        Assert.Equal((ActivityOutcome.Waiting, false, "Paused for a server update."), (paused.Outcome, paused.NeedsAttention, paused.Reason));

        Send("resume unfinished work");
        suspended = false;
        updating = false;
        End();

        await Until(() => Commits() == 1);
        await Until(() => followUps.Get(workspace.Id) == AutoCommitState.Off);
        ActivityEntry done = Assert.Single(await Entries());
        Assert.Equal(("long job", ActivityOutcome.Done), (done.Title, done.Outcome));
        Assert.Contains(done.Notes, note => note.EndsWith("Paused for a server update.", StringComparison.Ordinal));
        await again.CancelAsync();
    }

    [Fact]
    public async Task AfterThreeRestartsDuringTheSameWork_ItIsGivenUp()
    {
        WorkStep step = new() { Source = ActivitySource.Queue, Text = "crashes the server", Commit = true, Started = true, Interruptions = 2 };
        AutomationStore earlier = new();
        await earlier.Open(temp.Path, CancellationToken.None);
        earlier.Save(() => new Dictionary<Guid, StoredAutomation> { [workspace.Id] = new() { Step = step, IsArmed = true } });
        await earlier.Flush();

        await Open();
        await Task.Delay(100);

        Assert.Empty(Sent());
        Assert.Null(followUps.Describe(workspace.Id).Retry);
        Send("next");
        Assert.Contains("was given up", briefs[0]);
    }

    [Fact]
    public async Task AfterARestart_ACommitThatWasStillToComeIsMade()
    {
        AutomationStore earlier = new();
        await earlier.Open(temp.Path, CancellationToken.None);
        earlier.Save(() => new Dictionary<Guid, StoredAutomation> { [workspace.Id] = new() { Step = new WorkStep { Source = ActivitySource.Queue, Text = "done", Started = true }, IsCommitDue = true } });
        await earlier.Flush();

        await Open();

        await Until(() => Commits() == 1);
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task AStoppedChat_StaysStoppedAfterARestart()
    {
        AutomationStore earlier = new();
        await earlier.Open(temp.Path, CancellationToken.None);
        earlier.Save(() => new Dictionary<Guid, StoredAutomation> { [workspace.Id] = new() { IsStopped = true } });
        await earlier.Flush();
        inputs = [new SavedInput { Id = Guid.NewGuid(), Text = "later", Time = DateTimeOffset.UtcNow, IsQueued = true }];

        await Open();
        await Task.Delay(100);

        Assert.Empty(Sent());
        Assert.True(followUps.IsStopped(workspace.Id));
    }

    [Fact]
    public async Task WorkPausedAtTheUsageLimit_IsCommittedOnceItWasResumedAndEnded()
    {
        await Open();
        Send("big job");
        followUps.SetAutoCommit(workspace.Id, true);
        suspended = true;

        End();
        await Task.Delay(60);
        Assert.Equal(0, Commits());
        Assert.True(followUps.IsPending(workspace.Id));

        // The server sends the resume while the workspace still counts as paused, and releases it after.
        Send("resume unfinished work");
        suspended = false;
        End();

        await Until(() => Commits() == 1);
        Assert.Contains(await Entries(), entry => entry is { Title: "big job", Outcome: ActivityOutcome.Done });
    }

    [Fact]
    public async Task AnAiToldToPauseThatSaysItCannotFinish_IsNotFlaggedAndTheResumedWorkIsCommittedAsOneEntry()
    {
        await Open();
        await Queue("big job");
        await Until(() => Sent().Count == 1);
        suspended = true;

        followUps.Unfinished(workspace.Id, "The user asked to pause.");
        End();

        ActivityEntry paused = Assert.Single(await Entries());
        Assert.Equal((ActivityOutcome.Waiting, false, "Paused at the usage limit."), (paused.Outcome, paused.NeedsAttention, paused.Reason));
        Assert.Equal(0, Commits());

        Send("resume unfinished work");
        suspended = false;
        End();

        await Until(() => Commits() == 1);
        await Until(() => followUps.Get(workspace.Id) == AutoCommitState.Off);
        ActivityEntry done = Assert.Single(await Entries());
        Assert.Equal(("big job", ActivityOutcome.Done, false), (done.Title, done.Outcome, done.NeedsAttention));
        Assert.Contains(done.Notes, note => note.EndsWith("Paused at the usage limit.", StringComparison.Ordinal));
        Assert.Contains(done.Notes, note => note.EndsWith("Resumed after the usage limit.", StringComparison.Ordinal));
        Assert.DoesNotContain(done.Notes, note => note.Contains("cannot finish", StringComparison.Ordinal));
        Assert.DoesNotContain("was not finished", briefs[1]);
    }

    [Fact]
    public async Task AnAutomaticResumeCancelledWhileTheAiStillPauses_StopsTheWorkItLeft()
    {
        await Open();
        Send("big job");
        followUps.SetAutoCommit(workspace.Id, true);
        suspended = true;
        followUps.Unfinished(workspace.Id, "The user asked to pause.");

        await followUps.Abandon(workspace.Id);
        suspended = false;
        End();
        await Task.Delay(60);

        ActivityEntry entry = Assert.Single(await Entries());
        Assert.Equal((ActivityOutcome.Stopped, false), (entry.Outcome, entry.NeedsAttention));
        Assert.Equal(0, Commits());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAutoCommit_IsNotedInTheChatWithItsMessageOnceMadeWhetherOrNotItCouldBePushed(bool isPushed)
    {
        await Open();
        pushed = isPushed;
        List<(string Message, WorkspaceState State, int Commits)> notes = [];
        prompts.Setup(x => x.NoteCommit(workspace.Id, It.IsAny<string>())).Callback((Guid _, string message) => notes.Add((message, activity.Get(workspace.Id), Commits())));
        await Queue("first");
        await Until(() => Sent().Count == 1);

        End();

        await Until(() => followUps.Get(workspace.Id) == AutoCommitState.Off && activity.Get(workspace.Id) == WorkspaceState.Ready);
        // After the commit, and while nothing else can start, so no prompt gets into the chat ahead of it.
        Assert.Equal([("Add the thing", WorkspaceState.Managing, 1)], notes);
    }

    [Fact]
    public async Task AnAutoCommitThatCannotBeMade_LeavesNoNoteInTheChat()
    {
        await Open();
        git.Setup(x => x.Commit(workspace.Folder, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("A hook refused it."));
        await Queue("first");
        await Until(() => Sent().Count == 1);

        End();

        await Until(() => Failed("Auto commit failed: A hook refused it."));
        await Until(() => activity.Get(workspace.Id) == WorkspaceState.Ready);
        prompts.Verify(x => x.NoteCommit(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    // A submodule that only holds files of its own that are not committed shows as changed, which a commit takes nothing of.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkThatLeavesNothingACommitWouldTake_GetsNoCommitAndTheAiIsNotAskedForAMessage(bool showsAsChanged)
    {
        await Open();
        status = status with { HasChanges = showsAsChanged, HasIdentity = false };
        git.Setup(x => x.HasChangesToCommit(workspace.Folder, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        await Queue("first");
        await Until(() => Sent().Count == 1);

        End();

        await Until(() => followUps.Get(workspace.Id) == AutoCommitState.Off && activity.Get(workspace.Id) == WorkspaceState.Ready);
        versioning.Verify(x => x.CommitMessage(It.IsAny<WorkspaceInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        git.Verify(x => x.Commit(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.NoteCommit(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        Assert.DoesNotContain(published, item => item.Kind == RemoteEventKind.Failed);
    }

    // A hook of the repository can take the changes back, so that the commit finds nothing after all.
    [Fact]
    public async Task ACommitThatFindsNothingAfterAll_IsNotNotedNorTakenForAFailureAndWhatWaitsGoesOn()
    {
        await Open();
        git.Setup(x => x.Commit(workspace.Folder, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        await Queue("first");
        await Queue("second");
        await Until(() => Sent().Count == 1);

        End();

        await Until(() => Sent().Count == 2);
        git.Verify(x => x.Commit(workspace.Folder, "Add the thing", It.IsAny<CancellationToken>()), Times.Once);
        git.Verify(x => x.IsPushed(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.NoteCommit(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        Assert.DoesNotContain(published, item => item.Kind == RemoteEventKind.Failed);
    }

    private bool Failed(string error)
    {
        // The server still tells of the work that went on, so the list is only read under its lock.
        lock (published)
        {
            return published.Any(item => item.Kind == RemoteEventKind.Failed && item.Error == error);
        }
    }

    [Fact]
    public async Task ACommitThatCannotBePushed_IsFlaggedAndToldToTheNextTurnWithoutHoldingAnythingUp()
    {
        await Open();
        pushed = false;
        await Queue("first");
        await Until(() => Sent().Count == 1);
        await Queue("second");

        End();

        await Until(() => Sent().Count == 2);
        Assert.Contains("could not be pushed", briefs[1]);
        Assert.Contains(await Entries(), entry => entry is { Title: "first", NeedsAttention: true, Pushed: false, CommitError: "The commit could not be pushed." });
    }

    [Fact]
    public async Task ACommitThatCannotBeMade_IsReportedWithoutStoppingTheQueue()
    {
        await Open();
        status = new GitStatus { IsRepo = true, HasChanges = true, HasIdentity = false };
        await Queue("first");
        await Until(() => Sent().Count == 1);
        await Queue("second", false);

        End();

        await Until(() => Sent().Count == 2);
        Assert.False(followUps.IsStopped(workspace.Id));
        // The server still tells of the work that went on, so the list is only read under its lock.
        lock (published)
        {
            Assert.Contains(published, item => item.Kind == RemoteEventKind.Failed && item.Error!.StartsWith("Auto commit failed: Git needs your name", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task WorkThatLeavesSomethingUndone_AsItsAskerSays_CountsAsUnfinished()
    {
        await Open();
        List<WorkEnd> ends = [];
        WorkStep step = new() { Source = ActivitySource.BringIn, Text = "bring it in", Commit = true };
        followUps.Expect(workspace.Id, step, ends.Add, () => "It was not confirmed.");
        Take("bring it in", () => followUps.Arm(workspace.Id));
        followUps.Sent(workspace.Id, step.Id);

        End();

        await Until(() => ends.Count == 1);
        Assert.Equal((ActivityOutcome.Unfinished, "It was not confirmed."), (ends[0].Outcome, ends[0].Error));
        Assert.Equal(0, Commits());
    }

    [Fact]
    public async Task QueuedInputs_WaitWhileOtherWorkIsToBeBroughtInOrOnItsWayToTheAi()
    {
        await Open();
        held = true;
        await Queue("next");
        await Task.Delay(80);
        // Work is starting in the workspace, which is not taken yet.
        busy = true;
        held = false;
        await Task.Delay(80);
        Assert.Empty(Sent());

        busy = false;

        await Until(() => Sent().Count == 1);
    }

    [Fact]
    public async Task AQueuedInput_WaitsWhileWorkSomeoneElseSendsIsStillOnItsWaySoThatWorkIsStillFollowed()
    {
        await Open();
        WorkStep other = new() { Source = ActivitySource.BringIn, Text = "bring in" };
        TaskCompletionSource<WorkEnd> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(followUps.TryExpect(workspace.Id, other, end => ended.TrySetResult(end)));

        // Its sender may take a while to get the workspace, which is still ready meanwhile.
        await Queue("next");
        await Task.Delay(100);

        Assert.Empty(Sent());
        Take("bring in", null);
        followUps.Sent(workspace.Id, other.Id);
        End();
        Assert.Equal(ActivityOutcome.Done, (await ended.Task.WaitAsync(TimeSpan.FromSeconds(5))).Outcome);
        await Until(() => Sent().Count == 2);
        Assert.Equal(["bring in", "next"], Sent());
    }

    [Fact]
    public async Task CommitLoop_CommitsOnceTheWorkUnderWayIsOverAndBeforeWhatIsQueued()
    {
        await Open();
        Send("last run");
        await Queue("next", false);

        followUps.CommitLoop(workspace.Id);

        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));
        Assert.Equal(0, Commits());
        End();
        await Until(() => Sent().Count == 2);
        Assert.Equal(1, Commits());
        List<string> lines = Lines();
        Assert.True(lines.IndexOf("committed") < lines.IndexOf("sent:next"));
    }

    [Fact]
    public async Task CommitLoop_WithNothingUnderWayCommitsAtOnce()
    {
        await Open();

        followUps.CommitLoop(workspace.Id);

        await Until(() => Commits() == 1);
        await Until(() => activity.Get(workspace.Id) == WorkspaceState.Ready);
        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task CommitLoop_IsNotMadeInAStoppedChat()
    {
        await Open();
        loops.Setup(x => x.Get(workspace.Id)).Returns(new LoopInfo { Settings = new LoopSettings { Prompt = "run" }, StartedAt = DateTimeOffset.UtcNow });
        Send("run");
        await Stop();
        Assert.True(followUps.IsStopped(workspace.Id));

        followUps.CommitLoop(workspace.Id);
        await Task.Delay(100);

        Assert.Equal(0, Commits());
        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommitLoop_IsDroppedByTurningTheCommitOffOrStopping(bool turnedOff)
    {
        await Open();
        Send("run");
        followUps.CommitLoop(workspace.Id);

        if (turnedOff)
        {
            followUps.SetAutoCommit(workspace.Id, false);
            End();
        }
        else
        {
            await Stop();
        }

        await Task.Delay(100);

        Assert.Equal(0, Commits());
        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
    }

    [Fact]
    public async Task AfterARestart_TheCommitAtTheEndOfALoopIsStillMade()
    {
        await Earlier(new StoredAutomation { IsLoopCommit = true });

        await Open();

        await Until(() => Commits() == 1);
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task SetAutoCommit_NeedsWorkUnderWayAndAllowsTheRunOfALoop()
    {
        await Open();
        Assert.Throws<RequestException>(() => followUps.SetAutoCommit(workspace.Id, true));
        loopRun = true;
        Send("run");

        followUps.SetAutoCommit(workspace.Id, true);

        Assert.Equal(AutoCommitState.On, followUps.Get(workspace.Id));
    }

    [Fact]
    public async Task SetAutoCommit_AndAStopThatComesAtTheSameTimeDoNotLockEachOtherUp()
    {
        await Open();
        Send("work");
        using ManualResetEventSlim halting = new();
        using IDisposable watch = events.Subscribe(remoteEvent =>
        {
            if (remoteEvent.State == WorkspaceState.Stopping)
            {
                halting.Set();
                Thread.Sleep(100);
            }
        });

        Task stop = Task.Run(() => activity.Halt(workspace.Id, WorkspaceState.Stopping));
        Task toggle = Task.Run(() =>
        {
            halting.Wait();
            Assert.Throws<RequestException>(() => followUps.SetAutoCommit(workspace.Id, true));
        });

        await Task.WhenAll(stop, toggle).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Abort_TurnsOffWhatWasTurnedOnForWorkThatNeverStarted()
    {
        await Open();
        Send("work");
        followUps.SetAutoCommit(workspace.Id, true);

        followUps.Abort(workspace.Id);

        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
    }

    private async Task Earlier(StoredAutomation state)
    {
        AutomationStore earlier = new();
        await earlier.Open(temp.Path, CancellationToken.None);
        earlier.Save(() => new Dictionary<Guid, StoredAutomation> { [workspace.Id] = state });
        await earlier.Flush();
    }

    private void ShownAtOnce(string text) => prompts.Setup(x => x.ShowAs(workspace.Id, text, It.IsAny<Action>())).Callback<Guid, string, Action>((_, _, shown) => shown());

    [Fact]
    public async Task PauseByUser_HoldsWhatRunsByItselfTellsAWorkingAiAndNotesItInPlaceOfInput()
    {
        await Open();
        busy = true;
        ShownAtOnce("pause current work");

        await followUps.PauseByUser(workspace.Id, CancellationToken.None);

        Assert.True(followUps.IsStopped(workspace.Id));
        Assert.True(followUps.IsPausedByUser(workspace.Id));
        Assert.True(followUps.Describe(workspace.Id).IsPaused);
        prompts.Verify(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>()), Times.Once);
        prompts.Verify(x => x.NoteUser(workspace.Id, false, "Paused by you."), Times.Once);
        ActivityEntry entry = Assert.Single(await Entries());
        Assert.Equal((ActivitySource.UserPause, ActivityOutcome.Done, "Paused by you."), (entry.Source, entry.Outcome, entry.Title));
        await followUps.PauseByUser(workspace.Id, CancellationToken.None);
        prompts.Verify(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PauseByUser_SaysNothingToAnAiThatIsIdle()
    {
        await Open();

        await followUps.PauseByUser(workspace.Id, CancellationToken.None);

        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.NoteUser(workspace.Id, false, "Paused by you."), Times.Once);
        Assert.True(followUps.IsPausedByUser(workspace.Id));
    }

    [Fact]
    public async Task PauseByUser_ThatTheAiCannotBeToldOfLeavesTheWorkspaceAsItWas()
    {
        await Open();
        busy = true;
        prompts.Setup(x => x.Prompt(workspace.Id, "pause current work", false, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The workspace is stopping."));

        await Assert.ThrowsAsync<RequestException>(() => followUps.PauseByUser(workspace.Id, CancellationToken.None));

        Assert.False(followUps.IsPausedByUser(workspace.Id));
        Assert.False(followUps.IsStopped(workspace.Id));
        prompts.Verify(x => x.Forget(workspace.Id, "pause current work"), Times.Once);
    }

    [Fact]
    public async Task ResumeByUser_TellsAnAiThatWasToldToPauseToResumeAndLetsWhatRunsByItselfGoOn()
    {
        await Open();
        busy = true;
        ShownAtOnce("pause current work");
        ShownAtOnce("resume unfinished work");
        await followUps.PauseByUser(workspace.Id, CancellationToken.None);

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);

        prompts.Verify(x => x.Prompt(workspace.Id, "resume unfinished work", false, It.IsAny<CancellationToken>()), Times.Once);
        prompts.Verify(x => x.NoteUser(workspace.Id, true, "Resumed by you."), Times.Once);
        Assert.False(followUps.IsStopped(workspace.Id));
        Assert.False(followUps.IsPausedByUser(workspace.Id));
        Assert.Equal([ActivitySource.UserResume, ActivitySource.UserPause], (await Entries()).Select(entry => entry.Source).ToList());
    }

    [Fact]
    public async Task ResumeByUser_OnlyNotesItForAWorkspaceWhoseAiWasNotToldToPause()
    {
        await Open();
        await followUps.PauseByUser(workspace.Id, CancellationToken.None);

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);

        prompts.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        prompts.Verify(x => x.NoteUser(workspace.Id, true, "Resumed by you."), Times.Once);
        Assert.False(followUps.IsStopped(workspace.Id));
    }

    [Fact]
    public async Task ResumeByUser_ThatTheAiCannotBeToldOfKeepsTheWorkspacePaused()
    {
        await Open();
        busy = true;
        ShownAtOnce("pause current work");
        await followUps.PauseByUser(workspace.Id, CancellationToken.None);
        prompts.Setup(x => x.Prompt(workspace.Id, "resume unfinished work", false, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("Git is running."));

        await Assert.ThrowsAsync<RequestException>(() => followUps.ResumeByUser(workspace.Id, CancellationToken.None));

        Assert.True(followUps.IsPausedByUser(workspace.Id));
        Assert.True(followUps.IsStopped(workspace.Id));
        prompts.Verify(x => x.Forget(workspace.Id, "resume unfinished work"), Times.Once);
    }

    [Fact]
    public async Task ResumeByUser_OfAWorkspaceThatIsOnlyStoppedLetsItGoOnWithoutNotes()
    {
        await Open();
        followUps.Pause(workspace.Id);

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);

        Assert.False(followUps.IsStopped(workspace.Id));
        prompts.Verify(x => x.NoteUser(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(true, "hello\nAttached file: /tmp/a.txt")]
    [InlineData(false, "hello\nAttached file: /tmp/a.txt\nRun with model: haiku\nRun with effort: low")]
    public async Task ResumeByUser_DoesFailedWorkAgainAsItWasChosenForItUnlessTheWorkspaceIsSetToSomethingElse(bool asSet, string expected)
    {
        await Open();
        await Queue("hello\nAttached file: /tmp/a.txt\nRun with model: haiku\nRun with effort: low");
        await Until(() => Sent().Count == 1);
        End(answered: false, failed: true, error: "The service is overloaded.", kind: PromptFailureKind.Overloaded);
        await Until(() => followUps.Describe(workspace.Id).Retry is not null);

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None, asSet);

        await Until(() => Sent().Count == 2);
        Assert.Equal(expected, Sent()[1]);
    }

    [Theory]
    [InlineData(true, "second")]
    [InlineData(false, "second\nRun with effort: low")]
    public async Task ResumeByUser_AlsoSetsWhatWaitsBehindTheFailedWork(bool asSet, string expected)
    {
        WorkStep Failed(string text) => new() { Source = ActivitySource.Queue, Text = text };
        await Earlier(new StoredAutomation { IsStopped = true, Error = "The service is overloaded.", Retry = Failed("first\nRun with model: haiku"), Backlog = [Failed("second\nRun with effort: low")] });
        await Open();

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None, asSet);
        await Until(() => Sent().Count == 1);
        End();

        await Until(() => Sent().Count == 2);
        Assert.Equal([asSet ? "first" : "first\nRun with model: haiku", expected], Sent());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AfterARestart_WorkTheUserPausedIsOnlyToldToResumeAndNotAlsoSentAgain(bool hadPaused)
    {
        prompts.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns((Guid _, string text, bool _, CancellationToken _) =>
        {
            if (busy)
            {
                Log($"sent:{text}");
            }
            else
            {
                Take(text, null);
            }

            return Task.CompletedTask;
        });
        await Open();
        await Queue("long job");
        await Until(() => Sent().Count == 1);
        await followUps.PauseByUser(workspace.Id, CancellationToken.None);

        // Restarted either once the AI had paused or while it was still doing so.
        if (hadPaused)
        {
            End();
            await Task.Delay(50);
        }

        await automation.Flush();
        await stopping.CancelAsync();
        busy = false;
        activity.Leave(workspace.Id, WorkspaceState.Working);
        using CancellationTokenSource again = new();
        followUps = Create();

        await followUps.Open(temp.Path, again.Token);
        await Task.Delay(100);
        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);
        await Task.Delay(100);

        Assert.Equal(["long job", "pause current work", "resume unfinished work"], Sent());
        Assert.Null(followUps.Describe(workspace.Id).Retry);
        End();
        await Until(() => Commits() == 1);
        ActivityEntry done = Assert.Single(await Entries(), entry => entry.Source == ActivitySource.Queue);
        Assert.Equal(("long job", ActivityOutcome.Done), (done.Title, done.Outcome));
        await again.CancelAsync();
    }

    [Fact]
    public async Task AfterARestart_APausedBringInIsLeftToBeAskedForAgain()
    {
        await Earlier(new StoredAutomation { IsStopped = true, IsPaused = true, IsPausedAi = true, Step = new WorkStep { Source = ActivitySource.BringIn, Text = "bring it in", Started = true, IsSuspended = true } });
        await Open();

        await followUps.ResumeByUser(workspace.Id, CancellationToken.None);

        prompts.Verify(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.False(followUps.IsStopped(workspace.Id));
    }

    [Fact]
    public async Task AfterARestart_AWorkspaceThatTheUserPausedStaysPaused()
    {
        await Earlier(new StoredAutomation { IsStopped = true, IsPaused = true, IsPausedAi = true });

        await Open();

        Assert.True(followUps.IsPausedByUser(workspace.Id));
        Assert.True(followUps.Describe(workspace.Id).IsPaused);
    }

    [Fact]
    public async Task AfterARestart_WorkThatWaitedForTheUsageLimitIsGoneOnWithRatherThanCommitted()
    {
        await Open();
        await Queue("half done");
        await Until(() => Sent().Count == 1);
        suspended = true;
        End();
        await Task.Delay(50);
        await automation.Flush();
        await stopping.CancelAsync();
        suspended = false;
        using CancellationTokenSource again = new();
        followUps = Create();

        await followUps.Open(temp.Path, again.Token);

        await Until(() => Sent().Count == 2);
        Assert.Equal(("half done", 0), (Sent()[1], Commits()));
        await again.CancelAsync();
    }

    [Fact]
    public async Task ARetryWhoseSendFailsAfterTheAiBeganOnIt_IsNotLost()
    {
        await Open();
        int sends = 0;
        prompts.Setup(x => x.PromptWhenIdle(workspace.Id, It.IsAny<string>(), It.IsAny<Action>(), It.IsAny<CancellationToken>())).Returns((Guid _, string text, Action taken, CancellationToken _) =>
        {
            Take(text, taken);

            // The first retry begins and then cannot reach the tool.
            if (Interlocked.Increment(ref sends) == 2)
            {
                End(answered: false, error: "The network is unreachable.", kind: PromptFailureKind.Connection);
                return Task.FromException(new RequestException("The network is unreachable.") { Kind = PromptFailureKind.Connection });
            }

            return Task.CompletedTask;
        });
        await Queue("keep me");
        await Until(() => Sent().Count == 1);

        End(answered: false, error: "The network is unreachable.", kind: PromptFailureKind.Connection);
        followUps.Resume(workspace.Id);
        await Until(() => Sent().Count == 2 && followUps.IsStopped(workspace.Id));
        await Task.Delay(80);
        followUps.Resume(workspace.Id);

        await Until(() => Sent().Count == 3);
        Assert.All(Sent(), text => Assert.Equal("keep me", text));
    }

    [Fact]
    public async Task AUsersMessageThatGetsThereFirst_IsNotTakenForTheExpectedWork()
    {
        await Open();
        WorkStep run = new() { Source = ActivitySource.Loop, Text = "review everything", Commit = true };
        followUps.Expect(workspace.Id, run);

        Send("a question of mine");

        Assert.Equal(AutoCommitState.Off, followUps.Get(workspace.Id));
        Assert.Equal(string.Empty, briefs[0]);
        Assert.Equal(ActivitySource.Send, followUps.Describe(workspace.Id).Step!.Source);
    }

    [Fact]
    public async Task AfterARestart_WorkThatWaitedToStartIsSent()
    {
        await Earlier(new StoredAutomation { Step = new WorkStep { Source = ActivitySource.Queue, Text = "was launching", Commit = true }, IsArmed = true });

        await Open();

        await Until(() => Sent().Count == 1);
        Assert.Equal("was launching", Sent()[0]);
    }

    [Fact]
    public async Task AfterARestart_AWaitingRetryAndTheWorkThatWasUnderWayAreBothDone()
    {
        await Earlier(new StoredAutomation
        {
            Retry = new WorkStep { Source = ActivitySource.Queue, Text = "waiting", Preface = "again" },
            RetryAt = DateTimeOffset.UtcNow,
            Step = new WorkStep { Source = ActivitySource.Send, Text = "under way", Started = true }
        });

        await Open();

        await Until(() => Sent().Count == 1);
        End();
        await Until(() => Sent().Count == 2);
        Assert.Equal(["waiting", "under way"], Sent());
    }

    [Fact]
    public async Task StopRetries_GivesUpOnWhatWaitsToBeTriedAgainAndHoldsTheQueue()
    {
        await Earlier(new StoredAutomation { Retry = new WorkStep { Source = ActivitySource.Queue, Text = "hopeless", Preface = "again" }, RetryAt = DateTimeOffset.UtcNow.AddHours(1) });
        await Open();
        await Queue("next");

        Assert.True(followUps.StopRetries(workspace.Id));

        Assert.False(followUps.StopRetries(workspace.Id));
        Assert.True(followUps.IsStopped(workspace.Id));
        followUps.Resume(workspace.Id);
        await Until(() => Sent().Count == 1);
        Assert.Equal(["next"], Sent());
    }

    [Fact]
    public async Task QueuingDoesNotTurnTheCommitBackOnForARetryTheUserTurnedItOffFor()
    {
        await Earlier(new StoredAutomation { Retry = new WorkStep { Source = ActivitySource.Queue, Text = "again", Preface = "p", Commit = true }, RetryAt = DateTimeOffset.UtcNow.AddHours(1) });
        await Open();
        followUps.SetAutoCommit(workspace.Id, false);

        await Queue("next");

        Assert.False(followUps.Describe(workspace.Id).Retry!.Commit);
    }

    [Fact]
    public async Task WhatTheServerDoesWhileItShutsDown_IsNotKeptSoTheWorkGoesOnAfterwards()
    {
        await Open();
        await Queue("long job");
        await Until(() => Sent().Count == 1);

        await stopping.CancelAsync();
        // Closing the AI sessions ends their work.
        End(stopped: true);
        await automation.Flush();

        AutomationStore reader = new();
        StoredAutomation kept = (await reader.Open(temp.Path, CancellationToken.None))[workspace.Id];
        Assert.Equal("long job", kept.Step?.Text);
        Assert.False(kept.IsStopped);
    }

    [Fact]
    public async Task AQueueThatAnOlderReleaseHadPaused_StaysHeldUntilResumed()
    {
        inputs = [new SavedInput { Id = Guid.NewGuid(), Text = "held back", Time = DateTimeOffset.UtcNow, IsQueued = true, WasPaused = true }];

        await Open();
        await Task.Delay(80);

        Assert.True(followUps.IsStopped(workspace.Id));
        Assert.Empty(Sent());
    }

    [Theory]
    [InlineData(false, PromptFailureKind.Connection, false)]
    [InlineData(false, PromptFailureKind.UsageLimit, false)]
    [InlineData(false, PromptFailureKind.InvalidRequest, true)]
    [InlineData(false, null, true)]
    [InlineData(true, PromptFailureKind.Overloaded, false)]
    [InlineData(true, PromptFailureKind.Unknown, true)]
    public async Task SkippingFailedWork_TellsTheNextTurnOfItOnlyWhenTheAiMayHaveDoneSomething(bool restarts, PromptFailureKind? kind, bool isTold)
    {
        await Open();
        await Queue("broken");
        await Until(() => Sent().Count == 1);
        End(answered: false, failed: true, error: "reason", kind: kind);
        await Until(() => followUps.Describe(workspace.Id).Retry is not null);
        using CancellationTokenSource again = new();

        if (restarts)
        {
            await automation.Flush();
            await stopping.CancelAsync();
            followUps = Create();
            await followUps.Open(temp.Path, again.Token);
        }

        Assert.True(followUps.StopRetries(workspace.Id));
        Send("next");

        Assert.Equal(isTold, briefs[^1].Contains("\"broken\" failed: reason What it changed is in the files", StringComparison.Ordinal));
        await again.CancelAsync();
    }

    private Task EarlierQueue(params (Guid Id, string Text, string Source, bool Commit)[] entries)
        => File.WriteAllTextAsync(temp.Combine("queue.json"), new JsonObject { ["version"] = 1, ["entries"] = new JsonArray([.. entries.Select(entry => new JsonObject { ["workspaceId"] = entry.Id, ["text"] = entry.Text, ["source"] = entry.Source, ["senders"] = new JsonArray(), ["autoCommit"] = entry.Commit })]) }.ToJsonString());

    [Fact]
    public async Task AMessageThatWaitedForTheLocalAiInAnEarlierRelease_BecomesAQueuedInputOnce()
    {
        workspaces.Setup(x => x.Get(It.Is<Guid>(id => id != workspace.Id), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("No such workspace."));
        followUps.Pause(workspace.Id);
        await EarlierQueue((Guid.NewGuid(), "of a workspace that is gone", "Direct", false), (workspace.Id, "write the docs", "Direct", true), (workspace.Id, "a round", "Loop", false), (workspace.Id, "bring it in", "Integration", false));

        await Open();

        SavedInput queued = Assert.Single(inputs);
        Assert.Equal(("write the docs", true, true), (queued.Text, queued.IsQueued, queued.AutoCommit));
        Assert.False(File.Exists(temp.Combine("queue.json")));
    }

    [Fact]
    public async Task WorkThatWaitedForTheLocalAiInAnEarlierRelease_IsSentOnceWithWhatHadJoinedItAndARunOfALoopIsLeftToTheLoop()
    {
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/other" };
        workspaces.Setup(x => x.All(It.IsAny<CancellationToken>())).ReturnsAsync([workspace, other]);
        workspaces.Setup(x => x.Get(other.Id, It.IsAny<CancellationToken>())).ReturnsAsync(other);
        AutomationStore earlier = new();
        await earlier.Open(temp.Path, CancellationToken.None);
        earlier.Save(() => new Dictionary<Guid, StoredAutomation>
        {
            [workspace.Id] = new() { Step = new WorkStep { Source = ActivitySource.Queue, Text = "test it all\nAttached file: /tmp/a.txt", Commit = true }, IsArmed = true },
            [other.Id] = new() { IsStopped = true, Step = new WorkStep { Source = ActivitySource.Loop, Text = "round" } }
        });
        await earlier.Flush();
        List<SavedInput> others = [];
        store.Setup(x => x.LoadInputs(other.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. others]);
        store.Setup(x => x.SaveInputs(other.Id, It.IsAny<IReadOnlyList<SavedInput>>(), It.IsAny<CancellationToken>())).Returns((Guid _, IReadOnlyList<SavedInput> saved, CancellationToken _) =>
        {
            others = [.. saved];
            return Task.CompletedTask;
        });
        // What another workspace is asked may be part of it, which does not make it the same work.
        await EarlierQueue((workspace.Id, "test it all\n\nand the docs\nAttached file: /tmp/a.txt", "Direct", true), (other.Id, "test", "Direct", false));

        await Open();
        await Until(() => Sent().Count == 1);
        End();
        await Until(() => Commits() == 1);
        await Task.Delay(50);

        Assert.Equal(["test it all\n\nand the docs\nAttached file: /tmp/a.txt"], Sent());
        Assert.Empty(inputs);
        Assert.Equal(["test"], others.Select(input => input.Text));
        Assert.Null(followUps.Describe(other.Id).Retry);
    }

    [Fact]
    public async Task AQueueOfAnEarlierReleaseThatCannotBeRead_DoesNotKeepTheServerFromStarting()
    {
        await File.WriteAllTextAsync(temp.Combine("queue.json"), "{ not json");

        await Open();

        Assert.Empty(inputs);
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(PromptFailureKind.UsageLimit, true, true)]
    [InlineData(PromptFailureKind.RateLimit, true, false)]
    [InlineData(PromptFailureKind.Authentication, true, false)]
    [InlineData(PromptFailureKind.Overloaded, true, false)]
    [InlineData(PromptFailureKind.Connection, true, false)]
    [InlineData(PromptFailureKind.ToolMissing, true, false)]
    [InlineData(PromptFailureKind.InvalidRequest, false, false)]
    [InlineData(PromptFailureKind.Configuration, false, false)]
    [InlineData(PromptFailureKind.Unknown, false, false)]
    public void TheKindOfAFailure_TellsWhetherItPassesAndWhetherItIsAUsageLimit(PromptFailureKind? kind, bool passes, bool isLimit) => Assert.Equal((passes, isLimit), (kind.IsPassing, kind.IsLimit));

    [Fact]
    public void AFailureOfTheAi_IsReportedWithItsKindAndAnyOtherWithout()
    {
        RequestException reported = new PromptException(PromptFailureKind.Overloaded, "busy").Reported();
        RequestException own = new("no");

        Assert.Equal(("busy", PromptFailureKind.Overloaded), (reported.Message, reported.Kind));
        Assert.Null(new ArgumentException("bad").Reported().Kind);
        Assert.Same(own, own.Reported());
    }
}
