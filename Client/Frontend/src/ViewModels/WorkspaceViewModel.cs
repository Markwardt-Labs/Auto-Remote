namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One focused workspace: its conversation with the AI, the files in its folder, or its settings.
/// </summary>
internal sealed class WorkspaceViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace.</param>
    /// <param name="layout">How the conversation and files are laid out.</param>
    /// <param name="drafts">Where the text typed in the message box is kept, or <see langword="null" /> to keep none.</param>
    /// <param name="recorder">Records speech for voice input, or <see langword="null" /> when this client cannot record.</param>
    /// <param name="preferences">Where display choices such as numbered markdown sections are kept, or <see langword="null" /> to keep none.</param>
    public WorkspaceViewModel(IServerConnection connection, WorkspaceInfo workspace, ClientLayout layout = ClientLayout.Tabs, IDraftStore? drafts = null, IVoiceRecorder? recorder = null, IViewPreferences? preferences = null)
    {
        this.layout = layout;
        this.connection = connection;
        Workspace = workspace;
        Chat = new ChatViewModel(connection, workspace.Id, drafts, recorder);
        Git = new GitViewModel(connection, workspace.Id) { IsSideSession = workspace.Side is not null };
        side = workspace.Side;
        ShowTracking(workspace.Tracking, workspace.Side?.Title);
        Files = new FilesViewModel(connection, workspace.Id, Git, layout == ClientLayout.Panels, null, preferences);
        Scripts = new ScriptsViewModel(connection, workspace.Id);
        Settings = new SettingsViewModel(connection, workspace);
        Isolation = new IsolationViewModel(connection, workspace.Id);
        GuestKeys = new GuestKeysViewModel(connection, workspace.Id);
        Isolation.Isolated += () => _ = GuestKeys.Load();
        Errors = new ErrorHistoryViewModel(connection, workspace.Id);
        Activity = new ActivityViewModel(connection, workspace.Id);
        GuestKeys.NamingChanged += () =>
        {
            _ = Chat.Resync();
            _ = Activity.Load();
        };
        Activity.Opened += entry =>
        {
            Tab = WorkspaceTab.Chat;
            Chat.ShowEntry(entry);
        };
        PromptPicker = new PromptPickerViewModel(connection, workspace.Id, SubmitSaved, OpenSaved);
        PromptEditor = new PromptCombinerViewModel(PromptPicker, () => delegation is null);
        PromptCombiner = new PromptCombinerViewModel(PromptPicker, () => delegation is null, OpenCombined);
        SendOptions = new SendOptionsViewModel(connection, workspace, Chat, Git, () => IsLooping, PromptEditor);
        LoopEditor = new LoopEditorViewModel(connection, workspace, Git, () => ActiveLoop, () => LoopNext, PromptEditor);
        EditLoopCommand = new AsyncCommand(_ => LoopEditor.Open(), () => delegation is null, false);
        // The editor says what the loop does, which moves on with it and with the time.
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ActiveLoop))
            {
                LoopEditor.Follow();
            }
            else if (args.PropertyName == nameof(LoopNext))
            {
                LoopEditor.Tick();
            }
        };
        SendOptions.SessionMade += made => SessionMade?.Invoke(made);
        SendOptions.Delegated += tasks => Delegated?.Invoke(tasks);
        OpenSendOptionsCommand = new AsyncCommand(_ => SendOptions.Open(), () => delegation is null && !IsNoChange, false);
        SubmitCommand = new AsyncCommand(_ => Submit(), () => delegation is null && Chat.HasContent && (IsNoChange || Chat.BlockReason is not null || Chat.SendCommand.CanExecute(null)), false);
        Chat.SendCommand.CanExecuteChanged += (_, _) => SubmitCommand.Refresh();
        CancelLoopCommand = new AsyncCommand(_ => CancelLoop());
        ToggleCompleteCommand = new AsyncCommand(async _ =>
        {
            bool done = await Attempt(() => connection.SetChangeComplete(Workspace.Id, !IsChangeComplete, CancellationToken.None));
            Chat.Show(done ? null : Error);
        }, () => CanToggleComplete, false);
        RunInNewSessionCommand = new AsyncCommand(RunInNewSession, () => delegation is null, false);
        QueueDraftCommand = new AsyncCommand(QueueDraft, () => delegation is null, false);
        DraftOptionsCommand = new AsyncCommand(OpenDraftOptions, () => delegation is null, false);
        Chat.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChatViewModel.HasContent))
            {
                Raise(nameof(ShowHaltButtons));
                Raise(nameof(ShowSendButton));
                Raise(nameof(ShowPromptsButton));
                Raise(nameof(ShowPauseButton));
                Raise(nameof(ShowResumeButton));
            }

            if (args.PropertyName == nameof(ChatViewModel.Agenda))
            {
                Raise(nameof(ShowPauseButton));
                Raise(nameof(ShowResumeButton));
                Raise(nameof(IsHeldBack));
                Raise(nameof(HasMoreToCome));
                Raise(nameof(LoopNext));
            }

            if (args.PropertyName == nameof(ChatViewModel.IsQueued))
            {
                Raise(nameof(HasMoreToCome));
            }

            if (args.PropertyName == nameof(ChatViewModel.HasLimitPause))
            {
                Raise(nameof(LoopTip));
                Raise(nameof(LoopNext));
            }
        };
        Chat.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ChatViewModel.HasLoadedInput) or nameof(ChatViewModel.IsLoadedAutoCommitOn))
            {
                RaiseFollowUps();
            }

            if (args.PropertyName == nameof(ChatViewModel.AutoCommit))
            {
                Chat.BlockReason = BlockReason(State);
                UpdateState();
            }
        };
        Git.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(GitViewModel.IsRepo) or nameof(GitViewModel.ShowVersion))
            {
                RaiseFollowUps();
            }
        };
        Chat.PromptStarted += () =>
        {
            wasNotifying = NotifyWhenReady;
            NotifyWhenReady = true;
        };
        Chat.QueuedWorkDropped += () => wasNotifying = NotifyWhenReady;
        // Work that does not start leaves the wait as it was before, which goes on only while something is still to come and was not announced meanwhile.
        Chat.PromptFailed += () => NotifyWhenReady &= wasNotifying && (State != WorkspaceState.Ready || HasMoreToCome);
        Chat.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChatViewModel.IsAiWorking))
            {
                Raise(nameof(IsAiWorking));
                UpdateState();

                if (Chat.IsAiWorking && Git.IsWorking && tab is WorkspaceTab.Files or WorkspaceTab.History)
                {
                    Tab = WorkspaceTab.Chat;
                }
            }
        };
        Chat.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChatViewModel.IsQueued) && Chat.IsQueued && Git.IsWorking && tab is WorkspaceTab.Files or WorkspaceTab.History)
            {
                Tab = WorkspaceTab.Chat;
            }
        };
        Scripts.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ScriptsViewModel.ActivePaths))
            {
                Files.ShowRunning(Scripts.ActivePaths);
            }
        };
        Files.ScriptRequested += path => _ = RunScript(path);
        Files.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(FilesViewModel.IsPreviewing))
            {
                Raise(nameof(ShowContentPanel));
            }
        };
        Git.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GitViewModel.IsWorking))
            {
                UpdateState();
            }

            if (args.PropertyName is nameof(GitViewModel.IsRepo) or nameof(GitViewModel.ShowVersion))
            {
                if (!Git.IsRepo && tab == WorkspaceTab.History)
                {
                    Tab = WorkspaceTab.Chat;
                }

                Raise(nameof(ShowHistoryTab));
                Raise(nameof(ShowSideTabs));
                RaiseLayout();
            }
        };
        ShowChatCommand = new AsyncCommand(_ =>
        {
            Tab = WorkspaceTab.Chat;

            // Whether Discard Changes is offered there depends on files that may have changed unseen.
            if (IsNoChange)
            {
                _ = Git.Refresh();
            }

            return Task.CompletedTask;
        });
        ShowScriptCommand = new AsyncCommand(_ =>
        {
            Tab = WorkspaceTab.Script;
            return Task.CompletedTask;
        });
        ShowActivityCommand = new AsyncCommand(_ =>
        {
            Tab = WorkspaceTab.Activity;
            return Task.CompletedTask;
        });
        ShowHistoryCommand = new AsyncCommand(async _ =>
        {
            Tab = WorkspaceTab.History;
            _ = Git.SyncOnce();
            await Git.History.Start();
        });
        ShowFilesCommand = new AsyncCommand(async _ =>
        {
            Tab = WorkspaceTab.Files;
            _ = Git.Refresh();
            await Files.Start();
        });
        ToggleSettingsCommand = new AsyncCommand(async _ =>
        {
            if (tab == WorkspaceTab.Settings)
            {
                if (await Settings.Apply())
                {
                    Tab = beforeSettings;
                }
            }
            else
            {
                beforeSettings = tab;
                Tab = WorkspaceTab.Settings;
                _ = Settings.Reload();
                _ = Isolation.Load();
                _ = GuestKeys.Load();
                _ = Errors.Load();
            }
        });
    }

    private bool notifyWhenReady;

    private bool wasNotifying;

    private WorkspaceDelegation? delegation;

    private SideSession? side;

    private bool chatStarted;

    private string? keptTask;

    private bool focused;

    private bool missedReconnect;

    private bool runningInNewSession;

    private readonly HashSet<Guid> queuingDrafts = [];

    private readonly ClientLayout layout;

    private readonly IServerConnection connection;

    private WorkspaceState? forced;

    private bool subscribed;

    private LoopInfo? activeLoop;

    // Counts the changes of the loop that were told of.
    private int loopHeard;

    private CancellationTokenSource? loopClock;

    private WorkspaceTab tab;

    private WorkspaceTab beforeSettings;

    /// <summary>
    /// Occurs when a side session was made from what this workspace holds, with a first task.
    /// </summary>
    public event Action<WorkspaceInfo>? SessionMade;

    /// <summary>
    /// Occurs when a task was delegated from this workspace by hand, with the identifiers of what was added.
    /// </summary>
    public event Action<IReadOnlyList<Guid>>? Delegated;

    /// <summary>
    /// Gets or sets how the names the sessions of the main workspace have are told, so one made after an input gets a name of its own.
    /// </summary>
    public Func<IEnumerable<string>>? SessionNames { get; set; }

    /// <summary>
    /// Gets the activity of the workspace.
    /// </summary>
    public ActivityViewModel Activity { get; }

    /// <summary>
    /// Gets the Send Options panel.
    /// </summary>
    public SendOptionsViewModel SendOptions { get; }

    /// <summary>
    /// Gets the workspace as it was when it was focused.
    /// </summary>
    public WorkspaceInfo Workspace { get; }

    /// <summary>
    /// Gets a value indicating whether it shows a side session rather than a workspace itself.
    /// </summary>
    public bool IsSideSession => Workspace.Side is not null;

    /// <summary>
    /// Gets what went wrong while the side session was set up, or <see langword="null" />.
    /// </summary>
    public string? SideError => side?.Error;

    /// <summary>
    /// Gets a value indicating whether setting the side session up went wrong.
    /// </summary>
    public bool HasSideError => SideError is not null;

    /// <summary>
    /// Gets or sets the task another server delegated that the workspace runs, which keeps the user from giving it other work, or <see langword="null" />.
    /// </summary>
    public WorkspaceDelegation? Delegation
    {
        get => delegation;
        set
        {
            if (Set(ref delegation, value))
            {
                UpdateState();
            }
        }
    }

    /// <summary>
    /// Gets what the stop button does, which in a delegated workspace is to cancel its task.
    /// </summary>
    public string StopTip => delegation is null ? "Stop the work and keep what it did" : "Cancel the delegated task";

    /// <summary>
    /// Gets or sets a value indicating whether the user should be told once the work of the workspace is over, which giving it work from this client turns on and the user can also turn on or off.
    /// </summary>
    public bool NotifyWhenReady
    {
        get => notifyWhenReady;
        set => Set(ref notifyWhenReady, value);
    }

    /// <summary>
    /// Gets the conversation.
    /// </summary>
    public ChatViewModel Chat { get; }

    /// <summary>
    /// Gets the git state, history and controls.
    /// </summary>
    public GitViewModel Git { get; }

    /// <summary>
    /// Gets the file browser.
    /// </summary>
    public FilesViewModel Files { get; }

    /// <summary>
    /// Gets the scripts and tasks the server runs in the workspace.
    /// </summary>
    public ScriptsViewModel Scripts { get; }

    /// <summary>
    /// Gets the workspace's settings.
    /// </summary>
    public SettingsViewModel Settings { get; }

    /// <summary>
    /// Gets the guest keys of the workspace.
    /// </summary>
    public GuestKeysViewModel GuestKeys { get; }

    /// <summary>
    /// Gets the isolation of the workspace.
    /// </summary>
    public IsolationViewModel Isolation { get; }

    /// <summary>
    /// Gets the errors the AI of the workspace ended with, which the error panel of its settings lists.
    /// </summary>
    public ErrorHistoryViewModel Errors { get; }

    /// <summary>
    /// Gets a value indicating whether the AI is working in the workspace.
    /// </summary>
    public bool IsAiWorking => Chat.IsAiWorking;

    /// <summary>
    /// Gets what the workspace is doing: only one kind of work runs at a time, and more work only starts once it is <see cref="WorkspaceState.Ready" />, except AI input, which is also accepted while <see cref="WorkspaceState.Working" />. Scripts are not work in this sense: they run beside any state.
    /// </summary>
    public WorkspaceState State => forced ?? (Git.IsWorking || Chat.IsCommitting ? WorkspaceState.Managing : Chat.IsAiWorking ? WorkspaceState.Working : WorkspaceState.Ready);

    /// <summary>
    /// Gets a value indicating whether the work in the workspace can be stopped: the AI works or git works.
    /// </summary>
    public bool CanHalt => State is WorkspaceState.Working or WorkspaceState.Managing;

    /// <summary>
    /// Gets a value indicating whether the button that turns committing the current work on and off shows: the workspace is a git repository, and the AI works, runs of a loop included, or auto commit is still on while the work goes on by other means, such as waiting to be resumed.
    /// </summary>
    public bool ShowAutoCommitButton => delegation is null && Git.ShowVersion && State is not (WorkspaceState.Stopping or WorkspaceState.Canceling) && (State == WorkspaceState.Working || Chat.IsAutoCommitOn);

    /// <summary>
    /// Gets a value indicating whether more work is to come by itself: the agenda holds work that is not stopped, or a loop runs that is not.
    /// </summary>
    public bool IsHeldBack => Chat.Agenda.IsPending || IsLooping && !Chat.Agenda.IsStopped;

    /// <summary>
    /// Gets a value indicating whether the work of the workspace is not over although it may be ready: <see cref="IsHeldBack" />, or work waits for the local AI.
    /// </summary>
    public bool HasMoreToCome => IsHeldBack || Chat.IsQueued;

    /// <summary>
    /// Gets a value indicating whether the message box offers the work buttons instead of sending: git runs or work is being ended, or the AI works and nothing is typed, which puts the stop button beside the review, expand and pause buttons.
    /// </summary>
    public bool ShowHaltButtons => State is WorkspaceState.Managing or WorkspaceState.Canceling || State == WorkspaceState.Working && !Chat.HasContent;

    /// <summary>
    /// Gets the list of saved prompts the message box pops up.
    /// </summary>
    public PromptPickerViewModel PromptPicker { get; }

    /// <summary>
    /// Gets the listing that asking the saved prompts button for its options opens, which combines prompts.
    /// </summary>
    public PromptCombinerViewModel PromptCombiner { get; }

    /// <summary>
    /// Gets the listing that edits what a prompt is made of, which Send Options and the editor of a loop open over themselves.
    /// </summary>
    public PromptCombinerViewModel PromptEditor { get; }

    /// <summary>
    /// Gets the command that opens Send Options.
    /// </summary>
    public AsyncCommand OpenSendOptionsCommand { get; }

    /// <summary>
    /// Gets the command of the send button: it sends what is in the message box at once, and where the chat cannot take it now, opens Send Options for another way.
    /// </summary>
    public AsyncCommand SubmitCommand { get; }

    /// <summary>
    /// Gets the command that takes the draft, or the queued input of the <see cref="AgendaRowViewModel" />, given as its parameter and runs it in a new side session.
    /// </summary>
    public AsyncCommand RunInNewSessionCommand { get; }

    /// <summary>
    /// Gets the command that queues the draft given as its parameter to be committed after its work.
    /// </summary>
    public AsyncCommand QueueDraftCommand { get; }

    /// <summary>
    /// Gets the command that opens Send Options on the draft given as its parameter, which stays a draft until what was chosen there took it.
    /// </summary>
    public AsyncCommand DraftOptionsCommand { get; }

    /// <summary>
    /// Gets the command that cancels the loop without stopping the run in progress.
    /// </summary>
    public AsyncCommand CancelLoopCommand { get; }

    /// <summary>
    /// Gets the loop that runs in the workspace, or <see langword="null" /> when none does.
    /// </summary>
    public LoopInfo? ActiveLoop
    {
        get => activeLoop;
        private set
        {
            if (Set(ref activeLoop, value))
            {
                Raise(nameof(IsLooping));
                RaiseFollowUps();
                Raise(nameof(LoopTip));
                Raise(nameof(LoopNext));
                FollowLoopClock();
                Raise(nameof(ShowCancelLoopButton));
                Raise(nameof(IsHeldBack));
                Raise(nameof(HasMoreToCome));
                SendOptions.LoopChanged();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a loop runs in the workspace, which shows the loop icon in the header and the button that cancels it.
    /// </summary>
    public bool IsLooping => activeLoop is not null;

    /// <summary>
    /// Gets the editor of the loop that runs.
    /// </summary>
    public LoopEditorViewModel LoopEditor { get; }

    /// <summary>
    /// Gets the command that opens the editor of the loop that runs, which pressing its icon in the header does.
    /// </summary>
    public AsyncCommand EditLoopCommand { get; }

    /// <summary>
    /// Gets a description of the loop that runs, for the tooltip of its icon: what it sends, how often, when it ends and how many runs it made.
    /// </summary>
    public string LoopTip => activeLoop is null ? string.Empty : $"Loop: {Shorten(activeLoop.Settings.Prompt)}, {(activeLoop.Settings.IntervalSeconds > 0 ? $"every {activeLoop.Settings.IntervalSeconds / 60.0:0.#} min" : "back to back")}, {Describe(activeLoop.Settings)}, {activeLoop.Runs} run{(activeLoop.Runs == 1 ? string.Empty : "s")} so far{(activeLoop.Settings.AutoCommit ? ", committing each run" : string.Empty)}{(Chat.HasLimitPause ? ", paused with the AI at the max usage window limit" : string.Empty)}";

    /// <summary>
    /// Gets when the next automatic prompt of the loop is sent, in words, which the editor of the loop shows and which counts down while it is open.
    /// </summary>
    public string LoopNext => DescribeNext(DateTimeOffset.UtcNow);

    /// <summary>
    /// Gets a value indicating whether the message box shows the pause button: nothing is typed, the workspace is not paused or stopped, and the AI works or has something queued.
    /// </summary>
    public bool ShowPauseButton => !Chat.IsPaused && !Chat.IsStopped && !Chat.HasContent && (State == WorkspaceState.Working || State == WorkspaceState.Ready && Chat.Agenda.Items.Count > 0);

    /// <summary>
    /// Gets a value indicating whether the message box shows the resume button: nothing is typed and the user paused the workspace.
    /// </summary>
    public bool ShowResumeButton => Chat.IsPaused && !Chat.HasContent;

    /// <summary>
    /// Gets a value indicating whether the message box shows the button that cancels the loop, whatever else it shows.
    /// </summary>
    public bool ShowCancelLoopButton => activeLoop is not null;

    /// <summary>
    /// Gets a value indicating whether the message box shows the send button: something is typed or attached, whatever the workspace does. A delegated workspace takes nothing.
    /// </summary>
    public bool ShowSendButton => delegation is null && Chat.HasContent;

    /// <summary>
    /// Gets a value indicating whether the message box shows the saved prompts button in place of the send button: nothing is typed or attached. It shows whatever the workspace does, since a prompt that cannot be sent at once opens Send Options. A delegated workspace takes nothing.
    /// </summary>
    public bool ShowPromptsButton => delegation is null && !Chat.HasContent;

    /// <summary>
    /// Gets a value indicating whether the workspace is in any state but <see cref="WorkspaceState.Ready" />, which turns the header blue.
    /// </summary>
    public bool IsWorking => State != WorkspaceState.Ready;

    /// <summary>
    /// Gets the tab showing now.
    /// </summary>
    public WorkspaceTab Tab
    {
        get => tab;
        private set
        {
            WorkspaceTab previous = tab;

            if (Set(ref tab, value))
            {
                if (previous == WorkspaceTab.Settings)
                {
                    _ = Settings.Apply();
                }

                Raise(nameof(ShowChat));
                Raise(nameof(ShowFiles));
                Raise(nameof(ShowHistory));
                Raise(nameof(ShowScript));
                Raise(nameof(ShowActivity));
                Raise(nameof(ShowSettings));
                RaiseLayout();
            }
        }
    }

    /// <summary>
    /// Gets how many columns of the workspace area a panel spans: all of them with tabs, one with panels.
    /// </summary>
    public int Span => layout == ClientLayout.Panels ? 1 : 5;

    /// <summary>
    /// Gets the column of the file content panel.
    /// </summary>
    public int ContentColumn => layout == ClientLayout.Panels ? 2 : 0;

    /// <summary>
    /// Gets the column of the conversation panel.
    /// </summary>
    public int ChatColumn => layout == ClientLayout.Panels ? 4 : 0;

    /// <summary>
    /// Gets a value indicating whether the file system panel is showing.
    /// </summary>
    public bool ShowFilesPanel => !ShowSettings && (layout == ClientLayout.Panels || ShowFiles);

    /// <summary>
    /// Gets a value indicating whether the panel of the conversation, the scripts, the activity and the history is showing.
    /// </summary>
    public bool ShowChatPanel => !ShowSettings && (layout == ClientLayout.Panels || ShowChat || ShowScript || ShowActivity || ShowHistory);

    /// <summary>
    /// Gets a value indicating whether the conversation is showing in its panel.
    /// </summary>
    public bool ShowChatView => layout == ClientLayout.Panels ? tab is not (WorkspaceTab.History or WorkspaceTab.Script or WorkspaceTab.Activity) : ShowChat;

    /// <summary>
    /// Gets a value indicating whether the scripts are showing in the panel of the conversation.
    /// </summary>
    public bool ShowScriptView => tab == WorkspaceTab.Script;

    /// <summary>
    /// Gets a value indicating whether the activity is showing in the panel of the conversation.
    /// </summary>
    public bool ShowActivityView => tab == WorkspaceTab.Activity;

    /// <summary>
    /// Gets a value indicating whether the history is showing in its panel.
    /// </summary>
    public bool ShowHistoryView => ShowHistory && Git.IsRepo;

    /// <summary>
    /// Gets a value indicating whether the file content panel is showing: always with panels, and over the file system or the history only while a file or diff is previewed with tabs.
    /// </summary>
    public bool ShowContentPanel => !ShowSettings && (layout == ClientLayout.Panels || ((ShowFiles || ShowHistory) && Files.IsPreviewing));

    /// <summary>
    /// Gets a value indicating whether the history can be shown, which needs a git repository.
    /// </summary>
    public bool ShowHistoryTab => Git.IsRepo;

    /// <summary>
    /// Gets a value indicating whether the panel of the conversation has tabs for the conversation, the scripts, the activity and the history, which only panels do; tabs along the bottom hold them next to the files otherwise.
    /// </summary>
    public bool ShowSideTabs => layout == ClientLayout.Panels;

    /// <summary>
    /// Gets a value indicating whether the separators between the panels are showing.
    /// </summary>
    public bool ShowSeparators => layout == ClientLayout.Panels && !ShowSettings;

    /// <summary>
    /// Gets a value indicating whether the tabs along the bottom are showing.
    /// </summary>
    public bool ShowTabs => layout == ClientLayout.Tabs;

    /// <summary>
    /// Gets a value indicating whether the conversation is showing.
    /// </summary>
    public bool ShowChat => tab == WorkspaceTab.Chat;

    /// <summary>
    /// Gets a value indicating whether the file browser is showing.
    /// </summary>
    public bool ShowFiles => tab == WorkspaceTab.Files;

    /// <summary>
    /// Gets a value indicating whether the history is showing.
    /// </summary>
    public bool ShowHistory => tab == WorkspaceTab.History;

    /// <summary>
    /// Gets a value indicating whether the scripts tab is selected.
    /// </summary>
    public bool ShowScript => tab == WorkspaceTab.Script;

    /// <summary>
    /// Gets a value indicating whether the activity tab is selected.
    /// </summary>
    public bool ShowActivity => tab == WorkspaceTab.Activity;

    /// <summary>
    /// Gets a value indicating whether the settings are showing.
    /// </summary>
    public bool ShowSettings => tab == WorkspaceTab.Settings;

    /// <summary>
    /// Gets the command that shows the conversation.
    /// </summary>
    public AsyncCommand ShowChatCommand { get; }

    /// <summary>
    /// Gets the command that shows the scripts.
    /// </summary>
    public AsyncCommand ShowScriptCommand { get; }

    /// <summary>
    /// Gets the command that shows the activity.
    /// </summary>
    public AsyncCommand ShowActivityCommand { get; }

    /// <summary>
    /// Gets the command that shows the git history.
    /// </summary>
    public AsyncCommand ShowHistoryCommand { get; }

    /// <summary>
    /// Gets the command that shows the file browser, brought up to date and watched for changes.
    /// </summary>
    public AsyncCommand ShowFilesCommand { get; }

    /// <summary>
    /// Gets the command that shows the settings, or goes back to the tab that was showing before them.
    /// </summary>
    public AsyncCommand ToggleSettingsCommand { get; }

    /// <summary>
    /// Gets the absolute path on the server of a path relative to the workspace folder.
    /// </summary>
    /// <param name="relative">The path relative to the workspace folder, with <c>/</c> separators.</param>
    /// <returns>The absolute path, written with the separator the server's paths use.</returns>
    public string AbsolutePath(string relative)
    {
        string folder = Workspace.Folder.TrimEnd('/', '\\');
        char separator = Workspace.Folder.Contains('\\') && !Workspace.Folder.Contains('/') ? '\\' : '/';
        return relative.Length == 0 ? folder : folder + separator + relative.Replace('/', separator);
    }

    /// <summary>
    /// Gets a value indicating whether the pending change this shows is marked complete.
    /// </summary>
    public bool IsChangeComplete => side?.IsComplete == true;

    /// <summary>
    /// Gets a value indicating whether the pending change can be marked complete or incomplete, which it cannot while it is being merged.
    /// </summary>
    public bool CanToggleComplete => side is { Title: not null, IsMerging: false };

    /// <summary>
    /// Gets what the button that marks the pending change says.
    /// </summary>
    public string CompleteText => IsChangeComplete ? "Mark Incomplete" : "Mark Complete";

    /// <summary>
    /// Gets the command that marks the pending change complete or incomplete.
    /// </summary>
    public AsyncCommand ToggleCompleteCommand { get; }

    /// <summary>
    /// Gets a value indicating whether no change is focused in a workspace that tracks changes simply.
    /// </summary>
    public bool IsNoChange => Git.IsSimple && !IsSideSession;

    /// <summary>
    /// Takes how the workspace is tracked and the title of its pending change.
    /// </summary>
    /// <param name="tracking">The mode.</param>
    /// <param name="title">The title of the pending change this shows, or <see langword="null" />.</param>
    public void ShowTracking(TrackingMode tracking, string? title)
    {
        Git.SetTracking(tracking);
        if (GuestKeys is not null)
        {
            GuestKeys.IsSimple = tracking == TrackingMode.Simple;
        }

        Chat.ShowChange(IsNoChange, title);
        Raise(nameof(IsNoChange));
        OpenSendOptionsCommand?.Refresh();
        SubmitCommand?.Refresh();
    }

    /// <summary>
    /// Takes what the server knows about the side session now.
    /// </summary>
    /// <param name="current">The side session.</param>
    public void ShowSide(SideSession current)
    {
        side = current;
        Raise(nameof(IsChangeComplete));
        Raise(nameof(CanToggleComplete));
        Raise(nameof(CompleteText));
        ToggleCompleteCommand?.Refresh();
        Raise(nameof(SideError));
        Raise(nameof(HasSideError));
        KeepUnsentTask();

        if (missedReconnect && current.State == SideSessionState.Ready)
        {
            missedReconnect = false;
            Resync();
        }
    }

    /// <summary>
    /// Shows what the side session changed since it started.
    /// </summary>
    /// <returns>A task that ends once the changes are shown.</returns>
    public async Task ShowSessionChanges()
    {
        if (!IsSideSession)
        {
            return;
        }

        if (tab != WorkspaceTab.Files && (layout == ClientLayout.Tabs || tab == WorkspaceTab.Settings))
        {
            Tab = layout == ClientLayout.Tabs ? WorkspaceTab.Files : WorkspaceTab.Chat;
        }

        Files.Search.IsOpen = false;
        Git.IsSessionChangesMode = true;
        await Files.Start();
    }

    // A first task that was never sent goes into the message box when it is first heard of, unless something else is being written there.
    private void KeepUnsentTask()
    {
        if (chatStarted && side?.UnsentTask is { } task && side.State == SideSessionState.Ready && side.Error is not null && keptTask != task)
        {
            keptTask = task;

            if (Chat.Input.Length == 0)
            {
                Chat.Input = task;
            }
        }
    }

    /// <summary>
    /// Loads the conversation.
    /// </summary>
    /// <returns>A task that completes once the conversation is shown.</returns>
    public async Task Start()
    {
        if (!subscribed)
        {
            subscribed = true;
            connection.EventReceived += Receive;
            connection.Reconnected += Resync;
        }

        _ = ReadState();
        _ = ReadLoop();
        _ = Git.Start();
        _ = Scripts.Start();
        _ = Errors.Load();
        _ = Activity.Load();
        await Chat.Start();
        chatStarted = true;
        KeepUnsentTask();
    }

    /// <summary>
    /// Stops the work in the workspace at once, keeping what it did; a refusal is shown in the conversation.
    /// </summary>
    /// <returns>A task that completes once the workspace is ready again.</returns>
    public Task Stop() => Halt(connection.StopWorkspace);

    /// <summary>
    /// Called when the workspace gets the focus again, so the file browser, if showing, catches up and watches the right workspace.
    /// </summary>
    /// <returns>A task that completes once the files are up to date.</returns>
    public Task Focus()
    {
        focused = true;
        _ = Git.Refresh();
        Git.StartSync();
        return layout == ClientLayout.Panels || Tab == WorkspaceTab.Files ? Files.Start() : Task.CompletedTask;
    }

    /// <summary>
    /// Called when another workspace gets the focus, so this one stops fetching and pulling in the background.
    /// </summary>
    public void Blur()
    {
        focused = false;
        Git.StopSync();
    }

    /// <summary>
    /// Stops following the server.
    /// </summary>
    public void Dispose()
    {
        if (subscribed)
        {
            subscribed = false;
            connection.EventReceived -= Receive;
            connection.Reconnected -= Resync;
        }

        loopClock?.Cancel();
        Chat.Dispose();
        Scripts.Dispose();
        Files.Dispose();
        Git.Dispose();
    }

    private void UpdateState()
    {
        WorkspaceState state = State;
        Chat.IsDelegated = delegation is not null;
        Files.RunsScripts = delegation is null;
        Settings.IsLocked = delegation is not null;
        OpenSendOptionsCommand.Refresh();
        PromptCombiner.OpenCommand.Refresh();
        EditLoopCommand.Refresh();
        SubmitCommand.Refresh();
        RunInNewSessionCommand.Refresh();
        QueueDraftCommand.Refresh();
        DraftOptionsCommand.Refresh();

        if (delegation is not null)
        {
            SendOptions.IsOpen = false;
            PromptCombiner.IsOpen = false;
            PromptEditor.IsOpen = false;
        }

        Raise(nameof(StopTip));
        Chat.BlockReason = BlockReason(state);
        SubmitCommand.Refresh();
        Git.IsLocked = Chat.IsCommitting || state is WorkspaceState.Working or WorkspaceState.Stopping or WorkspaceState.Canceling;
        Raise(nameof(State));
        Raise(nameof(CanHalt));
        Raise(nameof(ShowHaltButtons));
        Raise(nameof(ShowSendButton));
        Raise(nameof(ShowPromptsButton));
        Raise(nameof(ShowPauseButton));
        Raise(nameof(ShowResumeButton));
        RaiseFollowUps();
        Raise(nameof(LoopNext));
        Raise(nameof(IsWorking));
    }

    // What is shown about committing, which hangs on much the same.
    private void RaiseFollowUps()
    {
        Raise(nameof(ShowAutoCommitButton));
    }

    // The input leaves its list before the session is made, so nothing else sends it meanwhile; one that no session could be made for goes back where it was.
    private async Task RunInNewSession(object? parameter)
    {
        if (parameter is not SavedInput { IsReady: true } chosen || delegation is not null || runningInNewSession)
        {
            return;
        }

        runningInNewSession = true;
        Guid main = side?.ParentId ?? Workspace.Id;

        try
        {
            SavedInput? taken = null;

            if (!await Attempt(async () => taken = await connection.TakeSavedInput(Workspace.Id, chosen.Id, CancellationToken.None)))
            {
                Chat.Show(Error!);
                return;
            }

            Chat.IsStoredInputsOpen = false;

            WorkspaceInfo? made = null;

            if (await Attempt(async () =>
            {
                if (SendOptions.PrepareMain is not null && !await SendOptions.PrepareMain(main))
                {
                    throw new RemoteException("The workspace's settings could not be saved.");
                }

                made = await connection.CreateSideSession(main, taken!.Text.ToSessionName(SessionNames?.Invoke() ?? []), SideSessionStart.Files, taken.Text, true, CancellationToken.None);
            }))
            {
                SessionMade?.Invoke(made!);
                return;
            }

            string failure = Error!;

            if (!await Attempt(() => chosen.IsQueued
                ? connection.QueueInput(Workspace.Id, taken!.Text, taken.AutoCommit, CancellationToken.None)
                : connection.SaveInput(Workspace.Id, taken!.Text, taken.AutoCommit, CancellationToken.None)))
            {
                // It is not to be lost, whatever else fails.
                Chat.Input = Chat.Input.Length == 0 ? taken!.Text : $"{taken!.Text}\n{Chat.Input}";
            }

            Chat.Show(failure);
        }
        finally
        {
            runningInNewSession = false;
        }
    }

    // The draft leaves its list first, so nothing else sends it meanwhile; one that could not be queued is a draft again.
    private async Task QueueDraft(object? parameter)
    {
        if (parameter is not SavedInput { IsReady: true, IsQueued: false } chosen || delegation is not null || !queuingDrafts.Add(chosen.Id))
        {
            return;
        }

        try
        {
            SavedInput? taken = null;

            if (!await Attempt(async () => taken = await connection.TakeSavedInput(Workspace.Id, chosen.Id, CancellationToken.None)))
            {
                Chat.IsStoredInputsOpen = false;
                Chat.Show(Error!);
                return;
            }

            bool queued = false;
            await Chat.QueuePrompt(taken!.Text, true, () => queued = true);

            if (!queued && !await Attempt(() => connection.SaveInput(Workspace.Id, taken.Text, taken.AutoCommit, CancellationToken.None)))
            {
                // It is not to be lost, whatever else fails.
                Chat.Input = Chat.Input.Length == 0 ? taken.Text : $"{taken.Text}\n{Chat.Input}";
            }
        }
        finally
        {
            queuingDrafts.Remove(chosen.Id);
        }
    }

    private Task OpenDraftOptions(object? parameter)
    {
        if (parameter is not SavedInput { IsReady: true, IsQueued: false } draft || delegation is not null)
        {
            return Task.CompletedTask;
        }

        return SendOptions.Open([new PromptPart { Text = draft.Text }], parts =>
        {
            // Taken out of what is sent, the draft was not used and stays.
            if (parts.Any(part => part.IsCustom && part.Text.Length > 0))
            {
                _ = DiscardDraft(draft.Id);
            }
        }, null, draft.AutoCommit);
    }

    private async Task DiscardDraft(Guid draftId)
    {
        if (!await Attempt(() => connection.DiscardSavedInput(Workspace.Id, draftId, CancellationToken.None)))
        {
            Chat.Show(Error!);
        }
    }

    // As the send button does with what is typed: at once where the chat takes it, joining work under way, and otherwise with the choices of Send Options.
    private Task SubmitSaved(SavedPrompt prompt) => delegation is not null ? Task.CompletedTask : Chat.BlockReason is not null ? OpenSaved(prompt) : Chat.SendPrompt(prompt.Prompt, false);

    private Task OpenSaved(SavedPrompt prompt) => SendOptions.Open([PromptPart.From(prompt)]);

    private Task OpenCombined(IReadOnlyList<PromptPart> parts) => SendOptions.Open(parts, PromptCombiner.Forget, PromptCombiner.Keep);

    private Task Submit()
    {
        if (IsNoChange)
        {
            return SendOptions.StartChange();
        }

        if (Chat.BlockReason is not null)
        {
            return SendOptions.Open();
        }

        Chat.SendCommand.Execute(null);
        return Task.CompletedTask;
    }

    private string? BlockReason(WorkspaceState state) => delegation is { } task ? $"This workspace runs a task delegated by {task.From}" : state switch
    {
        WorkspaceState.Managing => Chat.IsCommitting ? "Committing the changes, queue what comes next" : "Git is working, wait for it to finish",
        WorkspaceState.Stopping => "Stopping, wait for it to finish",
        WorkspaceState.Canceling => "Cancelling and reverting, wait for it to finish",
        _ => null
    };

    private void Resync()
    {
        // The server refuses what is read of a session that is being set up, integrated or removed; it is read once it is ready.
        if (side is { State: not SideSessionState.Ready })
        {
            missedReconnect = true;
            return;
        }

        _ = ReadState();
        _ = ReadLoop();
        _ = Chat.Resync();
        _ = Scripts.Start();
        _ = Errors.Load();
        _ = Activity.Load();
        _ = Git.Refresh();

        // The server watches one workspace for a connection, which is to be the one on screen.
        if (focused && (layout == ClientLayout.Panels || Tab == WorkspaceTab.Files))
        {
            _ = Files.Start();
        }
    }

    private void Receive(RemoteEvent remoteEvent)
    {
        if (remoteEvent.WorkspaceId != Workspace.Id)
        {
            return;
        }

        if (remoteEvent.Kind == RemoteEventKind.StateChanged && remoteEvent.State is { } state)
        {
            Follow(state);
        }
        else if (remoteEvent.Kind == RemoteEventKind.ErrorsChanged)
        {
            Errors.Receive(remoteEvent);
        }
        else if (remoteEvent.Kind == RemoteEventKind.ActivityChanged)
        {
            Activity.Receive(remoteEvent);
        }
        else if (remoteEvent.Kind == RemoteEventKind.LoopChanged)
        {
            loopHeard++;
            ActiveLoop = remoteEvent.Loop;
            Chat.Notice = remoteEvent.Loop is null ? remoteEvent.Text : null;
        }
    }

    private void Follow(WorkspaceState state)
    {
        forced = state is WorkspaceState.Stopping or WorkspaceState.Canceling ? state : null;
        UpdateState();
    }

    private async Task ReadState()
    {
        try
        {
            Follow(await connection.GetWorkspaceState(Workspace.Id, CancellationToken.None));
        }
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
        }
    }

    private void FollowLoopClock()
    {
        if (activeLoop is null)
        {
            loopClock?.Cancel();
            loopClock = null;
            return;
        }

        if (loopClock is null)
        {
            loopClock = new CancellationTokenSource();
            _ = TickLoopClock(loopClock.Token);
        }
    }

    private async Task TickLoopClock(CancellationToken cancellation)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(1));

        try
        {
            while (await timer.WaitForNextTickAsync(cancellation))
            {
                Raise(nameof(LoopNext));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ReadLoop()
    {
        int heard = ++loopHeard;

        try
        {
            LoopInfo? read = await connection.GetLoop(Workspace.Id, CancellationToken.None);

            // A loop told of while it was read is newer than what was read, and so is what a later read finds, whichever answer comes first.
            if (heard == loopHeard)
            {
                ActiveLoop = read;
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
        }
    }

    private async Task CancelLoop()
    {
        if (!await Attempt(() => connection.CancelLoop(Workspace.Id, activeLoop?.StartedAt, CancellationToken.None)) && Error is { } message)
        {
            Chat.Show(message);
        }
    }

    /// <summary>
    /// Describes when the loop sends its next prompt: after the interval since the last run began, or once the workspace is free when that is later.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The description, or an empty text when no loop runs.</returns>
    public string DescribeNext(DateTimeOffset now)
    {
        if (activeLoop is null)
        {
            return string.Empty;
        }

        bool busy = State != WorkspaceState.Ready;

        if (Chat.IsStopped)
        {
            return Chat.IsPausedByError ? "The loop is paused after an error. It goes on after Resume." : "The loop is paused since the work was stopped. It goes on after Resume.";
        }

        if (Chat.HasLimitPause)
        {
            return "The loop is paused with the AI because a usage window is at or past the max usage window limit. It sends nothing until the AI resumes, and goes on then.";
        }

        if (activeLoop.NextRunAt is not { } next)
        {
            return busy ? "The first prompt is sent when the workspace is free." : "The first prompt is being sent.";
        }

        if (next <= now)
        {
            return busy ? "The next prompt is sent as soon as the workspace is free." : "The next prompt is due now.";
        }

        TimeSpan wait = next - now;
        string span = wait.TotalHours >= 1 ? $"{(int)wait.TotalHours} h {wait.Minutes} min" : wait.TotalMinutes >= 1 ? $"{(int)wait.TotalMinutes} min {wait.Seconds} s" : $"{Math.Max(1, wait.Seconds)} s";
        return busy ? $"The next prompt is sent in {span}, or when the workspace is free if that is later." : $"The next prompt is sent in {span}.";
    }

    private string Shorten(string prompt)
    {
        string line = prompt.ReplaceLineEndings(" ").Trim();
        return line.Length <= 40 ? $"\"{line}\"" : $"\"{line[..40].TrimEnd()}...\"";
    }

    private string Describe(LoopSettings settings) => settings.Condition switch
    {
        LoopCondition.UntilTime => $"until {settings.Until?.ToLocalTime():t}",
        LoopCondition.ForDuration => $"for {(int)TimeSpan.FromSeconds(settings.DurationSeconds ?? 0).TotalHours}:{TimeSpan.FromSeconds(settings.DurationSeconds ?? 0).Minutes:00} h",
        LoopCondition.Runs => $"{settings.Runs} runs in all",
        LoopCondition.UntilWindow => $"until {settings.Window} reaches {settings.Percent:0.#}%",
        _ => "until cancelled"
    };

    private async Task Halt(Func<Guid, CancellationToken, Task> action)
    {
        if (!await Attempt(() => action(Workspace.Id, CancellationToken.None)) && Error is { } message)
        {
            Chat.Show(message);
        }
    }

    private async Task RunScript(string path)
    {
        Tab = WorkspaceTab.Script;
        await Scripts.Run(path);
    }

    private void RaiseLayout()
    {
        Raise(nameof(ShowFilesPanel));
        Raise(nameof(ShowChatPanel));
        Raise(nameof(ShowChatView));
        Raise(nameof(ShowScriptView));
        Raise(nameof(ShowActivityView));
        Raise(nameof(ShowHistoryView));
        Raise(nameof(ShowContentPanel));
        Raise(nameof(ShowSeparators));
    }
}
