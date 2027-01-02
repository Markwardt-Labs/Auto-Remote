namespace Markwardt.AutoRemote.Tests;

/// <summary>
/// A whole server with a fake AI, listening on a free port over TLS, with a client connected as its user.
/// </summary>
internal sealed class TestServer : IAsyncDisposable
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

    public PromptService Prompts => prompts;

    public PrompterHost Host => host;

    public WorkspaceSnapshots Snapshots { get; private set; } = null!;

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

    public static async Task<TestServer> Start(string root, string name, string? dotnetCommand = null, string? incusCommand = null)
    {
        TestServer server = new() { Data = Path.Combine(root, name), DotnetCommand = dotnetCommand, IncusCommand = incusCommand };
        await server.Open();
        return server;
    }

    /// <summary>
    /// Stops the server and starts it again over the same data, with the AI conversations it had.
    /// </summary>
    /// <param name="between">What is done to the data while the server is stopped.</param>
    public async Task Restart(Action? between = null)
    {
        await Stop();
        between?.Invoke();
        stopping = new CancellationTokenSource();
        await Open();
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

    public async ValueTask DisposeAsync()
    {
        await Stop();
        // A restart keeps it, as it holds the conversations.
        await host.DisposeAsync();
    }

    private FakePrompter Opened(PromptEnvironment environment)
    {
        Prompter.Reconfigure(environment);
        return Prompter;
    }

    private async Task Stop()
    {
        await Connection.DisposeAsync();
        await stopping.CancelAsync();
        await running;
        await prompts.Close();
        // As the server itself does when it stops.
        await flush();
        isolation?.Dispose();
        await System.Threading.Tasks.Task.Delay(100);
        stopping.Dispose();
    }

    private async Task Open()
    {
        ServerConfig config = new() { Port = 0, Key = "secret", DataFolder = Data };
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
        EventHub events = new();
        CommandRunner runner = new();
        isolation = IncusCommand is null ? null : new Isolation(settings => new Incus(runner, new IsolationLimits { Cpus = 1, Memory = "2GiB", Disk = "10GiB" }, settings.IncusCommand), runner, Mock.Of<ILog>());
        host = new PrompterHost((_, environment) => Opened(environment), isolation);
        FolderBrowser folders = new();
        WorkspaceStore store = new();
        CommitScope commitScope = new(folder => known!.OwnerAt(folder) ?? host.Get().Owner);
        GitService git = new(isolation, commitScope);
        WorkspaceActivity activity = new(events);
        WorkspaceSnapshots snapshots = new(git);
        Snapshots = snapshots;
        WorkspaceManager workspaces = new(store, folders, events, host);
        known = workspaces;
        Agents = new AgentCommits(git, commitScope);
        UsageService usage = new(host);
        ISessionTools? tools = null;
        IFollowUps? followUps = null;
        ISideIntegrations? integrations = null;
        ShellCommandLog shellCommands = new();
        prompts = new PromptService(workspaces, store, host, events, activity, snapshots, null, () => tools, shellCommands, () => followUps, isolation, null, Agents);
        SpeechService speech = new(Mock.Of<IWhisperRuntime>(), (_, _) => Mock.Of<ISpeechReader>());
        SavedInputs savedInputs = new(store, workspaces, events, speech);
        WorkspaceVersioning versioning = new(git, prompts, events, activity);
        ScriptRunner scripts = new(events, isolation);
        WindowGuard guard = new(workspaces, prompts, usage, host, events);
        WorkspaceLoops loops = new(workspaces, prompts, activity, usage, events, TimeSpan.FromMilliseconds(20), null, guard, id => integrations?.IsDelivering(id) == true, () => followUps);
        WorkspaceWatcher watcher = new(events, Mock.Of<ILog>());
        tools = new CombinedSessionTools([new SideSessionTools(() => integrations!), new OutcomeTools(() => followUps!)]);
        SideSessionRepository sideRepository = new(git);
        SideSessions sideSessions = new(workspaces, sideRepository, store, prompts, loops, scripts, guard, snapshots, watcher, events, Mock.Of<ILog>(), () => followUps, Agents);
        ActivityLog journal = new(events, Mock.Of<ILog>());
        integrations = new SideIntegrations(workspaces, sideSessions, sideRepository, prompts, activity, loops, scripts, guard, snapshots, events, Mock.Of<ILog>(), TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100), () => followUps, journal);
        AutomationStore automation = new(Mock.Of<ILog>());
        followUps = new FollowUps(workspaces, savedInputs, prompts, activity, versioning, git, loops, guard, events, journal, automation, integrations.IsDelivering, TimeSpan.FromMilliseconds(30), integrations.Reopen);
        FollowUps = followUps;
        AgendaService agenda = new(workspaces, followUps, savedInputs, loops, prompts, guard, activity, events, integrations.Pending, TimeSpan.FromMilliseconds(50));
        FinishedWork finishedWork = new(workspaces, agenda, activity, loops, guard, events, Mock.Of<ILog>(), TimeSpan.FromMilliseconds(30));
        flush = async () =>
        {
            await automation.Flush();
            await journal.Flush();
            await finishedWork.Flush();
        };
        RequestHandler handler = new(workspaces, folders, new WorkspaceFileBrowser(), git, versioning, savedInputs, new ErrorHistory(store, workspaces, events), guard, prompts, new DiagramService(), scripts, usage, activity, new WorkspaceControl(activity, prompts, versioning, snapshots), speech, host, loops, watcher, Mock.Of<IServerUpdater>(), Mock.Of<ILog>(), sideSessions, integrations, sideRepository, Mock.Of<IResourceMonitor>(), followUps, journal, agenda, finishedWork, null, isolation, null, Agents, new RequestRecords(journal, workspaces, activity, loops));
        await handler.Open(config, stopping.Token);
        ConnectionServer server = new(new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3")), new IMessageChannel.Factory(), new WebSocketUpgrade(new WebPage(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"))), new CertificateProvider(), handler, events, Mock.Of<ILog>());
        TaskCompletionSource<int> listening = new();
        server.Listening += listening.SetResult;
        running = server.Run(config, stopping.Token);
        Port = await listening.Task;
        Connection = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = "127.0.0.1", Port = Port, AccessKey = "secret" }, CancellationToken.None);
        AiEnvironment environment = await Connection.GetAiEnvironment(CancellationToken.None);
        await Connection.SetAiEnvironment(environment with { NewWorkspaces = environment.NewWorkspaces with { LocalRun = new RunChoice { Model = "medium", Effort = "high" } } }, CancellationToken.None);
    }
}
