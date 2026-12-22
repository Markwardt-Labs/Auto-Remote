namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Process entry point for the command line server.
/// </summary>
internal static class Program
{
    /// <summary>
    /// Runs the server with the given command line arguments.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> Main(string[] args)
    {
        using CancellationTokenSource cancellation = new();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        using PosixSignalRegistration terminated = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            cancellation.Cancel();
        });

        IAppInfo info = new IAppInfo.Factory().Create(typeof(Program).Assembly);
        IReleaseFeed feed = new IReleaseFeed.Factory().Create();
        IExecutableInstaller installer = new IExecutableInstaller.Factory().Create(feed);
        installer.Clean();
        IServerRestart restart = new ServerRestart(cancellation, Console.Out, installer, [.. args], Environment.GetEnvironmentVariable, Launch, TimeSpan.FromSeconds(1));
        ILog log = new ConsoleLog();
        IFolderBrowser folders = new FolderBrowser();
        IWorkspaceStore store = new WorkspaceStore();
        IWorkspaceManager? known = null;
        IGuestKeys guestKeys = new GuestKeys(TimeProvider.System);
        IPrompterHost? environment = null;
        IGitService? folderGit = null;
        ISenderNames names = new SenderNames(
            id => guestKeys.IsShared(known!.GetSide(id)?.ParentId ?? id),
            id => known!.GetOwner(id) ?? environment!.Get().Owner,
            async (id, cancel) => (await folderGit!.Run((await known!.Get(id, cancel)).Folder, ["config", "user.name"], cancel)).Output.Trim());
        IEventHub events = new NamedEventHub(new EventHub(), names);
        IIsolation isolation = new Isolation(settings => new Incus(new CommandRunner(), settings.Isolation, settings.IncusCommand), new CommandRunner(), log);
        IPrompterHost host = new PrompterHost(null, null, null, null, isolation);
        IWorkspaceManager workspaces = new WorkspaceManager(store, folders, events, host);
        known = workspaces;
        environment = host;
        ICommitScope commitScope = new CommitScope(folder => workspaces.OwnerAt(folder) ?? host.Get().Owner);
        IGitService git = new GitService(isolation, commitScope);
        folderGit = git;
        ISenderScope senders = new SenderScope();
        IAgentCommits agents = new AgentCommits(git, Environment.SetEnvironmentVariable);
        ICommitCredits credits = new CommitCredits(workspaces, git, events, commitScope, () => host.Get().Owner, agents);
        IWorkspaceActivity activity = new WorkspaceActivity(events);
        IWorkspaceSnapshots snapshots = new WorkspaceSnapshots(git);
        IUsageService usage = new UsageService(host);
        ISessionTools? tools = null;
        ISideIntegrations? integrations = null;
        ISwarmBringIns? bringIns = null;
        IFollowUps? followUps = null;
        IShellCommandLog shellCommands = new ShellCommandLog();
        IPromptService prompts = new PromptService(workspaces, store, host, events, activity, snapshots, usage, () => tools, shellCommands, () => followUps, isolation, senders, names);
        ISpeechService speech = new SpeechService(new WhisperEngine());
        ISavedInputs savedInputs = new SavedInputs(store, workspaces, events, speech, senders);
        IWorkQueue queue = new WorkQueue(workspaces, prompts, host, activity, savedInputs, events, () => followUps, senders);
        IWorkspaceVersioning versioning = new WorkspaceVersioning(git, prompts, events, activity, queue, null, commitScope);
        IScriptRunner scripts = new ScriptRunner(events, isolation);
        IAgendaService? agenda = null;
        IUpdatePause? updates = null;
        ISwarmWorker? delegatedWork = null;
        // What the agenda holds is still to run by itself, unless the work was stopped; one that cannot be asked yet is taken to hold something.
        IWindowGuard windows = new WindowGuard(workspaces, prompts, usage, host, events, null, id => followUps?.IsStopped(id) == true,
            async (id, cancel) => agenda is null || activity.Get(id) != WorkspaceState.Ready || await agenda.Get(id, cancel) is { IsStopped: false, Items.Count: > 0 }, () => updates?.IsHolding == true, (id, resumed, text) => followUps?.Mark(id, resumed, text));
        updates = new UpdatePause(workspaces, prompts, queue, activity, windows, () => followUps!, events, log, id => delegatedWork?.IsDelegated(id) == true);
        // Whatever waits for the usage limit waits for an update too.
        IWindowGuard guard = new UpdateGuard(windows, updates);
        IServerUpdater updater = new ServerUpdater(info, feed, installer, restart, updates);
        IIsolationConfigurator isolationConfigurator = new IsolationConfigurator(new CommandRunner(), isolation, new SetupPlan(), new SystemInfo(), updates, restart);
        IWorkspaceLoops loops = new WorkspaceLoops(workspaces, prompts, activity, usage, events, null, null, guard, queue, id => integrations?.IsDelivering(id) == true || bringIns?.IsDelivering(id) == true, () => followUps, snapshots, credits, senders, savedInputs);
        ISwarmBook swarmBook = new SwarmBook(events, new ISwarmIdentity.Factory());
        ISwarmCourier courier = new SwarmCourier(swarmBook, new SwarmSealer());
        ISwarmRepository repository = new SwarmRepository(git);
        ISwarmWorker worker = new SwarmWorker(swarmBook, courier, repository, workspaces, prompts, queue, store, host, events, null, updates.IsSuspended, id => followUps?.Forget(id));
        delegatedWork = worker;
        ISwarmCoordinator coordinator = new SwarmCoordinator(swarmBook, courier, repository, workspaces, log);
        tools = new CombinedSessionTools([new DelegationTools(swarmBook, coordinator, worker, workspaces), new SideSessionTools(() => integrations!, worker.IsDelegated), new OutcomeTools(() => followUps!, worker.Unfinished)]);
        IResourceMonitor resources = new ResourceMonitor(new ProcessSource(), shellCommands, workspaces, activity, scripts);
        ISwarmExchange exchange = new SwarmExchange(swarmBook, courier, worker, coordinator);
        ISwarmDialer dialer = new SwarmDialer(new IMessageChannel.Factory());
        ISwarmLink link = new SwarmLink(swarmBook, courier, exchange, dialer, log);
        IWorkspaceWatcher watcher = new WorkspaceWatcher(events, log);
        ISideSessionRepository sideRepository = new SideSessionRepository(git);
        ISideSessions sideSessions = new SideSessions(workspaces, sideRepository, store, prompts, queue, loops, scripts, guard, snapshots, watcher, events, log, () => followUps, credits, senders, agents);
        IActivityLog journal = new ActivityLog(events, log);
        bringIns = new SwarmBringIns(swarmBook, coordinator, repository, workspaces, prompts, queue, activity, guard, snapshots, events, log, sideSessions, () => followUps, journal, id => integrations!.Reopen(id));
        ISwarmService swarm = new SwarmService(swarmBook, courier, worker, coordinator, bringIns, new SwarmDrive(swarmBook, exchange), link, dialer, workspaces, store, log);
        integrations = new SideIntegrations(workspaces, sideSessions, sideRepository, prompts, queue, activity, loops, scripts, guard, snapshots, events, log, swarm, null, null, () => followUps, journal, bringIns.Finish, null, credits, senders);
        IAutomationStore automation = new AutomationStore(log);
        followUps = new FollowUps(workspaces, savedInputs, prompts, queue, activity, versioning, git, loops, guard, events, journal, automation, new FailureKinds(), swarm.IsAwaited, id => integrations.IsDelivering(id) || bringIns.IsDelivering(id) || swarm.IsDelegated(id), null, integrations.Reopen, swarm.IsDelegated, updates.IsSuspended, credits, senders);
        agenda = new AgendaService(workspaces, followUps, savedInputs, loops, queue, guard, activity, events, id => [.. integrations.Pending(id), .. bringIns.Pending(id)], null, updates.IsSuspended);
        IFinishedWork finishedWork = new FinishedWork(workspaces, agenda, activity, loops, guard, events, log);
        IGuestPermissions guestPermissions = new GuestPermissions(id => workspaces.GetSide(id)?.ParentId);
        IChangeBoard board = new ChangeBoard(workspaces, prompts, savedInputs, activity, agenda, guestKeys, events, TimeProvider.System);
        IRequestHandler requestHandler = new RequestHandler(workspaces, folders, new WorkspaceFileBrowser(), git, versioning, savedInputs, new ErrorHistory(store, workspaces, events), guard, prompts, new DiagramService(), scripts, usage, activity, new WorkspaceControl(activity, prompts, versioning, snapshots), speech, host, loops, watcher, updater, log, queue, swarm, sideSessions, integrations, sideRepository, resources, followUps, journal, agenda, finishedWork, updates, guestKeys, guestPermissions, isolation, isolationConfigurator, new Changes(workspaces, sideSessions, sideRepository, git, versioning, activity, events, swarm.Forget, isolation, credits, board.Merged), credits, senders, agents, names, new RequestRecords(journal, workspaces, activity, loops), new AttachmentCleanup(workspaces, store, loops, queue, prompts, followUps, log, updates.IsSuspended), new DataRetention(workspaces, store, journal, new SessionRecords(host, workspaces), log), new WorkspaceTraces(workspaces, git, agents, log), board);
        IApplication application = new Application(info, new ConfigLoader(), requestHandler, new ConnectionServer(new Handshake(info, guestKeys, workspaces, new KeyThrottle(TimeProvider.System), board), new IMessageChannel.Factory(), new WebSocketUpgrade(new WebPage(info)), new CertificateProvider(), requestHandler, events, log, new LocalListener(info, new LocalEndpoint(), new ILocalAccess.Factory(), log), link, guestKeys, guestPermissions, board), Console.Out);
        int code;

        try
        {
            code = await application.Run(args, cancellation.Token);
        }
        finally
        {
            Console.WriteLine("Closing the AI sessions");
            await prompts.Close();
            await automation.Flush();
            await journal.Flush();
            await finishedWork.Flush();
            await board.Flush();
            Console.WriteLine("Closed the AI sessions");
            await host.DisposeAsync();
            (isolation as IDisposable)?.Dispose();
        }

        if (restart.IsRequested)
        {
            Environment.Exit(restart.Relaunch());
        }

        return code;
    }

    private static string? Launch(ProcessStartInfo info)
    {
        try
        {
            Process.Start(info)?.Dispose();
            return null;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            return exception.Message;
        }
    }
}
