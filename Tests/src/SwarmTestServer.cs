namespace Markwardt.AutoRemote.Tests;

/// <summary>
/// A whole server with a fake AI, listening on a free port over TLS, with a client connected as its user, so two of them can pair and delegate to each other.
/// </summary>
internal sealed class SwarmTestServer : IAsyncDisposable
{
    private CancellationTokenSource stopping = new();

    private Task running = Task.CompletedTask;

    private Isolation? isolation;

    private PromptService prompts = null!;

    private PrompterHost host = null!;

    private Func<System.Threading.Tasks.Task> flush = null!;

    public required string Data { get; init; }

    public FakePrompter Prompter { get; private set; } = null!;

    public IServerConnection Connection { get; private set; } = null!;

    public WorkQueue Queue { get; private set; } = null!;

    public WorkspaceSnapshots Snapshots { get; private set; } = null!;

    public SwarmCoordinator Coordinator { get; private set; } = null!;

    public IFollowUps FollowUps { get; private set; } = null!;

    public AgentCommits Agents { get; private set; } = null!;

    public int Port { get; private set; }

    /// <summary>
    /// Gets the prompts the AI got, with the folder of the session that got each.
    /// </summary>
    public List<(string Folder, string Text)> Asked { get; } = [];

    /// <summary>
    /// Gets or sets what the AI does with a prompt: it gets the session and the prompt and answers with its events.
    /// </summary>
    public Func<FakePromptSession, FakePrompt, IEnumerable<PromptEvent>> Ai { get; set; } = (_, _) => [new PromptMessageEvent { Text = "ok" }];

    /// <summary>
    /// Gets or sets a value indicating whether the AI of new sessions never finishes by itself.
    /// </summary>
    public bool Hangs { get; set; }

    /// <summary>
    /// Gets the command scripts are run with, or <see langword="null" /> for the real one.
    /// </summary>
    public string? DotnetCommand { get; init; }

    /// <summary>
    /// Gets the Incus command that makes the server offer isolated workspaces, or <see langword="null" /> for a server without them.
    /// </summary>
    public string? IncusCommand { get; init; }

    public bool GuestsNeedNoMachine { get; init; }

    public static async Task<SwarmTestServer> Start(string root, string name, string? dotnetCommand = null, string? incusCommand = null, bool guestsNeedNoMachine = false)
    {
        SwarmTestServer server = new() { Data = Path.Combine(root, name), DotnetCommand = dotnetCommand, IncusCommand = incusCommand, GuestsNeedNoMachine = guestsNeedNoMachine };
        await server.Open(name);
        return server;
    }

    /// <summary>
    /// Stops the server and starts it again over the same data, with the AI conversations it had.
    /// </summary>
    public async Task Restart(string name)
    {
        await Stop();
        stopping = new CancellationTokenSource();
        await Open(name);
    }

    public async Task<SwarmStatus> Status() => await Connection.GetSwarm(CancellationToken.None);

    public async Task<SwarmPeer> Peer() => Assert.Single((await Status()).Peers);

    public async Task<SwarmTaskInfo> Found(Func<SwarmTaskInfo, bool> condition)
    {
        SwarmTaskInfo? found = null;
        await Until(async () => (found = (await Status()).Tasks.FirstOrDefault(condition)) is not null, async () => string.Join("; ", (await Status()).Tasks.Select(task => $"{task.Title} {task.State} {task.Error}")));
        return found!;
    }

    public static async Task Until(Func<Task<bool>> condition, Func<Task<string>>? describe = null, [CallerLineNumber] int line = 0)
    {
        for (int attempt = 0; attempt < 600; attempt++)
        {
            if (await condition())
            {
                return;
            }

            await System.Threading.Tasks.Task.Delay(25);
        }

        Assert.Fail($"The condition of line {line} did not come true. {(describe is null ? string.Empty : await describe())}");
    }

    public async ValueTask DisposeAsync() => await Stop();

    private async Task Stop()
    {
        await Connection.DisposeAsync();
        await stopping.CancelAsync();
        await running;
        await prompts.Close();
        // As the server itself does when it stops.
        await flush();
        await host.DisposeAsync();
        isolation?.Dispose();
        await System.Threading.Tasks.Task.Delay(100);
        stopping.Dispose();
    }

