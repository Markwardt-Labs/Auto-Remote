namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class EndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new();

    private SemaphoreSlim? commitGate;

    // Every prompt the AI got, as it got it.
    private readonly ConcurrentQueue<string> aiGot = new();

    // How often the AI cannot run for a prompt that starts with "outage" before it answers one.
    private int outages;

    private CancellationTokenSource stopping = new();

    private Task running = Task.CompletedTask;

    private PromptService promptsOf = null!;

    private PrompterHost hostOf = null!;

    private Func<Task> flushOf = null!;

    private IServerConnection connection = null!;

    private readonly List<RemoteEvent> received = [];

    private ConnectionSettings settings = null!;

    private FakePrompter prompterOf = null!;

    private Mock<IUsageService> usageOf = null!;

    private UpdatePause updatesOf = null!;

    private IFollowUps followUpsOf = null!;

    private readonly Mock<IServerUpdater> updater = new();

    public Task InitializeAsync() => Open();

    // A whole new server over the same data, with the AI conversations the last one had.
    private async Task Open()
    {
        string fakeDotnet = temp.Combine("fake-dotnet");
        await File.WriteAllTextAsync(fakeDotnet, "#!/bin/sh\ncase \"$*\" in *slow.cs*) sleep 30 ;; esac\necho \"display=$DISPLAY wayland=$WAYLAND_DISPLAY other=$AUTO_REMOTE_PROBE\"\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(fakeDotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        ServerConfig config = new() { Port = 0, Key = "secret", DotnetCommand = fakeDotnet, DataFolder = temp.Combine("data"), SpeechCommand = "sh", SpeechArguments = ["-c", "echo said $(wc -c < \"$1\")", "speech", "{file}"] };
        FolderBrowser folders = new();
        WorkspaceStore store = new();
        EventHub hub = new();
        GitService git = new();
        WorkspaceActivity activity = new(hub);
        WorkspaceSnapshots snapshots = new(git);
        FakePrompter prompter = prompterOf ??= new() { OnCreate = session => session.ReplyWith(Answer) };
        PrompterHost host = hostOf = new((_, environment) => Opened(environment));
        WorkspaceManager workspaces = new(store, folders, hub, host);
        ISessionTools? tools = null;
        ISideIntegrations? integrations = null;
        ShellCommandLog shellCommands = new();
        IFollowUps? followUps = null;
        PromptService prompts = promptsOf = new(workspaces, store, host, hub, activity, snapshots, null, () => tools, shellCommands, () => followUps);
        SpeechService speech = new(Mock.Of<IWhisperRuntime>(), (_, _) => Mock.Of<ISpeechReader>());
        SavedInputs savedInputs = new(store, workspaces, hub, speech);
        WorkspaceVersioning versioning = new(git, prompts, hub, activity);
        Mock<IUsageService> usage = usageOf = new();
        UpdatePause? updates = null;
        WindowGuard windows = new(workspaces, prompts, usage.Object, host, hub, null, null, null, () => updates?.IsHolding == true) { CheckEvery = TimeSpan.FromMilliseconds(50), RecheckEvery = TimeSpan.FromMilliseconds(1200), SettleFor = TimeSpan.FromMilliseconds(100) };
        updates = updatesOf = new(workspaces, prompts, activity, windows, () => followUps!, hub, Mock.Of<ILog>()) { CheckEvery = TimeSpan.FromMilliseconds(30) };
        UpdateGuard guard = new(windows, updates);
        WorkspaceLoops loops = new(workspaces, prompts, activity, usage.Object, hub, TimeSpan.FromMilliseconds(20), null, guard, id => integrations?.IsDelivering(id) == true, () => followUps);
        ScriptRunner scripts = new(hub);
        tools = new CombinedSessionTools([new SideSessionTools(() => integrations!), new OutcomeTools(() => followUps!)]);
        WorkspaceWatcher watcher = new(hub, Mock.Of<ILog>(), TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(300));
        SideSessionRepository sideRepository = new(git);
        SideSessions sideSessions = new(workspaces, sideRepository, store, prompts, loops, scripts, guard, snapshots, watcher, hub, Mock.Of<ILog>(), () => followUps);
        ActivityLog journal = new(hub, Mock.Of<ILog>());
        integrations = new SideIntegrations(workspaces, sideSessions, sideRepository, prompts, activity, loops, scripts, guard, snapshots, hub, Mock.Of<ILog>(), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100), () => followUps, journal);
        AutomationStore automation = new(Mock.Of<ILog>());
        followUps = new FollowUps(workspaces, savedInputs, prompts, activity, versioning, git, loops, guard, hub, journal, automation, integrations.IsDelivering, TimeSpan.FromMilliseconds(30), integrations.Reopen, updates.IsSuspended);
        followUpsOf = followUps;
        AgendaService agenda = new(workspaces, followUps, savedInputs, loops, prompts, guard, activity, hub, id => integrations.Pending(id), TimeSpan.FromMilliseconds(50), updates.IsSuspended);
        FinishedWork finishedWork = new(workspaces, agenda, activity, loops, guard, hub, Mock.Of<ILog>(), TimeSpan.FromMilliseconds(30));
        flushOf = async () =>
        {
            await automation.Flush();
            await journal.Flush();
            await finishedWork.Flush();
        };
        RequestHandler handler = new(workspaces, folders, new WorkspaceFileBrowser(), git, versioning, savedInputs, new ErrorHistory(store, workspaces, hub), guard, prompts, new DiagramService(), scripts, usage.Object, activity, new WorkspaceControl(activity, prompts, versioning, snapshots), speech, host, loops, watcher, updater.Object, Mock.Of<ILog>(), sideSessions, integrations, sideRepository, new ResourceMonitor(new ProcessSource(), shellCommands, workspaces, activity, scripts), followUps, journal, agenda, finishedWork, updates, attachments: new AttachmentCleanup(workspaces, store, loops, prompts, followUps, Mock.Of<ILog>()), traces: new WorkspaceTraces(workspaces, git, null, Mock.Of<ILog>()));
        await handler.Open(config, stopping.Token);
        ConnectionServer server = new(new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3")), new IMessageChannel.Factory(), new WebSocketUpgrade(new WebPage(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"))), new CertificateProvider(), handler, hub, Mock.Of<ILog>());
        TaskCompletionSource<int> listening = new();
        server.Listening += listening.SetResult;
        running = server.Run(config, stopping.Token);
        int port = await listening.Task;

        settings = new ConnectionSettings { Host = "127.0.0.1", Port = port, AccessKey = "secret" };
        connection = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(settings, CancellationToken.None);
        connection.EventReceived += remoteEvent =>
        {
            lock (received)
            {
                received.Add(remoteEvent);
            }
        };
    }

    // What was asked, without what the server adds for the AI.
    private string Asked(string text) => text.Split("\n\n[Auto Remote]\n")[0];

    private FakePrompter Opened(PromptEnvironment environment)
    {
        prompterOf.Reconfigure(environment);
        return prompterOf;
    }

    private PromptFailureEvent Failure(PromptFailureKind kind, string message) => new() { Failure = new PromptFailure { Kind = kind, Message = message } };

    private IEnumerable<PromptEvent> Answer(FakePrompt prompt)
    {
        string asked = Asked(prompt.Text);
        aiGot.Enqueue(prompt.Text);

        if (prompt.Text.StartsWith("Write a git commit message", StringComparison.Ordinal))
        {
            commitGate?.Wait(TimeSpan.FromSeconds(10));
            return [new PromptMessageEvent { Text = $"Add {string.Join(' ', Regex.Matches(prompt.Text, @"gated-[a-z]+").Select(match => match.Value).Distinct())}" }];
        }

        if (asked.StartsWith("line", StringComparison.Ordinal))
        {
            return InLine(asked);
        }

        if (asked.StartsWith("gate", StringComparison.Ordinal))
        {
            return Gated(asked);
        }

        if (asked.StartsWith("fail", StringComparison.Ordinal))
        {
            return [Failure(PromptFailureKind.Unknown, "boom: " + asked)];
        }

        if (asked.StartsWith("outage", StringComparison.Ordinal) && Interlocked.Decrement(ref outages) >= 0)
        {
            return [Failure(PromptFailureKind.Overloaded, "The service is overloaded.")];
        }

        if (asked.StartsWith("stream", StringComparison.Ordinal))
        {
            return Writing(asked.EndsWith("aloud", StringComparison.Ordinal));
        }

        if (asked.StartsWith("work", StringComparison.Ordinal))
        {
            return [new PromptToolCallEvent { Id = "t1", Name = "shell", Input = JsonElement.Parse("{\"command\":\"ls\"}") }, new PromptToolResultEvent { Id = "t1", Output = "a.txt" }, new PromptMessageEvent { Text = "reply to " + asked }];
        }

        if (asked == "long")
        {
            Thread.Sleep(600);
        }

        return [new PromptMessageEvent { Text = "reply to " + asked }];
    }

    // Work that goes on until the test lets it end, and then fails when told to.
    private IEnumerable<PromptEvent> Gated(string text)
    {
        Assert.True(Gate(text).Wait(TimeSpan.FromSeconds(20)), $"Nothing let '{text}' end.");
        yield return text.EndsWith("badly", StringComparison.Ordinal) ? Failure(PromptFailureKind.Unknown, "boom") : new PromptMessageEvent { Text = "reply to " + text };
    }

    // Work that waits for the local AI behind two others until the test lets it begin.
    private IEnumerable<PromptEvent> InLine(string text)
    {
        yield return new PromptWaitingEvent { Ahead = 2 };

        foreach (PromptEvent said in Gated(text))
        {
            yield return said;
        }
    }

    private SemaphoreSlim Gate(string text) => gates.GetOrAdd(text, _ => new SemaphoreSlim(0));

    private IEnumerable<PromptEvent> Writing(bool shown)
    {
        foreach (string piece in (string[])["The ", "answer ", "is ", "streamed."])
        {
            yield return new PromptDeltaEvent { Text = piece };

            if (!shown)
            {
                Thread.Sleep(150);
                continue;
            }

            // A piece still waiting when the finished message arrives is dropped, so the AI goes on only once the client has its piece.
            for (int attempt = 0; attempt < 1000 && !Streamed().EndsWith(piece, StringComparison.Ordinal); attempt++)
            {
                Thread.Sleep(10);
            }
        }

        yield return new PromptMessageEvent { Text = "The answer is streamed." };
    }

    private string Streamed()
    {
        lock (received)
        {
            return string.Concat(received.Where(item => item.Kind == RemoteEventKind.MessageDelta).Select(item => item.Text));
        }
    }

    // The activity, the agenda and what finished follow the work, so they may be told after it.
    private RemoteEvent Latest(List<RemoteEvent> events) => events.Last(item => item.Kind is not (RemoteEventKind.ActivityChanged or RemoteEventKind.AgendaChanged or RemoteEventKind.FinishedChanged));

    private async Task<List<RemoteEvent>> Received(Func<List<RemoteEvent>, bool> done)
    {
        for (int attempt = 0; attempt < 750; attempt++)
        {
            lock (received)
            {
                if (done(received))
                {
                    return [.. received];
                }
            }

            await Task.Delay(20);
        }

        lock (received)
        {
            Assert.Fail("Timed out waiting for events: " + string.Join(", ", received.Select(remoteEvent => $"{remoteEvent.Kind}:{remoteEvent.Message?.Text}{remoteEvent.Working}{remoteEvent.Path}{remoteEvent.Error}")));
            return [];
        }
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        // Nothing is left blocked on a gate once the test is over.
        foreach (SemaphoreSlim gate in gates.Values)
        {
            gate.Release(10);
        }

        await Shut();
        // A restart keeps it, as it holds the conversations.
        await hostOf.DisposeAsync();
        temp.Dispose();
    }

    private async Task Shut(Action? ending = null)
    {
        await connection.DisposeAsync();
        await stopping.CancelAsync();
        // What the AI of the server that is ending still does.
        ending?.Invoke();
        await running;
        await promptsOf.Close();
        // As the server itself does when it stops.
        await flushOf();
        // Other things the server writes as it goes may still be on their way to the disk.
        await Task.Delay(100);
        stopping.Dispose();
    }

    [Theory]
    [InlineData("wss://myserver")]
    [InlineData("192.168.1.5:52679")]
    [InlineData("my server")]
    public async Task Connect_ToAHostThatCannotBeOneFailsLikeAnyServerThatCannotBeReached(string host)
        => await Assert.ThrowsAsync<IOException>(() => new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = host, Port = 5, AccessKey = "k" }, CancellationToken.None));

    private async Task<(WorkspaceInfo Workspace, string Folder)> Repository(string name)
    {
        FolderListing folder = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, name, CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        await connection.GitSetRemote(workspace.Id, "/nonexistent/app.git", CancellationToken.None);
        File.WriteAllText(Path.Combine(folder.Path, "first.txt"), "first\n");
        await connection.GitCommit(workspace.Id, "first", CancellationToken.None);
        return (workspace, folder.Path);
    }

    private async Task<string[]> Commits(Guid id) => [.. (await connection.GetGitHistory(id, 0, 20, CancellationToken.None)).Commits.Select(commit => commit.Subject)];

    private async Task Eventually(Func<Task<bool>> condition, string what)
    {
        for (int attempt = 0; attempt < 400; attempt++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(25);
        }

        lock (received)
        {
            Assert.Fail($"{what} never happened: " + string.Join(", ", received.Select(remoteEvent => $"{remoteEvent.Kind}:{remoteEvent.Message?.Text}{remoteEvent.State}{remoteEvent.Working}{remoteEvent.AutoCommit}{remoteEvent.Error}")));
        }
    }

    // Waits until the error of the given attempt has paused the chat.
    private Task Paused(Guid id, int attempt, string text) => Eventually(async () => AiGot(text).Length == attempt && await connection.GetWorkspaceState(id, CancellationToken.None) == WorkspaceState.Ready && await connection.GetAgenda(id, CancellationToken.None) is { IsStopped: true, Error: not null }, $"The pause after attempt {attempt}");

    private Task Working(Guid id) => Eventually(async () => await connection.GetWorkspaceState(id, CancellationToken.None) == WorkspaceState.Working, "The work");

    private Task Idle(Guid id) => Eventually(async () => await connection.GetWorkspaceState(id, CancellationToken.None) == WorkspaceState.Ready && (await connection.GetHistory(id, null, null, null, CancellationToken.None)) is { Working: false, AutoCommit: AutoCommitState.Off }, "The end of the work");

    private async Task<string[]> Said(Guid id) => [.. (await connection.GetHistory(id, null, 100, null, CancellationToken.None)).Messages.Where(message => message.Role == MessageRole.User).Select(message => message.Text)];

    [Fact]
    public async Task AutoCommit_CommitsTheChangesOnceTheWorkEndsWithNoReadyMomentInBetweenAndOnlyForThatWork()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("committed");
        await Assert.ThrowsAsync<RemoteException>(() => connection.SetAutoCommit(workspace.Id, true, CancellationToken.None));
        await connection.Prompt(workspace.Id, "gate one", CancellationToken.None);
        await Working(workspace.Id);
        Assert.Equal(AutoCommitState.Off, (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit);
        await connection.SetAutoCommit(workspace.Id, true, CancellationToken.None);
        Assert.Equal(AutoCommitState.On, (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit);
        File.WriteAllText(Path.Combine(folder, "gated-one.txt"), "one\n");
        commitGate = new SemaphoreSlim(0);
        lock (received)
        {
            received.Clear();
        }

        Gate("gate one").Release();
        await Eventually(async () => (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit == AutoCommitState.Committing, "The commit");

        // Nothing else starts before the commit is done.
        Assert.Equal(WorkspaceState.Managing, await connection.GetWorkspaceState(workspace.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => connection.Prompt(workspace.Id, "too soon", CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => connection.SetAutoCommit(workspace.Id, false, CancellationToken.None));

        commitGate.Release();
        await Idle(workspace.Id);

        Assert.Equal(["Add gated-one", "first"], await Commits(workspace.Id));
        List<RemoteEvent> events = await Received(items => items.Any(item => item.Kind == RemoteEventKind.AutoCommitChanged && item.AutoCommit == AutoCommitState.Off));
        // The chat ends with the note of the commit, which was told before the workspace was ready again.
        ChatMessage note = (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).Messages[^1];
        Assert.Equal(("Add gated-one", true), (note.Text, note.IsCommit));
        Assert.Contains(events, item => item.Kind == RemoteEventKind.MessageAdded && item.Message is { IsCommit: true, Text: "Add gated-one" });
        int committing = events.FindIndex(item => item.AutoCommit == AutoCommitState.Committing);
        int stopped = events.FindIndex(item => item.Kind == RemoteEventKind.WorkingChanged && item.Working == false);
        int ready = events.FindIndex(item => item.Kind == RemoteEventKind.StateChanged && item.State == WorkspaceState.Ready);
        Assert.InRange(committing, 0, stopped - 1);
        Assert.True(ready > stopped, "The workspace was ready between the work and the commit.");

        commitGate = null;
        await connection.Prompt(workspace.Id, "gate two", CancellationToken.None);
        await Working(workspace.Id);
        File.WriteAllText(Path.Combine(folder, "gated-two.txt"), "two\n");
        Gate("gate two").Release();
        await Idle(workspace.Id);

        Assert.Equal(["Add gated-one", "first"], await Commits(workspace.Id));

        // The commit of the Auto Commit action is noted too, a commit with a message of the user's own is not.
        await connection.GitAutoCommit(workspace.Id, "Add the second file", CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "by-hand.txt"), "mine\n");
        await connection.GitCommit(workspace.Id, "My own commit", CancellationToken.None);

        await Eventually(async () => (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).Messages.Count(message => message.IsCommit) == 2, "The note of the Auto Commit action");
        Assert.Equal(["Add gated-one", "Add the second file"], (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).Messages.Where(message => message.IsCommit).Select(message => message.Text));
        Assert.Equal(["My own commit", "Add the second file", "Add gated-one", "first"], await Commits(workspace.Id));
    }

    // With the hook, the work leaves a change that is gone by the time git has run it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutoCommit_MakesNoCommitForWorkThatLeavesNoChange(bool undoneByHook)
    {
        (WorkspaceInfo workspace, string folder) = await Repository(undoneByHook ? "formatted-away" : "unchanged");
        string file = Path.Combine(folder, "first.txt");

        if (undoneByHook)
        {
            string hook = Path.Combine(folder, ".git", "hooks", "pre-commit");
            Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
            File.WriteAllText(hook, "#!/bin/sh\nprintf 'first\\n' > first.txt\ngit add first.txt\n");

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        await connection.Prompt(workspace.Id, "gate idle", CancellationToken.None);
        await Working(workspace.Id);
        await connection.SetAutoCommit(workspace.Id, true, CancellationToken.None);
        File.WriteAllText(file, undoneByHook ? "first   \n" : "first\n");

        Gate("gate idle").Release();
        await Idle(workspace.Id);

        Assert.Equal(["first"], await Commits(workspace.Id));
        Assert.Equal("first\n", File.ReadAllText(file));
        Assert.DoesNotContain((await connection.GetHistory(workspace.Id, null, 100, null, CancellationToken.None)).Messages, message => message.IsCommit);
        ActivityEntry done = Assert.Single((await connection.GetActivity(workspace.Id, null, 10, CancellationToken.None)).Entries);
        Assert.Equal((ActivityOutcome.Done, null, null, false), (done.Outcome, done.Commit, done.CommitError, done.NeedsAttention));

        lock (received)
        {
            Assert.DoesNotContain(received, item => item.Kind == RemoteEventKind.Failed);
        }
    }

    [Fact]
    public async Task QueuedInputs_RunInOrderAndQueuingToCommitDuringASentMessageCommitsItFirstSoEachGetsACommitOfItsOwn()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("queued");
        await connection.Prompt(workspace.Id, "gate current", CancellationToken.None);
        await Working(workspace.Id);
        await connection.SaveInput(workspace.Id, new() { Text = "kept for later" }, null, CancellationToken.None);
        // Neither sending a message nor keeping a draft turns the commit on.
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));
        await connection.QueueInput(workspace.Id, new() { Text = "gate next" }, null, CancellationToken.None);
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        IReadOnlyList<SavedInput> saved = await connection.QueueInput(workspace.Id, new() { Text = "gate last" }, null, CancellationToken.None);

        Assert.Equal([("gate next", true), ("gate last", true), ("kept for later", false)], saved.Select(input => (input.Text, input.IsQueued)));
        File.WriteAllText(Path.Combine(folder, "gated-current.txt"), "current\n");
        Gate("gate current").Release();

        await Sent(workspace.Id, "gate next");
        Assert.Equal(["Add gated-current", "first"], await Commits(workspace.Id));
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        Assert.Equal(["gate last", "kept for later"], (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).Select(input => input.Text));
        File.WriteAllText(Path.Combine(folder, "gated-next.txt"), "next\n");
        Gate("gate next").Release();

        await Sent(workspace.Id, "gate last");
        Assert.Equal(["Add gated-next", "Add gated-current", "first"], await Commits(workspace.Id));
        File.WriteAllText(Path.Combine(folder, "gated-last.txt"), "last\n");
        Gate("gate last").Release();
        await Idle(workspace.Id);

        Assert.Equal(["Add gated-last", "Add gated-next", "Add gated-current", "first"], await Commits(workspace.Id));
        Assert.Equal(["gate current", "gate next", "gate last"], await Said(workspace.Id));
        // Only work nobody may be there for is told so, in an addition the chat does not show.
        Assert.Equal("gate current", Assert.Single(AiGot("gate current")));
        Assert.Contains("This work runs unattended", Assert.Single(AiGot("gate next")));
    }

    [Fact]
    public async Task ACommitThatOnlyQueuingTurnedOn_GoesOffAgainWithTheLastQueuedInputThatWantsItAndTheUsersChoiceStays()
    {
        (WorkspaceInfo workspace, _) = await Repository("rethought");
        await connection.Prompt(workspace.Id, "gate thinking", CancellationToken.None);
        await Working(workspace.Id);

        Guid toggled = (await connection.QueueInput(workspace.Id, new() { Text = "gate toggled" }, null, CancellationToken.None))[0].Id;
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        await connection.QueueInput(workspace.Id, new() { Text = "gate toggled", AutoCommit = false }, toggled, CancellationToken.None);
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));
        Guid deleted = (await connection.QueueInput(workspace.Id, new() { Text = "gate deleted" }, null, CancellationToken.None))[1].Id;
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        await connection.DiscardSavedInput(workspace.Id, deleted, CancellationToken.None);
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));
        Guid loaded = (await connection.QueueInput(workspace.Id, new() { Text = "gate loaded" }, null, CancellationToken.None))[1].Id;
        await connection.SaveInput(workspace.Id, new() { Text = "gate loaded" }, loaded, CancellationToken.None);
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));

        await connection.SetAutoCommit(workspace.Id, true, CancellationToken.None);
        Guid own = (await connection.QueueInput(workspace.Id, new() { Text = "gate own" }, null, CancellationToken.None))[1].Id;
        await connection.DiscardSavedInput(workspace.Id, own, CancellationToken.None);
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        await connection.SetAutoCommit(workspace.Id, false, CancellationToken.None);
        Guid refused = (await connection.QueueInput(workspace.Id, new() { Text = "gate refused" }, null, CancellationToken.None))[1].Id;
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));

        await connection.DiscardSavedInput(workspace.Id, refused, CancellationToken.None);
        await connection.DiscardSavedInput(workspace.Id, toggled, CancellationToken.None);
        Gate("gate thinking").Release();
        await Idle(workspace.Id);
        Assert.Equal(["first"], await Commits(workspace.Id));
    }

    [Fact]
    public async Task QueuedInput_RunsAtOnceWhenNothingIsWorkingAndItsCommitCanBeTurnedOffWhileItWorks()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("immediate");

        await connection.QueueInput(workspace.Id, new() { Text = "gate now" }, null, CancellationToken.None);

        await Working(workspace.Id);
        await Eventually(async () => (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).Count == 0, "The removal from the queue");
        await connection.SetAutoCommit(workspace.Id, false, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-now.txt"), "now\n");
        Gate("gate now").Release();
        await Idle(workspace.Id);
        await Task.Delay(200);

        Assert.Equal(["first"], await Commits(workspace.Id));
        Assert.True((await connection.GetGitStatus(workspace.Id, CancellationToken.None)).HasChanges);
    }

    [Fact]
    public async Task AFailedSentMessage_IsNotCommittedAndPausesTheQueueAndTheAiIsToldWhenItIsSkipped()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("failing");
        await connection.Prompt(workspace.Id, "gate goes badly", CancellationToken.None);
        await Working(workspace.Id);
        await connection.QueueInput(workspace.Id, new() { Text = "gate after" }, null, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-broken.txt"), "broken\n");
        Gate("gate goes badly").Release();

        await Paused(workspace.Id, 1, "gate goes badly");
        Assert.Equal(["gate after"], (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).Select(input => input.Text).ToList());
        await connection.StopWorkspace(workspace.Id, CancellationToken.None);
        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);
        await Sent(workspace.Id, "gate after");

        Assert.Equal(["first"], await Commits(workspace.Id));
        string told = Assert.Single(AiGot("gate after"));
        Assert.Contains("Since your last turn:", told);
        Assert.Contains("\"gate goes badly\" failed: boom", told);
        Assert.Equal(["gate goes badly", "gate after"], await Said(workspace.Id));
        Gate("gate after").Release();
        await Idle(workspace.Id);
        // What the failed work left behind goes along with the next commit.
        Assert.Equal(["Add gated-broken", "first"], await Commits(workspace.Id));
        Assert.Empty(await connection.GetSavedInputs(workspace.Id, CancellationToken.None));
        ActivityEntry failed = Assert.Single(await Activity(workspace.Id), entry => entry.Title == "gate goes badly");
        Assert.Equal((ActivitySource.Send, ActivityOutcome.Stopped, null), (failed.Source, failed.Outcome, failed.Commit));
    }

    [Fact]
    public async Task AQueuedInputThatFails_PausesTheQueueIsDoneAgainOnEachResumeAndCanBeSkipped()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("retried");
        await connection.QueueInput(workspace.Id, new() { Text = "gate broken badly" }, null, CancellationToken.None);
        await connection.QueueInput(workspace.Id, new() { Text = "gate following" }, null, CancellationToken.None);

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            await Reached(workspace.Id, "gate broken badly", attempt);
            File.WriteAllText(Path.Combine(folder, "gated-broken.txt"), $"attempt {attempt}\n");
            Gate("gate broken badly").Release();
            await Paused(workspace.Id, attempt, "gate broken badly");

            if (attempt < 3)
            {
                await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);
            }
        }

        await connection.StopWorkspace(workspace.Id, CancellationToken.None);
        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);
        await Sent(workspace.Id, "gate following");

        Assert.Equal(["gate broken badly", "gate following"], await Said(workspace.Id));
        Assert.Equal(["Resumed: gate broken badly", "Resumed: gate broken badly"], await Notes(workspace.Id, true));
        Assert.Equal(["first"], await Commits(workspace.Id));
        string[] attempts = AiGot("gate broken badly");
        Assert.DoesNotContain("The previous attempt", attempts[0]);
        Assert.All(attempts.Skip(1), text => Assert.Contains("The previous attempt at this ended with an error: boom Check what was already done", text));
        Assert.Contains("\"gate broken badly\" failed: boom", Assert.Single(AiGot("gate following")));
        ActivityEntry given = Assert.Single(await Activity(workspace.Id), entry => entry.Title == "gate broken badly");
        Assert.Equal((ActivityOutcome.Stopped, true, null), (given.Outcome, given.NeedsAttention, given.Commit));
        Gate("gate following").Release();
        await Idle(workspace.Id);
        Assert.Equal(["Add gated-broken", "first"], await Commits(workspace.Id));
    }

    [Fact]
    public async Task WhileTheAiCannotRun_TheChatIsPausedWithTheQueueAsItIsUntilResumed()
    {
        (WorkspaceInfo workspace, _) = await Repository("outage");
        outages = 2;

        await connection.QueueInput(workspace.Id, new() { Text = "outage one" }, null, CancellationToken.None);
        await connection.QueueInput(workspace.Id, new() { Text = "two" }, null, CancellationToken.None);

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            await Paused(workspace.Id, attempt, "outage one");
            await Task.Delay(300);
            Assert.Equal(attempt, AiGot("outage one").Length);
            Assert.Equal(attempt, (await Notes(workspace.Id, false)).Length);
            Agenda paused = await connection.GetAgenda(workspace.Id, CancellationToken.None);
            Assert.StartsWith("Paused after an error: The service is over", paused.Status);
            Assert.Equal(["two"], (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).Where(input => input.IsQueued).Select(input => input.Text).ToList());
            await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);
        }

        await Eventually(async () => (await Said(workspace.Id)).Contains("two"), "The second input");
        await Idle(workspace.Id);
        Assert.Equal(["outage one", "two"], await Said(workspace.Id));
        Assert.Equal(["Resumed: outage one", "Resumed: outage one"], await Notes(workspace.Id, true));
        Assert.All(await Notes(workspace.Id, false), note => Assert.StartsWith("Paused after an error: The service is over", note));
        // Nothing of the work was done, so there is nothing for the AI to check.
        Assert.All(AiGot("outage one"), text => Assert.DoesNotContain("The previous attempt", text));
        ActivityEntry waited = Assert.Single(await Activity(workspace.Id), entry => entry.Title == "outage one");
        Assert.Equal((ActivityOutcome.Done, false), (waited.Outcome, waited.NeedsAttention));
        Assert.Contains(waited.Notes, note => note.Contains("waits to be resumed"));
    }

    [Fact]
    public async Task StoppedWork_IsNotCommittedAndLeavesTheChatStoppedWhichNeitherQueuingNorSendingResumes()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("stopped");
        await connection.Prompt(workspace.Id, "gate stopped", CancellationToken.None);
        await Working(workspace.Id);
        await connection.QueueInput(workspace.Id, new() { Text = "gate taken" }, null, CancellationToken.None);
        await connection.QueueInput(workspace.Id, new() { Text = "gate deleted" }, null, CancellationToken.None);
        await connection.QueueInput(workspace.Id, new() { Text = "gate kept" }, null, CancellationToken.None);
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        File.WriteAllText(Path.Combine(folder, "gated-half.txt"), "half\n");

        Task stopping = connection.StopWorkspace(workspace.Id, CancellationToken.None);
        // Only once the stop has the work, or the AI could end it before the stop arrives.
        await Halting(workspace.Id);
        Gate("gate stopped").Release();
        await stopping;
        await Idle(workspace.Id);
        await Task.Delay(300);

        Assert.Equal(["first"], await Commits(workspace.Id));
        Agenda held = await connection.GetAgenda(workspace.Id, CancellationToken.None);
        Assert.Equal((true, true, false, "Paused · 3 up next"), (held.IsStopped, held.IsPaused, held.IsPending, held.Status));
        IReadOnlyList<SavedInput> waiting = await connection.GetSavedInputs(workspace.Id, CancellationToken.None);
        Assert.All(waiting, input => Assert.True(input.IsQueued));
        SavedInput taken = (await connection.SaveInput(workspace.Id, new() { Text = "gate taken" }, waiting[0].Id, CancellationToken.None)).Single(input => input.Id == waiting[0].Id);
        Assert.False(taken.IsQueued);
        await connection.DiscardSavedInput(workspace.Id, taken.Id, CancellationToken.None);
        await connection.DiscardSavedInput(workspace.Id, waiting[1].Id, CancellationToken.None);

        await connection.QueueInput(workspace.Id, new() { Text = "gate new" }, null, CancellationToken.None);
        await Task.Delay(300);
        Assert.Equal(["gate stopped"], await Said(workspace.Id));

        await connection.Prompt(workspace.Id, "gate manual", CancellationToken.None);
        await Working(workspace.Id);
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));
        Gate("gate manual").Release();
        await Idle(workspace.Id);
        await Task.Delay(300);
        Assert.Equal(["gate stopped", "gate manual"], await Said(workspace.Id));
        Assert.True((await connection.GetAgenda(workspace.Id, CancellationToken.None)).IsStopped);
        Assert.Equal(["first"], await Commits(workspace.Id));

        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);

        await Sent(workspace.Id, "gate kept");
        Assert.Equal(["gate new"], (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).Select(input => input.Text));
        Gate("gate kept").Release();
        await Sent(workspace.Id, "gate new");
        Gate("gate new").Release();
        await Idle(workspace.Id);
        Assert.Equal(["gate stopped", "gate manual", "gate kept", "gate new"], await Said(workspace.Id));
        Assert.Equal("Add gated-half", (await Commits(workspace.Id))[0]);
    }

    [Fact]
    public async Task ResumeAutomation_SendsWhatAStopHeldAndTheStopAndTheResumeAreToldToEveryClient()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("resumed");
        await connection.Prompt(workspace.Id, "gate given up", CancellationToken.None);
        await Working(workspace.Id);
        await connection.QueueInput(workspace.Id, new() { Text = "gate resumed" }, null, CancellationToken.None);
        Task stopping = connection.StopWorkspace(workspace.Id, CancellationToken.None);
        // Only once the stop has the work, or the AI could end it before the stop arrives.
        await Halting(workspace.Id);
        Gate("gate given up").Release();
        await stopping;
        await Idle(workspace.Id);
        await Received(items => items.Any(item => item.Kind == RemoteEventKind.AgendaChanged && item.Agenda is { IsStopped: true, IsPaused: true, Status: "Paused · 1 up next" }));
        await Task.Delay(300);
        Assert.Equal(["gate given up"], await Said(workspace.Id));
        ActivityEntry stopped = Assert.Single(await Activity(workspace.Id));
        Assert.Equal((ActivityOutcome.Stopped, false), (stopped.Outcome, stopped.NeedsAttention));
        int mark = Mark();

        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);

        await Sent(workspace.Id, "gate resumed");
        await Received(items => items.Skip(mark).Any(item => item.Kind == RemoteEventKind.AgendaChanged && item.Agenda is { IsStopped: false }));
        File.WriteAllText(Path.Combine(folder, "gated-resumed.txt"), "resumed\n");
        Gate("gate resumed").Release();
        await Idle(workspace.Id);
        Assert.Equal("Add gated-resumed", (await Commits(workspace.Id))[0]);
        Assert.Empty(await connection.GetSavedInputs(workspace.Id, CancellationToken.None));
    }

    [Fact]
    public async Task StoppingARunOfALoop_HoldsTheLoopUntilItIsResumedInsteadOfEndingIt()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("held");
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate held loop", AutoCommit = true }, CancellationToken.None);
        await Sent(workspace.Id, "gate held loop");
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        File.WriteAllText(Path.Combine(folder, "gated-held.txt"), "held\n");
        Task stopping = connection.StopWorkspace(workspace.Id, CancellationToken.None);
        await Halting(workspace.Id);
        Gate("gate held loop").Release();
        await stopping;
        await Idle(workspace.Id);
        await Task.Delay(300);

        Assert.NotNull(await Loop(workspace.Id));
        Assert.True((await connection.GetAgenda(workspace.Id, CancellationToken.None)).IsStopped);
        Assert.Equal(1, await SaidTimes(workspace.Id, "gate held loop"));
        Assert.Equal(["first"], await Commits(workspace.Id));

        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);

        await Sent(workspace.Id, "gate held loop", 2);
        Gate("gate held loop").Release();
        // A loop set to commit has each of its runs committed.
        await Sent(workspace.Id, "gate held loop", 3);
        Assert.Equal(["Add gated-held", "first"], await Commits(workspace.Id));
        await connection.CancelLoop(workspace.Id, null, CancellationToken.None);
        Gate("gate held loop").Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task ALoopSetToCommit_SendsItsNextRunOnlyOnceTheCommitOfTheLastOneIsMade()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("between");
        commitGate = new SemaphoreSlim(0);
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate between runs", AutoCommit = true }, CancellationToken.None);

        foreach ((int run, string name, string[] commits) in new (int, string, string[])[] { (1, "gated-early", ["Add gated-early", "first"]), (2, "gated-later", ["Add gated-later", "Add gated-early", "first"]) })
        {
            await Sent(workspace.Id, "gate between runs", run);
            File.WriteAllText(Path.Combine(folder, $"{name}.txt"), $"{name}\n");
            Gate("gate between runs").Release();
            await Eventually(async () => await AutoCommit(workspace.Id) == AutoCommitState.Committing, "The commit");

            // The loop has no interval, so only the commit holds the next run back.
            await Task.Delay(750);
            Assert.Equal(run, await SaidTimes(workspace.Id, "gate between runs"));
            commitGate.Release();
            await Sent(workspace.Id, "gate between runs", run + 1);
            Assert.Equal(commits, await Commits(workspace.Id));
        }

        await connection.CancelLoop(workspace.Id, null, CancellationToken.None);
        Gate("gate between runs").Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task UpdateLoop_OverTheWireChangesWhatTheNextRunOfTheSameLoopSends()
    {
        (WorkspaceInfo workspace, _) = await Repository("changed");
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate first way" }, CancellationToken.None);
        await Sent(workspace.Id, "gate first way");
        LoopInfo before = (await Loop(workspace.Id))!;

        // A loop that is not the one that runs, such as one that took the place of the one a client shows, is neither changed nor cancelled.
        RemoteException other = await Assert.ThrowsAsync<RemoteException>(() => connection.UpdateLoop(workspace.Id, new LoopSettings { Prompt = "x" }, before.StartedAt.AddTicks(-1), CancellationToken.None));
        Assert.Equal("The loop has ended.", other.Message);
        await connection.CancelLoop(workspace.Id, before.StartedAt.AddTicks(-1), CancellationToken.None);

        // When it started names the loop exactly also after the way over the wire.
        await connection.UpdateLoop(workspace.Id, new LoopSettings { Prompt = "gate second way", Condition = LoopCondition.Runs, Runs = 2 }, before.StartedAt, CancellationToken.None);

        LoopInfo after = (await Loop(workspace.Id))!;
        Assert.Equal(("gate second way", 2, before.StartedAt, 1), (after.Settings.Prompt, after.Settings.Runs, after.StartedAt, after.Runs));
        Gate("gate first way").Release();
        await Sent(workspace.Id, "gate second way");
        Gate("gate second way").Release();
        await Received(items => items.Any(item => item.Kind == RemoteEventKind.LoopChanged && item.Loop is null && item.Text == "The loop made all its runs."));
        await Idle(workspace.Id);
        Assert.Equal(1, await SaidTimes(workspace.Id, "gate first way"));
        RemoteException refused = await Assert.ThrowsAsync<RemoteException>(() => connection.UpdateLoop(workspace.Id, new LoopSettings { Prompt = "x" }, before.StartedAt, CancellationToken.None));
        Assert.Equal("No loop runs in this workspace.", refused.Message);

        // Cancelling where no loop runs has the client told so, whatever it showed.
        int heard = (await Received(_ => true)).Count(item => item.Kind == RemoteEventKind.LoopChanged && item.Loop is null);
        await connection.CancelLoop(workspace.Id, before.StartedAt, CancellationToken.None);
        await Received(item => item.Count(told => told.Kind == RemoteEventKind.LoopChanged && told.Loop is null) > heard);
    }

    [Fact]
    public async Task AFailedRunPausesALoopWithoutEndingItAndIsDoneAgainOnResume()
    {
        (WorkspaceInfo workspace, _) = await Repository("unlucky");

        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "fail every run", Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Paused(workspace.Id, 1, "fail every run");
        await Task.Delay(300);
        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);
        await Paused(workspace.Id, 2, "fail every run");

        // The same run again, which the chat asked for once, and the loop waits for it.
        Assert.Equal(1, await SaidTimes(workspace.Id, "fail every run"));
        Assert.Equal(1, (await Loop(workspace.Id))!.Runs);
        Assert.Single(await Activity(workspace.Id), entry => entry is { Source: ActivitySource.Loop, NeedsAttention: true });

        // Giving the run up lets the loop go on with its next one.
        await connection.StopWorkspace(workspace.Id, CancellationToken.None);
        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);
        await Paused(workspace.Id, 3, "fail every run");
        Assert.Equal(2, await SaidTimes(workspace.Id, "fail every run"));
    }

    [Fact]
    public async Task ARestartOfTheServer_TakesInterruptedWorkUpAgainWithANoteAboutItAndRestoresTheLoop()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("restarted");
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate restored", IntervalSeconds = 600 }, CancellationToken.None);
        await Sent(workspace.Id, "gate restored");
        Gate("gate restored").Release();
        await Eventually(async () => await Loop(workspace.Id) is { IsRunning: false }, "The end of the run");
        await Idle(workspace.Id);
        await connection.Prompt(workspace.Id, "gate interrupted", CancellationToken.None);
        await Sent(workspace.Id, "gate interrupted");
        await connection.SetAutoCommit(workspace.Id, true, CancellationToken.None);
        await connection.QueueInput(workspace.Id, new() { Text = "gate waiting" }, null, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-interrupted.txt"), "interrupted\n");

        await Restart("gate interrupted");

        await Reached(workspace.Id, "gate interrupted", 2);
        Assert.Equal(1, await SaidTimes(workspace.Id, "gate interrupted"));
        Assert.Equal(["Resumed after a server restart: gate interrupted"], await Notes(workspace.Id, true));
        Assert.DoesNotContain("The server restarted", AiGot("gate interrupted")[0]);
        Assert.Contains("The server restarted while you were working on this. Check what was already done", AiGot("gate interrupted")[1]);
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        LoopInfo restored = (await Loop(workspace.Id))!;
        Assert.Equal(("gate restored", 600, 1), (restored.Settings.Prompt, restored.Settings.IntervalSeconds, restored.Runs));
        Assert.Equal(["gate waiting"], (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).Select(input => input.Text));
        Gate("gate interrupted").Release();
        await Idle(workspace.Id);
        Assert.Equal(["Add gated-interrupted", "first"], await Commits(workspace.Id));
        ActivityEntry resumed = Assert.Single(await Activity(workspace.Id), entry => entry.Title == "gate interrupted");
        Assert.Equal((ActivityOutcome.Done, "Add gated-interrupted"), (resumed.Outcome, resumed.Commit));
        Assert.Contains(resumed.Notes, note => note.Contains("The server restarted"));
        // What is queued waits for the restored loop to end.
        Assert.Equal(0, await SaidTimes(workspace.Id, "gate waiting"));
        Assert.NotNull(await Loop(workspace.Id));
        await connection.CancelLoop(workspace.Id, null, CancellationToken.None);
        await Sent(workspace.Id, "gate waiting");
        Gate("gate waiting").Release();
        await Idle(workspace.Id);
        Assert.Equal(1, await SaidTimes(workspace.Id, "gate restored"));
        await connection.CancelLoop(workspace.Id, null, CancellationToken.None);
    }

    [Fact]
    public async Task AnUpdatePausesTheWorkingAiAndAfterTheRestartTellsItToResumeAndCommitsOnceItEnds()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("updated");
        updater.Setup(x => x.Update(It.IsAny<CancellationToken>())).Returns(() => updatesOf.Pause());
        await connection.QueueInput(workspace.Id, new() { Text = "gate updated" }, null, CancellationToken.None);
        await Sent(workspace.Id, "gate updated");
        await connection.QueueInput(workspace.Id, new() { Text = "gate behind" }, null, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-updated.txt"), "updated\n");

        Task updating = connection.UpdateServer(CancellationToken.None);
        await Eventually(async () => (await Notes(workspace.Id, false)).Contains("Paused automatically for a server update."), "The pause");
        RemoteException refused = await Assert.ThrowsAsync<RemoteException>(() => connection.Prompt(workspace.Id, "more", CancellationToken.None));
        Assert.Equal("The server is updating.", refused.Message);
        Assert.False(updating.IsCompleted);
        Gate("gate updated").Release();
        await updating;
        Assert.Equal(["first"], await Commits(workspace.Id));
        Assert.Equal(0, await SaidTimes(workspace.Id, "gate behind"));

        await Restart();

        await Eventually(async () => (await Notes(workspace.Id, true)).Contains("Resumed automatically after the server update."), "The resume");
        await Eventually(() => Task.FromResult(AiGot("resume unfinished work").Length == 1), "The AI being told to resume");
        Assert.Equal(["gate updated"], (await Said(workspace.Id)).Where(text => text != "gate behind").ToList());
        Assert.Equal([ActivitySource.Resume, ActivitySource.Pause], (await Activity(workspace.Id)).Where(entry => entry.Source is ActivitySource.Pause or ActivitySource.Resume).Select(entry => entry.Source).ToList());
        await Sent(workspace.Id, "gate behind");
        Assert.Equal(["Add gated-updated", "first"], await Commits(workspace.Id));
        Assert.Equal(1, await SaidTimes(workspace.Id, "gate updated"));
        ActivityEntry resumed = Assert.Single(await Activity(workspace.Id), entry => entry.Title == "gate updated");
        Assert.Equal((ActivityOutcome.Done, "Add gated-updated"), (resumed.Outcome, resumed.Commit));
        Assert.Contains(resumed.Notes, note => note.EndsWith("Resumed after a server update.", StringComparison.Ordinal));
        Gate("gate behind").Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task APausedWorkspace_TellsTheAiToPauseHoldsTheQueueAndResumesBothWithNotesInPlaceOfInput()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("userpaused");
        await connection.QueueInput(workspace.Id, new() { Text = "gate paused" }, null, CancellationToken.None);
        await Sent(workspace.Id, "gate paused");
        await connection.QueueInput(workspace.Id, new() { Text = "gate behind" }, null, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-paused.txt"), "paused\n");

        await connection.PauseWorkspace(workspace.Id, CancellationToken.None);

        Assert.Equal(["Paused by you."], await Notes(workspace.Id, false, user: true));
        Assert.True((await connection.GetAgenda(workspace.Id, CancellationToken.None)).IsPaused);
        Gate("gate paused").Release();
        await Eventually(async () => await connection.GetWorkspaceState(workspace.Id, CancellationToken.None) == WorkspaceState.Ready, "The paused turn");
        await Eventually(() => Task.FromResult(AiGot("pause current work").Length == 1), "The AI being told to pause");
        await Task.Delay(1500);
        Assert.Equal(0, await SaidTimes(workspace.Id, "gate behind"));
        Assert.Equal(["first"], await Commits(workspace.Id));
        Assert.Equal(["gate paused"], await Said(workspace.Id));

        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);

        Assert.Equal(["Resumed by you."], await Notes(workspace.Id, true, user: true));
        await Eventually(() => Task.FromResult(AiGot("resume unfinished work").Length == 1), "The AI being told to resume");
        Assert.False((await connection.GetAgenda(workspace.Id, CancellationToken.None)).IsPaused);
        await Sent(workspace.Id, "gate behind");
        Assert.Equal(["gate paused", "gate behind"], await Said(workspace.Id));
        Assert.Equal(["Add gated-paused", "first"], await Commits(workspace.Id));
        Assert.Equal([ActivitySource.UserResume, ActivitySource.UserPause], (await Activity(workspace.Id)).Where(entry => entry.Source is ActivitySource.UserPause or ActivitySource.UserResume).Select(entry => entry.Source).ToList());
        Gate("gate behind").Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task APausedWorkspace_ResumedAfterARestartTellsTheAiToResumeAndDoesNotSendItsWorkAgain()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("pausedrestart");
        await connection.QueueInput(workspace.Id, new() { Text = "gate kept" }, null, CancellationToken.None);
        await Sent(workspace.Id, "gate kept");
        File.WriteAllText(Path.Combine(folder, "gated-kept.txt"), "kept\n");
        await connection.PauseWorkspace(workspace.Id, CancellationToken.None);
        Gate("gate kept").Release();
        await Eventually(async () => await connection.GetWorkspaceState(workspace.Id, CancellationToken.None) == WorkspaceState.Ready, "The paused turn");

        await Restart();
        await Task.Delay(400);
        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);

        await Eventually(async () => (await Commits(workspace.Id)).Count() == 2, "The commit");
        await Task.Delay(400);
        Assert.Single(AiGot("resume unfinished work"));
        Assert.Equal(["gate kept"], await Said(workspace.Id));
        Assert.Single(AiGot("gate kept"));
        Assert.Empty((await connection.GetAgenda(workspace.Id, CancellationToken.None)).Items);
        await Idle(workspace.Id);
    }

    // What the AI ran a prompt with.
    private (string? Model, string? Effort) Ran(string asked)
    {
        FakePrompt prompt = Runs().Last(prompt => prompt.Steered.Prepend(prompt.Text).Any(text => Asked(text) == asked));
        return (prompt.Model.Name, prompt.Effort.Level);
    }

    private async Task<(string?, string?)> Set(Guid id) => await connection.GetWorkspaceSettings(id, CancellationToken.None) is { } settings ? (settings.Model, settings.Effort) : default;

    [Fact]
    public async Task APausedPromptSentWithAChoiceOfItsOwn_GoesOnWithTheOneItIsResumedWithWhichTheWorkspaceKeeps()
    {
        (WorkspaceInfo workspace, _) = await Repository("resumedwith");
        await connection.SetWorkspaceSettings(workspace.Id, await connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None) with { Model = "opus", ModelVersion = null, Effort = "high" }, CancellationToken.None);
        string chosen = "gate chosen\nRun with model: haiku\nRun with effort: low";
        await connection.Prompt(workspace.Id, chosen, CancellationToken.None);
        await Eventually(() => Task.FromResult(AiGot(chosen).Length == 1), "The prompt");
        Assert.Equal(("haiku", "low"), Ran(chosen));
        Assert.Equal(("opus", "high"), await Set(workspace.Id));
        await connection.PauseWorkspace(workspace.Id, CancellationToken.None);

        await Assert.ThrowsAsync<RemoteException>(() => connection.ResumeAutomation(workspace.Id, new RunChoice { Model = "sonnet" }, CancellationToken.None));
        Gate(chosen).Release();
        await Eventually(async () => AiGot("pause current work").Length == 1 && await connection.GetWorkspaceState(workspace.Id, CancellationToken.None) == WorkspaceState.Ready, "The pause");
        Assert.Equal(("haiku", "low"), Ran("pause current work"));
        await Assert.ThrowsAsync<RemoteException>(() => connection.ResumeAutomation(workspace.Id, new RunChoice { Effort = "no such effort" }, CancellationToken.None));
        Assert.True((await connection.GetAgenda(workspace.Id, CancellationToken.None)).IsPaused);
        Assert.Equal(("opus", "high"), await Set(workspace.Id));

        await connection.ResumeAutomation(workspace.Id, new RunChoice { Model = "sonnet", Effort = "medium" }, CancellationToken.None);

        await Eventually(() => Task.FromResult(AiGot("resume unfinished work").Length == 1), "The resume");
        await Idle(workspace.Id);
        Assert.Equal(("sonnet", "medium"), Ran("resume unfinished work"));
        Assert.Equal(("sonnet", "medium"), await Set(workspace.Id));
        await connection.Prompt(workspace.Id, "afterwards", CancellationToken.None);
        await Eventually(() => Task.FromResult(AiGot("afterwards").Length == 1), "The next prompt");
        await Idle(workspace.Id);
        Assert.Equal(("sonnet", "medium"), Ran("afterwards"));
        Assert.Equal(("sonnet", "medium"), await Set(workspace.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedWorkSentWithAChoiceOfItsOwn_IsDoneAgainWithTheOneItIsResumedWithOrElseItsOwn(bool chosen)
    {
        (WorkspaceInfo workspace, _) = await Repository("retriedwith");
        await connection.SetWorkspaceSettings(workspace.Id, await connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None) with { Model = "opus", ModelVersion = null, Effort = "high" }, CancellationToken.None);
        outages = 1;
        string asked = "outage\nRun with model: haiku\nRun with effort: low";
        await connection.QueueInput(workspace.Id, new() { Text = asked }, null, CancellationToken.None);
        await Paused(workspace.Id, 1, asked);

        await connection.ResumeAutomation(workspace.Id, chosen ? new RunChoice { Model = "sonnet" } : null, CancellationToken.None);

        string again = chosen ? "outage" : asked;
        await Eventually(() => Task.FromResult(aiGot.Count(text => text.StartsWith("outage", StringComparison.Ordinal)) == 2), "The second attempt");
        await Idle(workspace.Id);
        Assert.Equal(chosen ? ("sonnet", "high") : ("haiku", "low"), Ran(again));
        Assert.Equal(chosen ? ("sonnet", "high") : ("opus", "high"), await Set(workspace.Id));
    }

    [Fact]
    public async Task ACommitThatTheServerStoppedDuringIsMadeAfterTheRestart()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("interrupted");
        await Pushable(workspace.Id);
        await connection.QueueInput(workspace.Id, new() { Text = "gate finished" }, null, CancellationToken.None);
        await Sent(workspace.Id, "gate finished");
        File.WriteAllText(Path.Combine(folder, "gated-finished.txt"), "finished\n");
        SemaphoreSlim writing = commitGate = new SemaphoreSlim(0);
        Gate("gate finished").Release();
        await Eventually(() => Task.FromResult(aiGot.Any(text => text.StartsWith("Write a git commit message", StringComparison.Ordinal))), "The request for a commit message");

        await Restart(ending: () =>
        {
            commitGate = null;
            writing.Release(10);
        });

        await Eventually(async () => (await Commits(workspace.Id))[0] == "Add gated-finished", "The commit after the restart");
        await Idle(workspace.Id);
        Assert.Equal(["gate finished"], await Said(workspace.Id));
        await Eventually(async () => (await Activity(workspace.Id)) is [{ Outcome: ActivityOutcome.Done, Commit: "Add gated-finished", Pushed: true, CommitError: null, NeedsAttention: false }], "The record of the commit");
        await connection.Prompt(workspace.Id, "anything left", CancellationToken.None);
        await Idle(workspace.Id);
        Assert.DoesNotContain("could not be committed", Assert.Single(AiGot("anything left")));
    }

    [Fact]
    public async Task AStoppedChat_StaysStoppedThroughARestartUntilItIsResumed()
    {
        (WorkspaceInfo workspace, _) = await Repository("stayed");
        await connection.Prompt(workspace.Id, "gate before", CancellationToken.None);
        await Working(workspace.Id);
        await connection.QueueInput(workspace.Id, new() { Text = "gate held back" }, null, CancellationToken.None);
        Task stopping = connection.StopWorkspace(workspace.Id, CancellationToken.None);
        await Halting(workspace.Id);
        Gate("gate before").Release();
        await stopping;
        await Idle(workspace.Id);

        await Restart("gate before");
        await Task.Delay(400);

        Assert.True((await connection.GetAgenda(workspace.Id, CancellationToken.None)).IsStopped);
        Assert.Equal(["gate before"], await Said(workspace.Id));
        await connection.ResumeAutomation(workspace.Id, null, CancellationToken.None);
        await Sent(workspace.Id, "gate held back");
        Gate("gate held back").Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task TheActivityAndTheAgenda_AreReadOverTheProtocolAndEveryChangeOfThemIsPushed()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("observed");
        await Pushable(workspace.Id);
        Assert.Equal((0, null, false), Summary(await connection.GetAgenda(workspace.Id, CancellationToken.None)));
        await connection.Prompt(workspace.Id, "gate observed", CancellationToken.None);
        await Working(workspace.Id);
        Guid planned = (await connection.QueueInput(workspace.Id, new() { Text = "gate planned\nand more" }, null, CancellationToken.None))[0].Id;

        Agenda agenda = await connection.GetAgenda(workspace.Id, CancellationToken.None);

        AgendaItem item = Assert.Single(agenda.Items);
        Assert.Equal((AgendaKind.Queued, planned, "gate planned", true, null), (item.Kind, item.Id, item.Title, item.AutoCommit, item.Waiting));
        Assert.Equal((false, true, "1 up next"), (agenda.IsStopped, agenda.IsPending, agenda.Status));
        await Received(items => items.Any(pushed => pushed.Kind == RemoteEventKind.AgendaChanged && pushed.WorkspaceId == workspace.Id && pushed.Agenda!.Items.Any(entry => entry.Id == planned)));
        await Received(items => items.Any(pushed => pushed.Kind == RemoteEventKind.ActivityChanged && pushed.ActivityEntry is { Title: "gate observed", Outcome: ActivityOutcome.Running }));
        ActivityEntry running = Assert.Single(await Activity(workspace.Id));
        Assert.Equal((ActivitySource.Send, ActivityOutcome.Running, null), (running.Source, running.Outcome, running.EndedAt));

        File.WriteAllText(Path.Combine(folder, "gated-observed.txt"), "observed\n");
        Gate("gate observed").Release();
        await Sent(workspace.Id, "gate planned\nand more");
        Gate("gate planned\nand more").Release();
        await Idle(workspace.Id);

        await Received(items => items.Any(pushed => pushed.Kind == RemoteEventKind.ActivityChanged && pushed.ActivityEntry is { Title: "gate observed", Outcome: ActivityOutcome.Done, Commit: "Add gated-observed" }));
        await Received(items => items.Last(pushed => pushed.Kind == RemoteEventKind.AgendaChanged).Agenda is { Items.Count: 0, Status: null });
        ActivityPage newest = await connection.GetActivity(workspace.Id, null, 1, CancellationToken.None);
        ActivityPage older = await connection.GetActivity(workspace.Id, newest.Older, 1, CancellationToken.None);
        Assert.Equal((ActivitySource.Queue, ActivityOutcome.Done, "gate planned"), (newest.Entries.Single().Source, newest.Entries.Single().Outcome, newest.Entries.Single().Title));
        ActivityEntry first = Assert.Single(older.Entries);
        Assert.Null(older.Older);
        Assert.Equal(("gate observed", "reply to gate observed", "Add gated-observed", true, null, false), (first.Title, first.Report, first.Commit, first.Pushed, first.CommitError, first.NeedsAttention));
        Assert.NotNull(first.EndedAt);

        // A push that fails is flagged, and the AI hears of it with its next turn.
        await connection.GitSetRemote(workspace.Id, "/nonexistent/app.git", CancellationToken.None);
        await connection.QueueInput(workspace.Id, new() { Text = "gate unpushed" }, null, CancellationToken.None);
        await Sent(workspace.Id, "gate unpushed");
        File.WriteAllText(Path.Combine(folder, "gated-unpushed.txt"), "unpushed\n");
        Gate("gate unpushed").Release();
        await Idle(workspace.Id);
        await Eventually(async () => (await Activity(workspace.Id))[0] is { Commit: "Add gated-unpushed", Pushed: false, CommitError: not null, NeedsAttention: true }, "The flagged push");
        await connection.Prompt(workspace.Id, "hello again", CancellationToken.None);
        await Idle(workspace.Id);
        Assert.Contains("could not be pushed", Assert.Single(AiGot("hello again")));
        await Assert.ThrowsAsync<RemoteException>(() => connection.GetActivity(Guid.NewGuid(), null, 10, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => connection.GetAgenda(Guid.NewGuid(), CancellationToken.None));
    }

    // Gives a workspace a remote its commits can be pushed to.
    private async Task Pushable(Guid id)
    {
        string remote = temp.Combine($"{id:N}.git");
        Git(temp.Path, "init", "--bare", "--quiet", remote);
        await connection.GitSetRemote(id, remote, CancellationToken.None);
    }

    private (int, string?, bool) Summary(Agenda agenda) => (agenda.Items.Count, agenda.Status, agenda.IsStopped);

    private async Task<AutoCommitState> AutoCommit(Guid id) => (await connection.GetHistory(id, null, null, null, CancellationToken.None)).AutoCommit;

    private async Task<IReadOnlyList<ActivityEntry>> Activity(Guid id) => (await connection.GetActivity(id, null, 100, CancellationToken.None)).Entries;

    // Every prompt the AI ran, once each however often its session was opened again.
    private IEnumerable<FakePrompt> Runs() => prompterOf.Sessions.SelectMany(session => session.Prompts).Distinct<FakePrompt>(ReferenceEqualityComparer.Instance);

    // What the AI got with the text, what joined work it did included.
    private string[] AiGot(string asked) => [.. aiGot.Concat(Runs().SelectMany(prompt => prompt.Steered)).Where(text => Asked(text) == asked)];

    private int Mark()
    {
        lock (received)
        {
            return received.Count;
        }
    }

    // The AI was still working on the gated prompt when the server went; what it does after that reaches nobody.
    private async Task Restart(string? underWay = null, Action? ending = null)
    {
        await Shut(ending);

        if (underWay is not null && gates.TryRemove(underWay, out SemaphoreSlim? old))
        {
            old.Release(10);
        }

        lock (received)
        {
            received.Clear();
        }

        stopping = new CancellationTokenSource();
        await Open();
    }

    private Task Halting(Guid id) => Eventually(() =>
    {
        lock (received)
        {
            return Task.FromResult(received.Any(item => item.Kind == RemoteEventKind.StateChanged && item.WorkspaceId == id && item.State == WorkspaceState.Stopping));
        }
    }, "The stop");

    private async Task<LoopInfo?> Loop(Guid id) => await connection.GetLoop(id, CancellationToken.None);

    private async Task<int> SaidTimes(Guid id, string said) => (await Said(id)).Count(text => text == said);

    // The notes of automatic pauses or resumes the chat shows, in place of input of the user.
    private async Task<string[]> Notes(Guid id, bool resumed, bool user = false) => [.. (await connection.GetHistory(id, null, 100, null, CancellationToken.None)).Messages.Where(message => user ? resumed ? message.IsResume : message.IsPause : resumed ? message.IsAutoResume : message.IsAutoPause).Select(message => message.Text)];

    // Waits until the AI got a prompt as often as asked, however the chat shows it, and its work is under way.
    private async Task Reached(Guid id, string text, int times)
    {
        await Eventually(() => Task.FromResult(AiGot(text).Length == times), $"'{text}' reaching the AI {times} times");
        await Working(id);
    }

    // Waits until a prompt was sent as often as asked and its work is under way.
    private async Task Sent(Guid id, string text, int times = 1)
    {
        await Eventually(async () => await SaidTimes(id, text) == times, $"Sending '{text}' {times} times");
        await Working(id);
    }

    [Fact]
    public async Task QueuedInputs_WaitForALoopToEndBeforeTheyRun()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("looped");
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate looped", Condition = LoopCondition.Runs, Runs = 2 }, CancellationToken.None);
        await Sent(workspace.Id, "gate looped");
        await Eventually(async () => (await Loop(workspace.Id))?.IsRunning == true, "The run counting as under way");
        // A run of the loop is not committed unless the loop says so, but the user may turn that on for the run under way.
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));
        await connection.SetAutoCommit(workspace.Id, true, CancellationToken.None);
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        await connection.QueueInput(workspace.Id, new() { Text = "gate first" }, null, CancellationToken.None);
        await connection.QueueInput(workspace.Id, new() { Text = "gate second" }, null, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-run.txt"), "run\n");
        await Task.Delay(200);
        Assert.Equal(["gate looped"], await Said(workspace.Id));

        Gate("gate looped").Release();

        await Sent(workspace.Id, "gate looped", 2);
        Assert.Equal(["Add gated-run", "first"], await Commits(workspace.Id));
        await Task.Delay(200);
        Assert.Equal(["gate looped", "gate looped"], await Said(workspace.Id));
        Gate("gate looped").Release();

        await Sent(workspace.Id, "gate first");
        Assert.Null(await Loop(workspace.Id));
        Assert.Equal(AutoCommitState.On, (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit);
        File.WriteAllText(Path.Combine(folder, "gated-first.txt"), "first\n");
        Gate("gate first").Release();
        await Sent(workspace.Id, "gate second");
        File.WriteAllText(Path.Combine(folder, "gated-second.txt"), "second\n");
        Gate("gate second").Release();
        await Idle(workspace.Id);
        Assert.Equal(["Add gated-second", "Add gated-first", "Add gated-run", "first"], await Commits(workspace.Id));

        // One queued between two runs waits as well, until the loop is cancelled.
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate resting", IntervalSeconds = 600 }, CancellationToken.None);
        await Sent(workspace.Id, "gate resting");
        Gate("gate resting").Release();
        await Eventually(async () => (await Loop(workspace.Id)) is { IsRunning: false }, "The end of the run");
        await Idle(workspace.Id);

        await connection.QueueInput(workspace.Id, new() { Text = "gate between" }, null, CancellationToken.None);
        await Task.Delay(200);
        Assert.Equal(0, await SaidTimes(workspace.Id, "gate between"));
        await connection.CancelLoop(workspace.Id, null, CancellationToken.None);

        await Sent(workspace.Id, "gate between");
        Gate("gate between").Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task ALoopStartedWhileQueuedInputsRunMakesItsFirstRunAheadOfThoseWaitingEvenWhenStartedDuringACommit()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("started");
        await connection.QueueInput(workspace.Id, new() { Text = "gate one" }, null, CancellationToken.None);
        await Sent(workspace.Id, "gate one");
        await connection.QueueInput(workspace.Id, new() { Text = "gate two" }, null, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-one.txt"), "one\n");
        commitGate = new SemaphoreSlim(0);
        Gate("gate one").Release();
        await Eventually(async () => (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit == AutoCommitState.Committing, "The commit");

        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate loop", Condition = LoopCondition.Runs, Runs = 1 }, CancellationToken.None);

        await Task.Delay(200);
        Assert.Equal(["gate one"], await Said(workspace.Id));
        commitGate.Release(10);
        await Sent(workspace.Id, "gate loop");
        await Task.Delay(200);
        Assert.Equal(["gate one", "gate loop"], await Said(workspace.Id));
        Gate("gate loop").Release();

        await Sent(workspace.Id, "gate two");
        Assert.Null(await Loop(workspace.Id));
        // Starting a loop leaves the queued work to be committed.
        Assert.Equal(AutoCommitState.On, (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit);
        File.WriteAllText(Path.Combine(folder, "gated-two.txt"), "two\n");
        Gate("gate two").Release();
        await Idle(workspace.Id);
        Assert.Equal(["Add gated-two", "Add gated-one", "first"], await Commits(workspace.Id));
    }

    [Fact]
    public async Task AttachedFiles_AreRemovedOnceTheUserGaveThemUpAndNothingNamesThem()
    {
        (WorkspaceInfo workspace, _) = await Repository("attached");
        async Task<string> Upload(string name) => await connection.UploadAttachment(workspace.Id, name, new byte[] { 1 }, CancellationToken.None);
        string With(string text, params string[] paths) => PromptPart.Attach(text, string.Join('\n', paths.Select(path => $"Attached file: {path}")));
        string dropped = await Upload("dropped.txt");
        string shared = await Upload("shared.txt");
        string said = await Upload("said.txt");
        string looped = await Upload("looped.txt");
        SavedInput first = Assert.Single(await connection.SaveInput(workspace.Id, new() { Text = With("first", dropped, shared, said, looped) }, null, CancellationToken.None));
        SavedInput second = (await connection.SaveInput(workspace.Id, new() { Text = With("second", shared) }, null, CancellationToken.None)).Single(input => input.Id != first.Id);
        await connection.Prompt(workspace.Id, With("look", said), CancellationToken.None);
        await Idle(workspace.Id);
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = With("gate filed", looped), IntervalSeconds = 600 }, CancellationToken.None);
        await Sent(workspace.Id, With("gate filed", looped));

        await connection.SaveInput(workspace.Id, new() { Text = "first" }, first.Id, CancellationToken.None);

        // The chat only shows the name of what was sent, so it keeps no file.
        Assert.Equal((false, true, false, true), (File.Exists(dropped), File.Exists(shared), File.Exists(said), File.Exists(looped)));
        await connection.DiscardSavedInput(workspace.Id, second.Id, CancellationToken.None);
        Assert.False(File.Exists(shared));
        await Assert.ThrowsAsync<RemoteException>(() => connection.Prompt(workspace.Id, With("again", said), CancellationToken.None));

        // A file the loop gives up stays while the run that sent it works.
        DateTimeOffset started = (await Loop(workspace.Id))!.StartedAt;
        string unsent = await Upload("unsent.txt");
        await connection.UpdateLoop(workspace.Id, new LoopSettings { Prompt = With("gate filed", looped, unsent), IntervalSeconds = 600 }, started, CancellationToken.None);
        await connection.UpdateLoop(workspace.Id, new LoopSettings { Prompt = "gate filed", IntervalSeconds = 600 }, started, CancellationToken.None);
        Assert.Equal((false, true), (File.Exists(unsent), File.Exists(looped)));

        await connection.CancelLoop(workspace.Id, null, CancellationToken.None);
        Gate(With("gate filed", looped)).Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task SavedInputs_KeepTheirOwnAutoCommitWhichQueuedAndSentWorkGoesBy()
    {
        (WorkspaceInfo workspace, string folder) = await Repository("choosing");
        SavedInput plain = Assert.Single(await connection.SaveInput(workspace.Id, new() { Text = "saved" }, null, CancellationToken.None));
        Assert.True(plain.AutoCommit);

        Assert.False(Assert.Single(await connection.SaveInput(workspace.Id, new() { Text = "saved", AutoCommit = false }, plain.Id, CancellationToken.None)).AutoCommit);
        Assert.Empty(await connection.DiscardSavedInput(workspace.Id, plain.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => connection.SaveInput(workspace.Id, new() { Text = "saved" }, plain.Id, CancellationToken.None));

        await connection.Prompt(workspace.Id, "gate current", CancellationToken.None);
        await Working(workspace.Id);
        await connection.QueueInput(workspace.Id, new() { Text = "gate quiet", AutoCommit = false }, null, CancellationToken.None);
        SavedInput later = (await connection.QueueInput(workspace.Id, new() { Text = "gate loud", AutoCommit = false }, null, CancellationToken.None))[1];
        await connection.QueueInput(workspace.Id, new() { Text = "gate loud" }, later.Id, CancellationToken.None);
        // The sent work under way is to be committed before the queued input that now is, as if it had been queued so.
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));
        Gate("gate current").Release();

        await Sent(workspace.Id, "gate quiet");
        Assert.Equal(AutoCommitState.Off, (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit);
        // A queued input kept uncommitted goes with the next one, whatever is queued behind it.
        SavedInput third = (await connection.QueueInput(workspace.Id, new() { Text = "gate thrid" }, null, CancellationToken.None))[1];
        SavedInput extra = (await connection.QueueInput(workspace.Id, new() { Text = "gate extra" }, null, CancellationToken.None))[2];
        // What is queued can be put in another order and reworded, and stays queued.
        Assert.Equal(["gate loud", "gate extra", "gate thrid"], (await connection.MoveQueuedInput(workspace.Id, extra.Id, -1, CancellationToken.None)).Select(input => input.Text).ToList());
        Assert.Equal(["gate loud", "gate thrid", "gate extra"], (await connection.MoveQueuedInput(workspace.Id, extra.Id, 1, CancellationToken.None)).Select(input => input.Text).ToList());
        Assert.Equal(["gate loud", "gate third", "gate extra"], (await connection.QueueInput(workspace.Id, new() { Text = "gate third" }, third.Id, CancellationToken.None)).Select(input => input.Text).ToList());
        await connection.DiscardSavedInput(workspace.Id, extra.Id, CancellationToken.None);
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));
        File.WriteAllText(Path.Combine(folder, "gated-quiet.txt"), "quiet\n");
        Gate("gate quiet").Release();
        await Sent(workspace.Id, "gate loud");
        Assert.Equal(["first"], await Commits(workspace.Id));
        Assert.Equal(AutoCommitState.On, (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).AutoCommit);
        File.WriteAllText(Path.Combine(folder, "gated-loud.txt"), "loud\n");
        Gate("gate loud").Release();
        await Sent(workspace.Id, "gate third");
        Assert.Equal(["Add gated-loud gated-quiet", "first"], await Commits(workspace.Id));
        Gate("gate third").Release();
        await Idle(workspace.Id);

        await connection.Prompt(workspace.Id, "gate sent", CancellationToken.None);

        await Working(workspace.Id);
        Assert.Equal(AutoCommitState.Off, await AutoCommit(workspace.Id));
        await connection.SetAutoCommit(workspace.Id, true, CancellationToken.None);
        File.WriteAllText(Path.Combine(folder, "gated-sent.txt"), "sent\n");
        Gate("gate sent").Release();
        await Idle(workspace.Id);
        Assert.Equal("Add gated-sent", (await Commits(workspace.Id))[0]);
    }

    [Fact]
    public async Task Git_AllActionsRunOnTheServerThroughProtocolMessages()
    {
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Tester");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "tester@example.com");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", "Tester");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", "tester@example.com");
        FolderListing app = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, "gitapp", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None);

        Assert.False((await connection.GetGitStatus(workspace.Id, CancellationToken.None)).IsRepo);
        await connection.GitSetRemote(workspace.Id, "/nonexistent/app.git", CancellationToken.None);
        File.WriteAllText(Path.Combine(app.Path, "a.txt"), "one\ntwo\n");
        GitStatus fresh = await connection.GetGitStatus(workspace.Id, CancellationToken.None);
        Assert.True(fresh.IsRepo);
        Assert.True(fresh.HasChanges);
        Assert.Equal("/nonexistent/app.git", fresh.Remote);
        Assert.Equal([("a.txt", GitChangeStatus.Added)], (await connection.GetGitChanges(workspace.Id, CancellationToken.None)).Select(change => (change.Path, change.Status)));

        await connection.GitCommit(workspace.Id, "first", CancellationToken.None);
        File.WriteAllText(Path.Combine(app.Path, "a.txt"), "one\nTWO\n");
        Assert.Equal(GitChangeStatus.Modified, Assert.Single(await connection.GetGitChanges(workspace.Id, CancellationToken.None)).Status);
        GitDiff diff = await connection.GetGitDiff(workspace.Id, "a.txt", null, CancellationToken.None);
        Assert.Equal([GitDiffKind.Unchanged, GitDiffKind.Removed, GitDiffKind.Added], diff.Lines.Select(line => line.Kind));

        await connection.GitReset(workspace.Id, CancellationToken.None);
        Assert.False((await connection.GetGitStatus(workspace.Id, CancellationToken.None)).HasChanges);
        await connection.GitCreateBranch(workspace.Id, "feature", CancellationToken.None);
        await connection.GitCreateTag(workspace.Id, "v1", CancellationToken.None);
        GitStatus tagged = await connection.GetGitStatus(workspace.Id, CancellationToken.None);
        Assert.Equal(("feature", "v1", "first"), (tagged.Branch, tagged.Tag, tagged.Message));

        GitHistory history = await connection.GetGitHistory(workspace.Id, 0, 10, CancellationToken.None);
        GitCommit commit = Assert.Single(history.Commits);
        Assert.Contains(commit.Refs, item => item.Name == "v1" && item.Kind == GitRefKind.Tag);
        Assert.Equal([("a.txt", GitChangeStatus.Added)], (await connection.GetGitCommitChanges(workspace.Id, commit.Hash, CancellationToken.None)).Select(change => (change.Path, change.Status)));
        Assert.Equal(GitDiffKind.Added, Assert.Single((await connection.GetGitDiff(workspace.Id, "a.txt", commit.Hash, CancellationToken.None)).Lines, line => line.Text == "two").Kind);
        await Assert.ThrowsAsync<RemoteException>(() => connection.GetGitDiff(workspace.Id, "../x", null, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => connection.GitCreateBranch(workspace.Id, "feature", CancellationToken.None));
    }

    [Fact]
    public async Task CloneWorkspace_ClonesOnTheServerAndCreatesTheWorkspace()
    {
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Tester");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "tester@example.com");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", "Tester");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", "tester@example.com");
        FolderListing source = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, "origin", CancellationToken.None);
        WorkspaceInfo original = await connection.CreateWorkspace(source.Path, null, null, null, CancellationToken.None);
        await connection.GitSetRemote(original.Id, "/nonexistent/app.git", CancellationToken.None);
        File.WriteAllText(Path.Combine(source.Path, "a.txt"), "hello");
        await connection.GitCommit(original.Id, "first", CancellationToken.None);
        FolderListing parent = await connection.CreateFolder(temp.Path, "clones", CancellationToken.None);

        WorkspaceInfo cloned = await connection.CloneWorkspace(source.Path, parent.Path, "copy", null, null, null, CancellationToken.None);

        Assert.Equal("copy", cloned.Name);
        Assert.Equal("hello", (await connection.ReadFile(cloned.Id, "a.txt", CancellationToken.None)).Text);

        // An image crosses the connection whole, as large as it may be, and only again once it changes.
        byte[] picture = new byte[20 * 1024 * 1024];
        TestImages.Png(5, 5).CopyTo(picture, 0);
        Random.Shared.NextBytes(picture.AsSpan(1024));
        File.WriteAllBytes(Path.Combine(cloned.Folder, "large.png"), picture);
        FileContent read = await connection.ReadFile(cloned.Id, "large.png", CancellationToken.None);
        Assert.Equal(picture, read.Image!.Data!.Value.ToArray());
        FileContent again = await connection.ReadFileAgain(cloned.Id, "large.png", read.Image.Version, CancellationToken.None);
        Assert.Equal((read.Image.Version, false), (again.Image!.Version, again.Image.Data.HasValue));
        Assert.Equal("first", (await connection.GetGitStatus(cloned.Id, CancellationToken.None)).Message);
        await Assert.ThrowsAsync<RemoteException>(() => connection.CloneWorkspace(source.Path, parent.Path, "copy", null, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task SavedInputs_AreSharedByEveryClientOfTheServerAndTakenByOnlyOne()
    {
        FolderListing app = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, "saved", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None);
        await using IServerConnection other = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(settings, CancellationToken.None);
        List<RemoteEvent> seen = [];
        other.EventReceived += remoteEvent =>
        {
            lock (seen)
            {
                seen.Add(remoteEvent);
            }
        };

        await connection.SaveInput(workspace.Id, new() { Text = "first" }, null, CancellationToken.None);
        IReadOnlyList<SavedInput> saved = await connection.SaveInput(workspace.Id, new() { Text = "second\nline" }, null, CancellationToken.None);

        Assert.Equal(["second\nline", "first"], saved.Select(input => input.Text).ToList());
        Assert.Equal(["second\nline", "first"], (await other.GetSavedInputs(workspace.Id, CancellationToken.None)).Select(input => input.Text).ToList());
        await other.DiscardSavedInput(workspace.Id, saved[0].Id, CancellationToken.None);
        await Assert.ThrowsAsync<RemoteException>(() => connection.SaveInput(workspace.Id, new() { Text = "too late" }, saved[0].Id, CancellationToken.None));
        Assert.Equal(["first"], (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).Select(input => input.Text).ToList());
        await Assert.ThrowsAsync<RemoteException>(() => connection.SaveInput(workspace.Id, new() { Text = "  " }, null, CancellationToken.None));

        for (int attempt = 0; attempt < 100; attempt++)
        {
            lock (seen)
            {
                if (seen.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.SavedInputsChanged) >= 3)
                {
                    break;
                }
            }

            await Task.Delay(20);
        }

        lock (seen)
        {
            Assert.Equal(["second\nline,first", "first"], seen.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.SavedInputsChanged).Skip(1).Select(remoteEvent => string.Join(',', remoteEvent.SavedInputs!.Select(input => input.Text))).ToList());
        }

        await connection.DeleteWorkspace(workspace.Id, true, CancellationToken.None);
    }

    [Fact]
    public async Task TranscribeSavedInput_AddsAnEntryThatConvertsInTheBackgroundForEveryClientAndBehavesLikeAnyOtherAfterwards()
    {
        FolderListing app = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, "voice", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None);
        List<IReadOnlyList<SavedInput>> seen = [];
        connection.EventReceived += remoteEvent =>
        {
            if (remoteEvent.Kind == RemoteEventKind.SavedInputsChanged && remoteEvent.SavedInputs is { } inputs)
            {
                lock (seen)
                {
                    seen.Add(inputs);
                }
            }
        };

        IReadOnlyList<SavedInput> started = await connection.TranscribeSavedInput(workspace.Id, new byte[] { 1, 2, 3 }, CancellationToken.None);

        Assert.True(started.Single().IsConverting || started.Single().Text == "said 3");

        SavedInput? done = null;

        for (int attempt = 0; attempt < 200 && done is null; attempt++)
        {
            done = (await connection.GetSavedInputs(workspace.Id, CancellationToken.None)).FirstOrDefault(input => input.IsReady);
            await Task.Delay(25);
        }

        Assert.Equal("said 3", done?.Text);
        Assert.Equal(started.Single().Id, done!.Id);
        Assert.DoesNotContain(await connection.DiscardSavedInput(workspace.Id, done.Id, CancellationToken.None), input => input.Id == done.Id);
        lock (seen)
        {
            Assert.Contains(seen, inputs => inputs.Any(input => input.Id == done.Id && input.IsReady));
        }
    }

    [Fact]
    public async Task DiscardSavedInput_RemovesAnEntryWithoutTakingItAndCarriesTheRefusalOfAnEmptyRecording()
    {
        FolderListing app = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, "discard", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None);
        IReadOnlyList<SavedInput> saved = await connection.SaveInput(workspace.Id, new() { Text = "keep me" }, null, CancellationToken.None);

        IReadOnlyList<SavedInput> left = await connection.DiscardSavedInput(workspace.Id, saved[0].Id, CancellationToken.None);

        Assert.Empty(left);
        Assert.Empty(await connection.DiscardSavedInput(workspace.Id, saved[0].Id, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => connection.TranscribeSavedInput(workspace.Id, ReadOnlyMemory<byte>.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task UpdateServer_RunsTheUpdateOfTheServerOrCarriesItsRefusal()
    {
        await connection.UpdateServer(CancellationToken.None);

        updater.Verify(x => x.Update(It.IsAny<CancellationToken>()), Times.Once);

        updater.Setup(x => x.Update(It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The server is up to date at 1.2.3."));

        RemoteException refusal = await Assert.ThrowsAsync<RemoteException>(() => connection.UpdateServer(CancellationToken.None));
        Assert.Equal("The server is up to date at 1.2.3.", refusal.Message);
    }

    [Fact]
    public void ServerVersion_IsTheOneTheServerSaysInItsHandshake() => Assert.Equal("1.2.3", connection.ServerVersion);

    [Fact]
    public async Task SavedPrompts_AWorkspaceOffersTheGlobalOnesItDidNotTurnOffAndItsOwnAsEitherSettingsChange()
    {
        FolderListing app = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, "prompts", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None);
        async Task<string[]> Offered() => [.. (await connection.GetSavedPrompts(workspace.Id, CancellationToken.None)).Select(prompt => $"{prompt.Name}:{prompt.Prompt}")];

        Assert.Equal(["Review:review workspace and fix any problems or inconsistencies", "Expand:expand upon content in workspace in areas that make sense"], await Offered());

        WorkspaceSettings first = await connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);
        WorkspaceSettings own = await connection.SetWorkspaceSettings(workspace.Id, first with { SavedPrompts = [new SavedPrompt { Id = Guid.Empty, Name = "Mine", Prompt = " my prompt " }], DisabledPrompts = [SavedPrompt.DefaultExpand.Id] }, CancellationToken.None);

        Assert.Equal(["Review:review workspace and fix any problems or inconsistencies", "Mine:my prompt"], await Offered());
        Assert.NotEqual(Guid.Empty, Assert.Single(own.SavedPrompts).Id);
        Assert.Equal([SavedPrompt.DefaultExpand.Id], own.DisabledPrompts);
        Assert.Equal(2, own.GlobalSavedPrompts.Count);

        AiEnvironment environment = await connection.GetAiEnvironment(CancellationToken.None);
        await connection.SetAiEnvironment(environment with { SavedPrompts = [SavedPrompt.DefaultExpand, new SavedPrompt { Id = Guid.Empty, Name = "Ship", Prompt = "ship it" }] }, CancellationToken.None);

        // A new global prompt is offered at once, a deleted one is gone, and what was turned off stays off.
        Assert.Equal(["Ship:ship it", "Mine:my prompt"], await Offered());
        await Assert.ThrowsAsync<RemoteException>(() => connection.SetWorkspaceSettings(workspace.Id, own with { SavedPrompts = [new SavedPrompt { Id = Guid.Empty, Name = "Empty", Prompt = string.Empty }] }, CancellationToken.None));
        Assert.Equal(["Ship:ship it", "Mine:my prompt"], await Offered());
    }

    [Fact]
    public async Task WrongKeyIsRejected()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(settings with { AccessKey = "wrong" }, CancellationToken.None));
    }

    [Fact]
    public async Task WorkspaceLifecycle_CreateBrowseRenameDelete()
    {
        FolderListing parent = await connection.CreateFolder((await connection.ListFolders(temp.Path, CancellationToken.None)).Path, "projects", CancellationToken.None);
        FolderListing app = await connection.CreateFolder(parent.Path, "app", CancellationToken.None);

        WorkspaceInfo workspace = await connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None);
        Assert.Equal("app", workspace.Name);
        Assert.Equal([workspace], (await connection.ListWorkspaces(CancellationToken.None)).Workspaces);
        await Assert.ThrowsAsync<RemoteException>(() => connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None));

        File.WriteAllText(Path.Combine(app.Path, "notes.txt"), "remember");
        WorkspaceFiles files = await connection.ListFiles(workspace.Id, string.Empty, false, CancellationToken.None);
        Assert.Equal("notes.txt", Assert.Single(files.Entries).Path);
        Assert.Equal("remember", (await connection.ReadFile(workspace.Id, "notes.txt", CancellationToken.None)).Text);
        await Assert.ThrowsAsync<RemoteException>(() => connection.ListFiles(workspace.Id, "..", false, CancellationToken.None));

        WorkspaceInfo renamed = await connection.RenameWorkspace(workspace.Id, "app2", CancellationToken.None);
        Assert.Equal("app2", renamed.Name);
        Assert.True(File.Exists(Path.Combine(parent.Path, "app2", "notes.txt")));
        Assert.Equal(renamed, Assert.Single((await connection.ListWorkspaces(CancellationToken.None)).Workspaces));

        await connection.DeleteWorkspace(workspace.Id, false, CancellationToken.None);
        Assert.Empty((await connection.ListWorkspaces(CancellationToken.None)).Workspaces);
        Assert.True(Directory.Exists(renamed.Folder));
        Assert.Empty(await prompterOf.List(CancellationToken.None));

        WorkspaceInfo again = await connection.CreateWorkspace(renamed.Folder, null, null, null, CancellationToken.None);
        await connection.DeleteWorkspace(again.Id, true, CancellationToken.None);
        Assert.False(Directory.Exists(renamed.Folder));
    }

    [Fact]
    public async Task Prompt_StreamsTheConversationAsEventsAndResumesItsAiSessionAfterTheSessionWasClosed()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "work", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        await connection.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Received(events => events.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 2 && Latest(events).Kind == RemoteEventKind.WorkingChanged);
        await connection.SetWorkspaceSettings(workspace.Id, new WorkspaceSettings { Model = "haiku", Effort = "low" }, CancellationToken.None);
        await connection.Prompt(workspace.Id, "again", CancellationToken.None);
        List<RemoteEvent> events = await Received(events => events.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 4 && Latest(events).Kind == RemoteEventKind.WorkingChanged);

        Assert.Equal(["hello", "reply to hello", "again", "reply to again"], events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded).Select(remoteEvent => remoteEvent.Message?.Text));
        ChatHistory history = await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None);
        Assert.Equal(["hello", "reply to hello", "again", "reply to again"], history.Messages.Select(message => message.Text));
        Assert.False(history.Working);
    }

    [Fact]
    public async Task WorkThatIsOverCountsAsFinishedForEveryClientUntilOneOpensTheWorkspace()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "done", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        await connection.Prompt(workspace.Id, "gate finishing", CancellationToken.None);
        Assert.Empty((await connection.ListWorkspaces(CancellationToken.None)).Finished);
        Gate("gate finishing").Release();
        List<RemoteEvent> events = await Received(items => items.Any(item => item.Kind == RemoteEventKind.FinishedChanged && item.Time is not null));

        Assert.Equal(workspace.Id, events.Single(item => item.Kind == RemoteEventKind.FinishedChanged).WorkspaceId);
        FinishedWorkspace done = Assert.Single((await connection.ListWorkspaces(CancellationToken.None)).Finished);
        Assert.Equal((workspace.Id, events.Single(item => item.Kind == RemoteEventKind.FinishedChanged).Time), (done.WorkspaceId, (DateTimeOffset?)done.At));

        await connection.MarkOpened(workspace.Id, CancellationToken.None);

        await Received(items => items.Any(item => item.Kind == RemoteEventKind.FinishedChanged && item.Time is null));
        Assert.Empty((await connection.ListWorkspaces(CancellationToken.None)).Finished);
    }

    [Fact]
    public async Task Prompt_SentWhileTheAiWorksJoinsTheWork()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "slow", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        // The work goes on until the test lets it end, however long the steps in between take.
        await connection.Prompt(workspace.Id, "gate long", CancellationToken.None);
        await Received(events => events.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.WorkingChanged && remoteEvent.Working == true));
        Assert.True((await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).Working);
        await connection.Prompt(workspace.Id, "short", CancellationToken.None);
        Gate("gate long").Release();
        List<RemoteEvent> events = await Received(events => events.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 3 && Latest(events).Working == false);

        Assert.Equal(["gate long", "short", "reply to gate long"], events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded).Select(remoteEvent => remoteEvent.Message?.Text));
        Assert.Equal([true, false], events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.WorkingChanged).Select(remoteEvent => remoteEvent.Working == true));
        Assert.Equal(["short"], Assert.Single(Runs()).Steered);
    }

    [Fact]
    public async Task AUsageWindowAtTheMaximumPausesTheAiWhileItWorksAndEveryoneSeesItUntilTheWindowIsBelowItAndTheAiIsToldToResume()
    {
        UsageStatus Status(double percent) => new() { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "5 hours", PercentUsed = percent, WindowMinutes = 300 }] };
        usageOf.Setup(x => x.Get(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(50));
        usageOf.Setup(x => x.Refresh(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(97));
        FolderListing folder = await connection.CreateFolder(temp.Path, "limited", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        // The work goes on until the AI was told to pause, however late a busy machine reads the usage.
        await connection.Prompt(workspace.Id, "gate long", CancellationToken.None);
        usageOf.Setup(x => x.Get(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(97));
        List<RemoteEvent> paused = await Received(events => events.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.LimitPauseChanged && remoteEvent.LimitPause is not null));

        LimitPause pause = paused.First(remoteEvent => remoteEvent.Kind == RemoteEventKind.LimitPauseChanged).LimitPause!;
        Assert.Equal(("5 hours", 97d, 95d), (pause.Window, pause.PercentUsed, pause.MaxPercent));
        Assert.Equal(pause.Window, (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).LimitPause?.Window);

        await Received(items => items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded && remoteEvent.Message?.Text == "pause current work"));
        Gate("gate long").Release();

        usageOf.Setup(x => x.Get(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(40));
        usageOf.Setup(x => x.Refresh(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(40));
        List<RemoteEvent> events = await Received(items => items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.LimitPauseChanged && remoteEvent.LimitPause is null) && items.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded && remoteEvent.Message?.Role == MessageRole.Assistant) >= 2);

        string[] said = [.. events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded && remoteEvent.Message?.Role == MessageRole.User).Select(remoteEvent => remoteEvent.Message!.Text)];
        Assert.Equal(["gate long", "pause current work", "resume unfinished work"], said);
        Assert.Null((await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).LimitPause);
    }

    [Fact]
    public async Task WorkToBeCommittedThatTheUsageLimitPaused_IsCommittedOnceResumedAlsoWhenTheAiSaidItCouldNotFinish()
    {
        UsageStatus Status(double percent) => new() { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "5 hours", PercentUsed = percent, WindowMinutes = 300 }] };
        void Use(double percent)
        {
            usageOf.Setup(x => x.Get(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(percent));
            usageOf.Setup(x => x.Refresh(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(percent));
        }

        Use(50);
        (WorkspaceInfo workspace, string folder) = await Repository("quota");
        await connection.QueueInput(workspace.Id, new() { Text = "gate quota" }, null, CancellationToken.None);
        await Sent(workspace.Id, "gate quota");
        File.WriteAllText(Path.Combine(folder, "gated-quota.txt"), "quota\n");

        Use(97);
        await Eventually(async () => (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).LimitPause is not null && await SaidTimes(workspace.Id, "pause current work") == 1, "The pause");
        followUpsOf.Unfinished(workspace.Id, "Paused at the user's request.");
        Gate("gate quota").Release();
        await Eventually(async () => (await Activity(workspace.Id)) is [{ Outcome: ActivityOutcome.Waiting, NeedsAttention: false }], "The paused work");
        Assert.Equal(["first"], await Commits(workspace.Id));
        Assert.Equal(AutoCommitState.On, await AutoCommit(workspace.Id));

        Use(40);

        await Eventually(async () => (await Commits(workspace.Id))[0] == "Add gated-quota", "The commit of the resumed work");
        await Idle(workspace.Id);
        Assert.Equal(1, await SaidTimes(workspace.Id, "resume unfinished work"));
    }

    [Fact]
    public async Task WhatIsQueuedOrLoopedWhileTheUsageLimitPausesAWorkspaceRunsOnceItResumed()
    {
        UsageStatus Status(double percent) => new() { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "5 hours", PercentUsed = percent, WindowMinutes = 300 }] };
        void Use(double percent)
        {
            usageOf.Setup(x => x.Get(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(percent));
            usageOf.Setup(x => x.Refresh(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(percent));
        }

        Use(50);
        (WorkspaceInfo workspace, string folder) = await Repository("quota");
        await connection.Prompt(workspace.Id, "gate quota", CancellationToken.None);
        await Sent(workspace.Id, "gate quota");

        Use(97);
        await Eventually(async () => (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).LimitPause is not null && await SaidTimes(workspace.Id, "pause current work") == 1, "The pause");
        Gate("gate quota").Release();
        await Eventually(async () => await connection.GetWorkspaceState(workspace.Id, CancellationToken.None) == WorkspaceState.Ready, "The paused turn");
        await connection.QueueInput(workspace.Id, new() { Text = "gate queued" }, null, CancellationToken.None);
        await connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "gate looped", Condition = LoopCondition.UntilWindow, Window = "5 hours", Percent = 80 }, CancellationToken.None);
        await Task.Delay(1500);
        Assert.Equal((0, 0, 0), (await SaidTimes(workspace.Id, "gate queued"), await SaidTimes(workspace.Id, "gate looped"), await SaidTimes(workspace.Id, "resume unfinished work")));

        Use(40);

        await Sent(workspace.Id, "resume unfinished work");
        await Sent(workspace.Id, "gate looped");
        Assert.Equal(0, await SaidTimes(workspace.Id, "gate queued"));
        await connection.CancelLoop(workspace.Id, null, CancellationToken.None);
        Gate("gate looped").Release();
        await Sent(workspace.Id, "gate queued");
        Gate("gate queued").Release();
        await Idle(workspace.Id);
    }

    [Fact]
    public async Task APromptOverTheMaximumIsRefusedUntilTheUserConfirmsAndThenTheWorkspaceIgnoresTheMaximumForThatWork()
    {
        UsageStatus Status(double percent) => new() { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "5 hours", PercentUsed = percent, WindowMinutes = 300 }] };
        usageOf.Setup(x => x.Get(It.IsAny<UsageSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(97));
        FolderListing folder = await connection.CreateFolder(temp.Path, "confirmed", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        RemoteException refused = await Assert.ThrowsAsync<RemoteException>(() => connection.Prompt(workspace.Id, "long", CancellationToken.None));

        Assert.Equal(("5 hours", 97d, 95d), (refused.OverLimit?.Window, refused.OverLimit?.PercentUsed, refused.OverLimit?.MaxPercent));
        lock (received)
        {
            Assert.DoesNotContain(received, remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded);
        }

        await connection.PromptOverLimit(workspace.Id, "long", CancellationToken.None);
        List<RemoteEvent> events = await Received(items => items.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 2 && Latest(items).Working == false);

        Assert.Equal(["long", "reply to long"], events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded).Select(remoteEvent => remoteEvent.Message?.Text));
        Assert.DoesNotContain(events, remoteEvent => remoteEvent.Kind == RemoteEventKind.LimitPauseChanged);

        await connection.CancelLimitPause(workspace.Id, CancellationToken.None);
        await Assert.ThrowsAsync<RemoteException>(() => connection.Prompt(workspace.Id, "again", CancellationToken.None));
    }

    [Fact]
    public async Task ContinueLimitPause_OverTheWireRefusesAWorkspaceThatIsNotPaused()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "unpaused", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        RemoteException refused = await Assert.ThrowsAsync<RemoteException>(() => connection.ContinueLimitPause(workspace.Id, CancellationToken.None));

        Assert.Equal("The workspace is not paused at the usage limit.", refused.Message);
    }

    [Fact]
    public async Task RunScript_GivesAScriptTheDisplayOfAClientOnTheSameMachineAndNothingElseOfItsEnvironment()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "scripted", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "a.cs"), "// not run by the fake");
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        Dictionary<string, string> client = new() { ["DISPLAY"] = ":7", ["WAYLAND_DISPLAY"] = "wayland-9", ["AUTO_REMOTE_PROBE"] = "leaked" };
        await using IServerConnection graphical = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>(), name => client.GetValueOrDefault(name)).Connect(settings, CancellationToken.None);

        await graphical.RunScript(workspace.Id, "a.cs", CancellationToken.None);
        List<RemoteEvent> events = await Received(items => items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.ScriptOutput && remoteEvent.Text!.Contains("display=", StringComparison.Ordinal)));

        Assert.Equal("display=:7 wayland=wayland-9 other=", string.Concat(events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.ScriptOutput).Select(remoteEvent => remoteEvent.Text)).Trim());
    }

    [Fact]
    public async Task GetResources_ShowsWhatTheProcessesOfARunningScriptTakeUnderItsWorkspace()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        FolderListing folder = await connection.CreateFolder(temp.Path, "measured", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "slow.cs"), "// not run by the fake");
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        await connection.RunScript(workspace.Id, "slow.cs", CancellationToken.None);
        ResourceReport report = await connection.GetResources(CancellationToken.None);

        for (int attempt = 0; attempt < 100 && report.Workspaces.FirstOrDefault(item => item.Id == workspace.Id)?.Total.Processes is not 3; attempt++)
        {
            await Task.Delay(100);
            report = await connection.GetResources(CancellationToken.None);
        }

        await connection.StopScript(workspace.Id, "slow.cs", CancellationToken.None);

        Assert.True(report.Supported);
        Assert.True(report.Machine!.TotalMemory > report.Machine.AvailableMemory);
        Assert.True(report.Server.Memory > 0);
        WorkspaceResources measured = report.Workspaces.Single(item => item.Id == workspace.Id);
        Assert.True(measured.IsWorking);
        // The script, what it started and the shell that keeps them apart from the server.
        Assert.Equal(("measured", 3), (measured.Name, measured.Total.Processes));
        Assert.True(measured.Total.Memory > 0);
        Assert.Contains(measured.Total.Heaviest, process => process.Command.StartsWith("sleep 30", StringComparison.Ordinal));
        Assert.Equal("Main", Assert.Single(measured.Sessions).Name);
    }

    [Fact]
    public async Task RunScript_WhileTheAiWorksRunsBesideItAndNeverChangesTheStateOfTheWorkspace()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "beside", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "a.cs"), "// not run by the fake");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "b.cs"), "// not run by the fake");
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        // The AI works until both scripts are done, however long they take.
        await connection.Prompt(workspace.Id, "gate beside", CancellationToken.None);
        await Received(events => events.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.WorkingChanged && remoteEvent.Working == true));
        await connection.RunScript(workspace.Id, "a.cs", CancellationToken.None);
        await connection.RunScript(workspace.Id, "b.cs", CancellationToken.None);
        WorkspaceState during = await connection.GetWorkspaceState(workspace.Id, CancellationToken.None);
        await Received(items => items.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.ScriptChanged && remoteEvent.Script?.State == ScriptState.Succeeded) == 2);
        Gate("gate beside").Release();
        List<RemoteEvent> events = await Received(items => items.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 2 && items.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.ScriptChanged && remoteEvent.Script?.State == ScriptState.Succeeded) == 2 && Latest(items).Working == false);

        Assert.Equal(WorkspaceState.Working, during);
        Assert.DoesNotContain(events, remoteEvent => remoteEvent.Kind == RemoteEventKind.StateChanged && remoteEvent.State is not (WorkspaceState.Ready or WorkspaceState.Working));
        Assert.Equal(WorkspaceState.Ready, await connection.GetWorkspaceState(workspace.Id, CancellationToken.None));
    }

    [Fact]
    public async Task AFailureOfTheAi_IsRecordedWithItsTimeForItsWorkspaceOnlyAndShownToNoOther()
    {
        FolderListing folderOne = await connection.CreateFolder(temp.Path, "failing", CancellationToken.None);
        FolderListing folderTwo = await connection.CreateFolder(temp.Path, "unrelated", CancellationToken.None);
        WorkspaceInfo failing = await connection.CreateWorkspace(folderOne.Path, null, null, null, CancellationToken.None);
        WorkspaceInfo unrelated = await connection.CreateWorkspace(folderTwo.Path, null, null, null, CancellationToken.None);
        DateTimeOffset before = DateTimeOffset.UtcNow;

        await connection.Prompt(failing.Id, "fail now", CancellationToken.None);
        List<RemoteEvent> events = await Received(items => items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.ErrorsChanged));
        await connection.Prompt(unrelated.Id, "hello", CancellationToken.None);
        events = await Received(items => items.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded && remoteEvent.WorkspaceId == unrelated.Id) == 2);

        IReadOnlyList<ErrorEntry> recorded = await connection.GetErrors(failing.Id, CancellationToken.None);
        IReadOnlyList<ErrorEntry> none = await connection.GetErrors(unrelated.Id, CancellationToken.None);

        ErrorEntry entry = Assert.Single(recorded);
        Assert.Equal("boom: fail now", entry.Message);
        Assert.InRange(entry.Time, before - TimeSpan.FromSeconds(1), DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1));
        Assert.Empty(none);
        Assert.Equal(entry.Time, events.First(remoteEvent => remoteEvent.Kind == RemoteEventKind.Failed).Time);
        Assert.All(events.Where(remoteEvent => remoteEvent.Kind is RemoteEventKind.Failed or RemoteEventKind.ErrorsChanged), remoteEvent => Assert.Equal(failing.Id, remoteEvent.WorkspaceId));
        Assert.Equal(recorded, events.Single(remoteEvent => remoteEvent.Kind == RemoteEventKind.ErrorsChanged).Errors);
        Assert.True(File.Exists(Path.Combine(temp.Combine("data"), "errors", $"{failing.Id:N}.json")));
        Assert.False(File.Exists(Path.Combine(temp.Combine("data"), "errors", $"{unrelated.Id:N}.json")));

        await connection.DeleteWorkspace(failing.Id, false, CancellationToken.None);

        Assert.False(File.Exists(Path.Combine(temp.Combine("data"), "errors", $"{failing.Id:N}.json")));
    }

    [Fact]
    public async Task TheWorkOfTheAi_IsKeptAlwaysShownInTheHistoryOnlyWhenTheWorkspaceShowsItAndChangesForEveryClientAtOnce()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "working", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        await using IServerConnection other = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(settings, CancellationToken.None);
        TaskCompletionSource changed = new();
        other.EventReceived += remoteEvent =>
        {
            if (remoteEvent.Kind == RemoteEventKind.ShowWorkChanged && remoteEvent.WorkspaceId == workspace.Id)
            {
                changed.TrySetResult();
            }
        };

        await connection.Prompt(workspace.Id, "work please", CancellationToken.None);
        await Received(events => events.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 4 && Latest(events).Working == false);
        ChatHistory hidden = await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None);

        await connection.SetShowWork(workspace.Id, true, CancellationToken.None);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        ChatHistory shown = await other.GetHistory(workspace.Id, null, null, null, CancellationToken.None);

        Assert.False(hidden.ShowWork);
        Assert.Equal(["work please", "reply to work please"], hidden.Messages.Select(message => message.Text));
        Assert.True(shown.ShowWork);
        Assert.Equal(["work please", "Run ls", "→ a.txt", "reply to work please"], shown.Messages.Select(message => message.Text));
        Assert.Equal([false, true, true, false], shown.Messages.Select(message => message.IsWork));
        Assert.Contains(workspace.Id, (await connection.ListWorkspaces(CancellationToken.None)).Workspaces.Where(item => item.ShowWork).Select(item => item.Id));

        await connection.SetShowWork(workspace.Id, false, CancellationToken.None);

        Assert.Equal(["work please", "reply to work please"], (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).Messages.Select(message => message.Text));
    }

    [Fact]
    public async Task TheAnswerOfTheAi_IsStreamedOnlyWhileTheWorkspaceShowsTheWorkAndEndsAsTheFinishedMessage()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "streaming", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        await connection.Prompt(workspace.Id, "stream quietly", CancellationToken.None);
        List<RemoteEvent> quiet = await Received(items => items.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 2 && Latest(items).Working == false);

        Assert.DoesNotContain(quiet, remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageDelta);

        await connection.SetShowWork(workspace.Id, true, CancellationToken.None);
        await Received(items => items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.ShowWorkChanged));
        int before;

        lock (received)
        {
            before = received.Count;
        }

        await connection.Prompt(workspace.Id, "stream aloud", CancellationToken.None);
        List<RemoteEvent> loud = await Received(items => items.Skip(before).Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == 2 && Latest(items).Working == false);
        List<RemoteEvent> events = [.. loud.Skip(before)];
        string[] pieces = [.. events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageDelta).Select(remoteEvent => remoteEvent.Text!)];
        int final = events.FindIndex(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded && remoteEvent.Message!.Role == MessageRole.Assistant);

        Assert.True(pieces.Length >= 2);
        Assert.StartsWith(string.Concat(pieces), "The answer is streamed.", StringComparison.Ordinal);
        Assert.DoesNotContain(events.Skip(final + 1), remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageDelta);
        Assert.Equal("The answer is streamed.", events[final].Message!.Text);
        Assert.Equal(["stream quietly", "The answer is streamed.", "stream aloud", "The answer is streamed."], (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).Messages.Select(message => message.Text));
    }

    [Fact]
    public async Task History_IsReadInChunksFromTheNewestBackToTheBeginning()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "chunks", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        for (int index = 0; index < 3; index++)
        {
            await connection.Prompt(workspace.Id, $"q{index}", CancellationToken.None);
            await Received(events => events.Count(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded) == (index + 1) * 2 && Latest(events).Working == false);
        }

        ChatHistory newest = await connection.GetHistory(workspace.Id, null, 4, null, CancellationToken.None);
        ChatHistory older = await connection.GetHistory(workspace.Id, newest.Older, 4, null, CancellationToken.None);

        Assert.NotNull(newest.Older);
        Assert.Equal(["q1", "reply to q1", "q2", "reply to q2"], newest.Messages.Select(message => message.Text));
        Assert.Null(older.Older);
        Assert.Equal(["q0", "reply to q0"], older.Messages.Select(message => message.Text));
    }

    [Fact]
    public async Task WatchWorkspace_PushesEventsForChangesAnywhereInTheFolderWhoeverMakesThem()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "watched", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        Directory.CreateDirectory(Path.Combine(folder.Path, "src", "deep"));
        Directory.CreateDirectory(Path.Combine(folder.Path, ".git", "refs", "heads"));
        await connection.WatchWorkspace(workspace.Id, CancellationToken.None);

        await File.WriteAllTextAsync(Path.Combine(folder.Path, "src", "deep", "new.txt"), "x");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "top.txt"), "x");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, ".git", "refs", "heads", "main"), "abc");

        List<RemoteEvent> events = await Received(items => items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.FilesChanged && remoteEvent.Path == "src/deep") && items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.FilesChanged && remoteEvent.Path == string.Empty) && items.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.GitChanged));
        Assert.All(events.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.FilesChanged), remoteEvent => Assert.Equal(workspace.Id, remoteEvent.WorkspaceId));
        Assert.DoesNotContain(events, remoteEvent => remoteEvent.Kind == RemoteEventKind.FilesChanged && remoteEvent.Path!.StartsWith(".git", StringComparison.Ordinal));
        await Assert.ThrowsAsync<RemoteException>(() => connection.WatchWorkspace(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task WatchWorkspace_GoesQuietAgainWhenClientsReadTheGitStatusInResponseToEveryEvent()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "quiet", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "a.txt"), "one");
        Git(folder.Path, "init", "-b", "main");
        Git(folder.Path, "add", "-A");
        Git(folder.Path, "-c", "user.email=t@example.com", "-c", "user.name=T", "commit", "-m", "base");
        await connection.WatchWorkspace(workspace.Id, CancellationToken.None);
        connection.EventReceived += remoteEvent =>
        {
            if (remoteEvent.Kind is RemoteEventKind.FilesChanged or RemoteEventKind.GitChanged)
            {
                _ = connection.GetGitStatus(workspace.Id, CancellationToken.None);
                _ = connection.GetGitChanges(workspace.Id, CancellationToken.None);
            }
        };

        await File.WriteAllTextAsync(Path.Combine(folder.Path, "a.txt"), "two");
        await Received(events => events.Any(remoteEvent => remoteEvent.Kind == RemoteEventKind.FilesChanged));
        await Task.Delay(1500);
        int settled;

        lock (received)
        {
            settled = received.Count(remoteEvent => remoteEvent.Kind is RemoteEventKind.FilesChanged or RemoteEventKind.GitChanged);
        }

        await Task.Delay(1500);

        lock (received)
        {
            Assert.Equal(settled, received.Count(remoteEvent => remoteEvent.Kind is RemoteEventKind.FilesChanged or RemoteEventKind.GitChanged));
        }
    }

    private void Git(string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public async Task Groups_OrganizeWorkspacesAndSettingsPersist()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "organized", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        WorkspaceGroup group = await connection.CreateGroup("Clients", null, CancellationToken.None);

        await connection.MoveWorkspace(workspace.Id, group.Id, CancellationToken.None);
        await connection.SetWorkspaceSettings(workspace.Id, new WorkspaceSettings { Model = "opus", Effort = "low" }, CancellationToken.None);
        WorkspaceCatalog catalog = await connection.ListWorkspaces(CancellationToken.None);

        Assert.Equal("Clients", Assert.Single(catalog.Groups).Name);
        WorkspaceInfo listed = Assert.Single(catalog.Workspaces);
        Assert.Equal(group.Id, listed.GroupId);
        WorkspaceSettings settings = await connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);
        Assert.Equal(("opus", "low"), (settings.Model, settings.Effort));

        WorkspaceGroup nested = await connection.CreateGroup("Acme", group.Id, CancellationToken.None);
        WorkspaceGroup other = await connection.CreateGroup("Archive", null, CancellationToken.None);
        Assert.Equal(other.Id, (await connection.MoveGroup(group.Id, other.Id, CancellationToken.None)).ParentId);
        Assert.Equal(group.Id, (await connection.ListWorkspaces(CancellationToken.None)).Groups.Single(listedGroup => listedGroup.Id == nested.Id).ParentId);

        WorkspaceGroup extra = await connection.CreateGroup("Extra", null, CancellationToken.None);
        await connection.ShiftGroup(extra.Id, -1, CancellationToken.None);
        Assert.Equal([extra.Id, other.Id], (await connection.ListWorkspaces(CancellationToken.None)).Groups.Where(listedGroup => listedGroup.ParentId is null).Select(listedGroup => listedGroup.Id));

        await connection.DeleteGroup(group.Id, CancellationToken.None);
        catalog = await connection.ListWorkspaces(CancellationToken.None);
        Assert.Equal(other.Id, Assert.Single(catalog.Workspaces).GroupId);
        Assert.Equal(other.Id, catalog.Groups.Single(listedGroup => listedGroup.Id == nested.Id).ParentId);
    }

    [Fact]
    public async Task Environment_IsKeptByTheServerAndNeverGivesKeysBack()
    {
        AiEnvironment first = await connection.GetAiEnvironment(CancellationToken.None);
        Assert.Equal((AiService.ClaudeCode, "claude", false), (first.DefaultService, first.ClaudeCommand, first.HasCodexApiKey));

        AiEnvironment saved = await connection.SetAiEnvironment(first with { DefaultService = AiService.Codex, CodexApiKey = "sk-secret", CodexCommand = "/opt/codex" }, CancellationToken.None);
        AiEnvironment again = await connection.GetAiEnvironment(CancellationToken.None);

        Assert.Equal((AiService.Codex, "/opt/codex", true, null), (saved.DefaultService, saved.CodexCommand, saved.HasCodexApiKey, saved.CodexApiKey));
        Assert.Equal(saved with { SavedPrompts = again.SavedPrompts, Accounts = again.Accounts }, again);
        Assert.Equal(saved.SavedPrompts, again.SavedPrompts);
        await Assert.ThrowsAsync<RemoteException>(() => connection.SetAiEnvironment(first with { ClaudeCommand = " " }, CancellationToken.None));
    }

    [Fact]
    public async Task CreateWorkspace_LocksTheProviderAndUsesTheKeyGivenForItsSession()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "keyed", CancellationToken.None);
        await connection.SetAiEnvironment((await connection.GetAiEnvironment(CancellationToken.None)) with { DefaultService = AiService.Codex }, CancellationToken.None);

        WorkspaceInfo defaulted = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        FolderListing other = await connection.CreateFolder(temp.Path, "claude", CancellationToken.None);
        WorkspaceInfo keyed = await connection.CreateWorkspace(other.Path, AiService.ClaudeCode, "sk-one", null, CancellationToken.None);
        WorkspaceSettings settings = await connection.GetWorkspaceSettings(keyed.Id, CancellationToken.None);

        Assert.Equal(AiService.Codex, defaulted.Service);
        Assert.Equal(AiService.ClaudeCode, keyed.Service);
        Assert.Equal(AiService.ClaudeCode, settings.Service);
        Assert.Equal("sk-one", Assert.IsType<ClaudeSetup>(prompterOf.Created.Single(setup => setup.WorkspacePath == other.Path)).ApiKey);
    }

    [Fact]
    public async Task WorkspaceSettings_CoverEverythingTheSessionIsConfiguredWith()
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "settings", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        WorkspaceSettings saved = await connection.SetWorkspaceSettings(workspace.Id, new WorkspaceSettings { Model = "opus", ModelVersion = "5.5", Effort = "medium", IsSandboxed = true, IsWebAllowed = false, IsImageGenerationAllowed = false, Instructions = "be brief" }, CancellationToken.None);
        WorkspaceSettings read = await connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);

        Assert.Equal(("opus", "5.5", "medium", true, false, "be brief"), (read.Model, read.ModelVersion, read.Effort, read.IsSandboxed, read.IsWebAllowed, read.Instructions));
        Assert.Equal((false, false), (prompterOf.Sessions.Last().Configuration.IsShellAllowed, prompterOf.Sessions.Last().Configuration.IsSystemAccessAllowed));
        Assert.True(Assert.Single((await connection.ListWorkspaces(CancellationToken.None)).Workspaces).IsSandboxed);

        await connection.SetWorkspaceSettings(workspace.Id, read with { IsSandboxed = false }, CancellationToken.None);

        Assert.False((await connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None)).IsSandboxed);
        Assert.Equal((true, true), (prompterOf.Sessions.Last().Configuration.IsShellAllowed, prompterOf.Sessions.Last().Configuration.IsSystemAccessAllowed));
        Assert.Equal((saved.Model, saved.ModelVersion), (read.Model, read.ModelVersion));
        Assert.Equal("Claude Code", read.Descriptors["Provider"]);
    }

    [Fact]
    public async Task MoveWorkspaceToFolder_PointsTheWorkspaceAndItsSessionAtTheFolderEvenWhenTheOldOneIsGone()
    {
        FolderListing source = await connection.CreateFolder(temp.Path, "from", CancellationToken.None);
        FolderListing target = await connection.CreateFolder(temp.Path, "to", CancellationToken.None);
        FolderListing app = await connection.CreateFolder(source.Path, "app", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(app.Path, "notes.txt"), "keep");
        WorkspaceInfo workspace = await connection.CreateWorkspace(app.Path, null, null, null, CancellationToken.None);
        string movedApp = Path.Combine(target.Path, "app2");
        Directory.Move(app.Path, movedApp);

        WorkspaceInfo moved = await connection.MoveWorkspaceToFolder(workspace.Id, movedApp, CancellationToken.None);

        Assert.Equal((workspace.Id, workspace.SessionId, movedApp), (moved.Id, moved.SessionId, moved.Folder));
        Assert.Equal("keep", (await connection.ReadFile(workspace.Id, "notes.txt", CancellationToken.None)).Text);
        Assert.Equal(moved, Assert.Single((await connection.ListWorkspaces(CancellationToken.None)).Workspaces));
        Assert.Equal(movedApp, prompterOf.Sessions.Single().WorkspacePath);
        await Assert.ThrowsAsync<RemoteException>(() => connection.MoveWorkspaceToFolder(workspace.Id, Path.Combine(temp.Path, "missing"), CancellationToken.None));
        FolderListing other = await connection.CreateFolder(temp.Path, "other", CancellationToken.None);
        await connection.CreateWorkspace(other.Path, null, null, null, CancellationToken.None);
        await Assert.ThrowsAsync<RemoteException>(() => connection.MoveWorkspaceToFolder(workspace.Id, other.Path, CancellationToken.None));
    }

    [Fact]
    public async Task NewWorkspaceDefaults_AreKeptByTheServerOverTheWireAndStartTheSessionsOfNewWorkspaces()
    {
        AiEnvironment first = await connection.GetAiEnvironment(CancellationToken.None);
        Assert.Equal(new WorkspaceDefaults(), first.NewWorkspaces);
        Assert.Equal((false, false, true, string.Empty), (first.NewWorkspaces.IsSandboxed, first.NewWorkspaces.IsImageGenerationAllowed, first.NewWorkspaces.IsWebAllowed, first.NewWorkspaces.Instructions));

        AiEnvironment saved = await connection.SetAiEnvironment(first with { NewWorkspaces = new WorkspaceDefaults { ClaudeRun = new RunChoice { Model = "opus", Effort = "low" }, IsSandboxed = true, IsWebAllowed = true, IsImageGenerationAllowed = false, Instructions = string.Empty } }, CancellationToken.None);
        FolderListing folder = await connection.CreateFolder(temp.Path, "defaults", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);
        WorkspaceSettings settings = await connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);

        Assert.Equal(string.Empty, saved.NewWorkspaces.Instructions);
        AiEnvironment again = await connection.GetAiEnvironment(CancellationToken.None);
        Assert.Equal(saved with { SavedPrompts = again.SavedPrompts, Accounts = again.Accounts }, again);
        Assert.Equal(saved.SavedPrompts, again.SavedPrompts);
        Assert.Equal(("opus", "low", true, true, false), (settings.Model, settings.Effort, settings.IsSandboxed, settings.IsWebAllowed, settings.IsImageGenerationAllowed));
        Assert.Equal((false, false), (prompterOf.Sessions.Last().Configuration.IsShellAllowed, prompterOf.Sessions.Last().Configuration.IsSystemAccessAllowed));
        Assert.True(string.IsNullOrEmpty(settings.Instructions));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkThatWaitsForTheLocalAi_ShowsItsPlaceToEveryClientUntilItBeginsOrIsStopped(bool stopped)
    {
        FolderListing folder = await connection.CreateFolder(temp.Path, "waiting", CancellationToken.None);
        WorkspaceInfo workspace = await connection.CreateWorkspace(folder.Path, null, null, null, CancellationToken.None);

        await connection.Prompt(workspace.Id, "line up", CancellationToken.None);
        List<RemoteEvent> waiting = await Received(events => events.Any(item => item.Kind == RemoteEventKind.QueueChanged));

        Assert.Equal((workspace.Id, 3), (waiting.Single(item => item.Kind == RemoteEventKind.QueueChanged).WorkspaceId, waiting.Single(item => item.Kind == RemoteEventKind.QueueChanged).Queue?.Position));
        Assert.Equal(WorkspaceState.Working, await connection.GetWorkspaceState(workspace.Id, CancellationToken.None));
        Task stopping = stopped ? connection.StopWorkspace(workspace.Id, CancellationToken.None) : Task.CompletedTask;

        if (stopped)
        {
            await Halting(workspace.Id);
        }

        Gate("line up").Release();
        await stopping;
        await Idle(workspace.Id);

        List<RemoteEvent> after = await Received(events => events.Count(item => item.Kind == RemoteEventKind.QueueChanged) == 2);
        Assert.Null(after.Last(item => item.Kind == RemoteEventKind.QueueChanged).Queue);
        Assert.Equal(stopped ? [] : ["reply to line up"], (await connection.GetHistory(workspace.Id, null, null, null, CancellationToken.None)).Messages.Where(message => message is { Role: MessageRole.Assistant, IsNotice: false }).Select(message => message.Text));
    }
}
