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
            Console.WriteLine($"Shutting down: received {(eventArgs.SpecialKey == ConsoleSpecialKey.ControlC ? "SIGINT" : "SIGQUIT")}");
            cancellation.Cancel();
        };

        using PosixSignalRegistration terminated = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            Console.WriteLine("Shutting down: received SIGTERM");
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
        // Accounts tell of their changes below the naming, which asks them.
        IEventHub heard = new EventHub();
        IAccounts accounts = new Accounts(new PasswordHasher(), heard, TimeProvider.System);
        ISenderNames names = new SenderNames(
            id => (known!.GetSide(id)?.ParentId ?? id) is var main && (guestKeys.IsShared(main) || accounts.IsShared(main)),
            id => known!.GetOwner(id) ?? environment!.Get().Owner,
            async (id, cancel) => (await folderGit!.Run((await known!.Get(id, cancel)).Folder, ["config", "user.name"], cancel)).Output.Trim(),
            accounts,
            id => accounts.IsShared(known!.GetSide(id)?.ParentId ?? id));
        IEventHub events = new NamedEventHub(heard, names);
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
        ICommitCredits credits = new CommitCredits(workspaces, git, events, commitScope, () => host.Get().Owner, agents, accounts);
        IWorkspaceActivity activity = new WorkspaceActivity(events);
        IWorkspaceSnapshots snapshots = new WorkspaceSnapshots(git);
        IUsageService usage = new UsageService(host);
        ISessionTools? tools = null;
        ISideIntegrations? integrations = null;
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
        // What the agenda holds is still to run by itself, unless the work was stopped; one that cannot be asked yet is taken to hold something.
        IWindowGuard windows = new WindowGuard(workspaces, prompts, usage, host, events, null, id => followUps?.IsStopped(id) == true,
            async (id, cancel) => agenda is null || activity.Get(id) != WorkspaceState.Ready || await agenda.Get(id, cancel) is { IsStopped: false, Items.Count: > 0 }, () => updates?.IsHolding == true, (id, resumed, text) => followUps?.Mark(id, resumed, text));
        updates = new UpdatePause(workspaces, prompts, queue, activity, windows, () => followUps!, events, log);
        // Whatever waits for the usage limit waits for an update too.
        IWindowGuard guard = new UpdateGuard(windows, updates);
        IServerUpdater updater = new ServerUpdater(info, feed, installer, restart, updates);
        IIsolationConfigurator isolationConfigurator = new IsolationConfigurator(new CommandRunner(), isolation, new SetupPlan(), new SystemInfo(), updates, restart);
        IWorkspaceLoops loops = new WorkspaceLoops(workspaces, prompts, activity, usage, events, null, null, guard, queue, id => integrations?.IsDelivering(id) == true, () => followUps, snapshots, credits, senders, savedInputs);
        tools = new CombinedSessionTools([new SideSessionTools(() => integrations!), new OutcomeTools(() => followUps!)]);
        IResourceMonitor resources = new ResourceMonitor(new ProcessSource(), shellCommands, workspaces, activity, scripts);
        IWorkspaceWatcher watcher = new WorkspaceWatcher(events, log);
        ISideSessionRepository sideRepository = new SideSessionRepository(git);
        ISideSessions sideSessions = new SideSessions(workspaces, sideRepository, store, prompts, queue, loops, scripts, guard, snapshots, watcher, events, log, () => followUps, credits, senders, agents);
        IActivityLog journal = new ActivityLog(events, log);
        integrations = new SideIntegrations(workspaces, sideSessions, sideRepository, prompts, queue, activity, loops, scripts, guard, snapshots, events, log, null, null, () => followUps, journal, null, credits, senders);
        IAutomationStore automation = new AutomationStore(log);
        followUps = new FollowUps(workspaces, savedInputs, prompts, queue, activity, versioning, git, loops, guard, events, journal, automation, new FailureKinds(), integrations.IsDelivering, null, integrations.Reopen, updates.IsSuspended, credits, senders);
        agenda = new AgendaService(workspaces, followUps, savedInputs, loops, queue, guard, activity, events, integrations.Pending, null, updates.IsSuspended);
        IFinishedWork finishedWork = new FinishedWork(workspaces, agenda, activity, loops, guard, events, log);
        IGuestPermissions guestPermissions = new GuestPermissions(id => workspaces.GetSide(id)?.ParentId);
        IChangeGate changeGate = new ChangeGate(activity, prompts, agenda, loops, guard, scripts);
        IChangeBoard board = new ChangeBoard(workspaces, prompts, savedInputs, activity, agenda, accounts, events, TimeProvider.System, loops);
        IChanges changes = new Changes(workspaces, sideSessions, sideRepository, git, versioning, activity, changeGate, isolation, credits, board.Merged);
        IChangeAutomation changeMarks = new ChangeAutomation(workspaces, changes, followUps, () => updates.IsHolding);
        IChangeCycles changeCycles = new ChangeCycles(workspaces, changes, loops, usage, guard, credits, () => updates.IsHolding);
        IRequestHandler requestHandler = new RequestHandler(workspaces, folders, new WorkspaceFileBrowser(), git, versioning, savedInputs, new ErrorHistory(store, workspaces, events), guard, prompts, new DiagramService(), scripts, usage, activity, new WorkspaceControl(activity, prompts, versioning, snapshots), speech, host, loops, watcher, updater, log, queue, sideSessions, integrations, sideRepository, resources, followUps, journal, agenda, finishedWork, updates, guestKeys, guestPermissions, isolation, isolationConfigurator, changes, credits, senders, agents, names, new RequestRecords(journal, workspaces, activity, loops), new AttachmentCleanup(workspaces, store, loops, queue, prompts, followUps, log, updates.IsSuspended), new DataRetention(workspaces, store, journal, new SessionRecords(host, workspaces), log), new WorkspaceTraces(workspaces, git, agents, log), board, accounts, changeGate, changeMarks, changeCycles);
        IApplication application = new Application(info, new ConfigLoader(), requestHandler, new ConnectionServer(new Handshake(info, guestKeys, workspaces, new KeyThrottle(TimeProvider.System), board, accounts), new IMessageChannel.Factory(), new WebSocketUpgrade(new WebPage(info)), new CertificateProvider(), requestHandler, events, log, new LocalListener(info, new LocalEndpoint(), new ILocalAccess.Factory(), log), guestKeys, guestPermissions, board, accounts), Console.Out);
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