    private async Task Open(string name)
    {
        ServerConfig config = new() { Port = 0, Key = "secret", DataFolder = Data, GuestKeysWithoutIsolation = GuestsNeedNoMachine };
        Directory.CreateDirectory(Data);

        if (IncusCommand is not null)
        {
            config = config with { IncusCommand = IncusCommand };
        }

        if (DotnetCommand is not null)
        {
            config = config with { DotnetCommand = DotnetCommand };
        }

        Prompter ??= new FakePrompter
        {
            OnCreate = session =>
            {
                if (Hangs)
                {
                    session.Hang();
                }

                session.ReplyWith(prompt =>
                {
                    // A session loaded again is a new object, and a fork answers as its origin would, so the one it runs on is found by the prompt.
                    FakePromptSession current = Prompter!.Sessions.LastOrDefault(other => other.Prompts.Any(asked => ReferenceEquals(asked, prompt))) ?? Prompter.Sessions.Last(other => other.Id == session.Id);

                    lock (Asked)
                    {
                        Asked.Add((current.WorkspacePath ?? string.Empty, prompt.Text));
                    }

                    return Ai(current, prompt);
                });
            }
        };
        WorkspaceManager? known = null;
        GuestKeys guestKeys = new(TimeProvider.System);
        GitService? folderGit = null;
        SenderNames names = new(
            id => guestKeys.IsShared(known!.GetSide(id)?.ParentId ?? id),
            id => known!.GetOwner(id) ?? host.Get().Owner,
            async (id, cancel) => (await folderGit!.Run((await known!.Get(id, cancel)).Folder, ["config", "user.name"], cancel)).Output.Trim());
        IEventHub events = new NamedEventHub(new EventHub(), names);
        Mock<IOllamaService> ollama = new();
        CommandRunner runner = new();
        isolation = IncusCommand is null ? null : new Isolation(settings => new Incus(runner, new IsolationLimits { Cpus = 1, Memory = "2GiB", Disk = "10GiB" }, settings.IncusCommand), runner, Mock.Of<ILog>());
        host = new PrompterHost(_ => Prompter, null, null, ollama.Object, isolation);
        FolderBrowser folders = new();
        WorkspaceStore store = new();
        CommitScope commitScope = new(folder => known!.OwnerAt(folder) ?? host.Get().Owner);
        GitService git = new(isolation, commitScope);
        folderGit = git;
        WorkspaceActivity activity = new(events);
        WorkspaceSnapshots snapshots = new(git);
        Snapshots = snapshots;
        WorkspaceManager workspaces = new(store, folders, events, host);
        known = workspaces;
        SenderScope senders = new();
        Agents = new AgentCommits(git);
        CommitCredits credits = new(workspaces, git, events, commitScope, () => host.Get().Owner, Agents);
        UsageService usage = new(host);
        ISessionTools? delegation = null;
        IFollowUps? followUps = null;
        ISideIntegrations? integrations = null;
        ISwarmBringIns? bringIns = null;
        ShellCommandLog shellCommands = new();
        prompts = new PromptService(workspaces, store, host, events, activity, snapshots, null, () => delegation, shellCommands, () => followUps, null, senders, names);
        SpeechService speech = new(Mock.Of<IWhisperEngine>());
        SavedInputs savedInputs = new(store, workspaces, events, speech, senders);
        Queue = new WorkQueue(workspaces, prompts, host, activity, savedInputs, events, () => followUps, senders);
        WorkspaceVersioning versioning = new(git, prompts, events, activity, Queue, null, commitScope);
        ScriptRunner scripts = new(events, isolation);
        WindowGuard guard = new(workspaces, prompts, usage, host, events);
        WorkspaceLoops loops = new(workspaces, prompts, activity, usage, events, TimeSpan.FromMilliseconds(20), null, guard, Queue, id => integrations?.IsDelivering(id) == true || bringIns?.IsDelivering(id) == true, () => followUps, null, credits, senders);
        SwarmBook book = new(events, new ISwarmIdentity.Factory());
        SwarmCourier courier = new(book, new SwarmSealer());
        SwarmRepository repository = new(git) { AllowLocalRemotes = true };
        SwarmWorker worker = new(book, courier, repository, workspaces, prompts, Queue, store, host, events, (_, _) => System.Threading.Tasks.Task.FromResult<IReadOnlyList<string>>([]));
        Coordinator = new SwarmCoordinator(book, courier, repository, workspaces);
        WorkspaceWatcher watcher = new(events, Mock.Of<ILog>());
        delegation = new CombinedSessionTools([new DelegationTools(book, Coordinator, worker, workspaces), new SideSessionTools(() => integrations!, worker.IsDelegated), new OutcomeTools(() => followUps!, worker.Unfinished)]);
        SideSessionRepository sideRepository = new(git);
        SideSessions sideSessions = new(workspaces, sideRepository, store, prompts, Queue, loops, scripts, guard, snapshots, watcher, events, Mock.Of<ILog>(), () => followUps, credits, senders);
        ActivityLog journal = new(events, Mock.Of<ILog>());
        bringIns = new SwarmBringIns(book, Coordinator, repository, workspaces, prompts, Queue, activity, guard, snapshots, events, Mock.Of<ILog>(), sideSessions, () => followUps, journal, id => integrations!.Reopen(id)) { RetryDelay = TimeSpan.FromMilliseconds(100), Interval = TimeSpan.FromMilliseconds(40), Patience = TimeSpan.FromSeconds(5) };
        SwarmExchange exchange = new(book, courier, worker, Coordinator);
        SwarmDialer dialer = new(new IMessageChannel.Factory());
        SwarmLink link = new(book, courier, exchange, dialer, Mock.Of<ILog>()) { BusyInterval = TimeSpan.FromMilliseconds(40), QuietInterval = TimeSpan.FromMilliseconds(80) };
        SwarmService swarm = new(book, courier, worker, Coordinator, bringIns, new SwarmDrive(book, exchange), link, dialer, workspaces, store, Mock.Of<ILog>());
        integrations = new SideIntegrations(workspaces, sideSessions, sideRepository, prompts, Queue, activity, loops, scripts, guard, snapshots, events, Mock.Of<ILog>(), swarm, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100), () => followUps, journal, bringIns.Finish, null, credits, senders);
        AutomationStore automation = new(Mock.Of<ILog>());
        followUps = new FollowUps(workspaces, savedInputs, prompts, Queue, activity, versioning, git, loops, guard, events, journal, automation, new FailureKinds(), swarm.IsAwaited, id => integrations.IsDelivering(id) || bringIns.IsDelivering(id) || swarm.IsDelegated(id), TimeSpan.FromMilliseconds(30), integrations.Reopen, swarm.IsDelegated, null, credits, senders);
        FollowUps = followUps;
        AgendaService agenda = new(workspaces, followUps, savedInputs, loops, Queue, guard, activity, events, id => [.. integrations.Pending(id), .. bringIns.Pending(id)], TimeSpan.FromMilliseconds(50));
        FinishedWork finishedWork = new(workspaces, agenda, activity, loops, guard, events, Mock.Of<ILog>(), TimeSpan.FromMilliseconds(30));
        flush = async () =>
        {
            await automation.Flush();
            await journal.Flush();
            await finishedWork.Flush();
        };
        GuestPermissions guestPermissions = new(id => workspaces.GetSide(id)?.ParentId);
        ChangeBoard board = new(workspaces, prompts, savedInputs, activity, agenda, guestKeys, events, TimeProvider.System);
        RequestHandler handler = new(workspaces, folders, new WorkspaceFileBrowser(), git, versioning, savedInputs, new ErrorHistory(store, workspaces, events), guard, prompts, new DiagramService(), scripts, usage, activity, new WorkspaceControl(activity, prompts, versioning, snapshots), speech, host, loops, watcher, Mock.Of<IServerUpdater>(), Mock.Of<ILog>(), Queue, swarm, sideSessions, integrations, sideRepository, Mock.Of<IResourceMonitor>(), followUps, journal, agenda, finishedWork, null, guestKeys, guestPermissions, isolation, null, new Changes(workspaces, sideSessions, sideRepository, git, versioning, activity, events, swarm.Forget, isolation, credits, board.Merged), credits, senders, Agents, names, new RequestRecords(journal, workspaces, activity, loops), null, null, null, board);
        await handler.Open(config, stopping.Token);
        ConnectionServer server = new(new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"), guestKeys, workspaces, null, board), new IMessageChannel.Factory(), new WebSocketUpgrade(new WebPage(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"))), new CertificateProvider(), handler, events, Mock.Of<ILog>(), null, link, guestKeys, guestPermissions, board);
        TaskCompletionSource<int> listening = new();
        server.Listening += listening.SetResult;
        running = server.Run(config, stopping.Token);
        Port = await listening.Task;
        Connection = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = "127.0.0.1", Port = Port, AccessKey = "secret" }, CancellationToken.None);
        AiEnvironment environment = await Connection.GetAiEnvironment(CancellationToken.None);
        await Connection.SetAiEnvironment(environment with { LocalModels = new CapabilityNames { Fast = "small", Balanced = "medium", Strong = "large", Max = "huge" } }, CancellationToken.None);
        await Connection.SetSwarm((await Status()).Server with { Name = name }, CancellationToken.None);
    }
}
