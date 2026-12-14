namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The main screen: the workspace list organized as a tree of groups, the focused workspace, and the dialogs that rename, delete or create things.
/// </summary>
internal sealed class HomeViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HomeViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="layout">How a focused workspace lays out its conversation and files.</param>
    /// <param name="drafts">Where the text typed in each workspace's message box is kept, or <see langword="null" /> to keep none.</param>
    /// <param name="chime">Plays the ding when a workspace becomes ready again, or <see langword="null" /> for silence.</param>
    /// <param name="time">The clock that times how long a workspace was busy, or <see langword="null" /> for the system clock.</param>
    /// <param name="notifier">Tells the user outside the app that a workspace they gave work to is ready, or <see langword="null" /> for no notifications.</param>
    /// <param name="keeper">Keeps the app alive while work this client gave a workspace runs, or <see langword="null" /> when the app is not stopped in the background.</param>
    /// <param name="recorder">Records speech for voice input, or <see langword="null" /> when this client cannot record.</param>
    /// <param name="newWindow">Opens another window of the app as a process of its own, or <see langword="null" /> when this client cannot, which hides the button.</param>
    /// <param name="update">Offers an update of the client and the server, or <see langword="null" /> when none is offered.</param>
    /// <param name="preferences">Where display choices such as numbered markdown sections are kept, or <see langword="null" /> to keep none.</param>
    public HomeViewModel(IServerConnection connection, ClientLayout layout = ClientLayout.Tabs, IDraftStore? drafts = null, IChime? chime = null, TimeProvider? time = null, IReadyNotifier? notifier = null, IWorkKeeper? keeper = null, IVoiceRecorder? recorder = null, INewWindow? newWindow = null, UpdateViewModel? update = null, IViewPreferences? preferences = null)
    {
        Update = update;
        this.recorder = recorder;
        this.newWindow = newWindow;
        this.notifier = notifier;
        this.keeper = keeper;
        this.chime = chime;
        this.time = time ?? TimeProvider.System;
        this.connection = connection;
        this.layout = layout;
        this.drafts = drafts;
        this.preferences = preferences;
        connection.Lost += Lose;
        connection.Reconnected += Return;
        connection.EventReceived += Receive;
        Usage = new UsageViewModel(connection);
        Resources = new ResourcesViewModel(connection) { IsSectionShown = false };
        Resources.Updated += RefreshBadges;
        SettingsTabs.PropertyChanged += (_, _) => Resources.IsExpanded = SettingsTabs.Selected == "Status";
        Sessions = new SessionsViewModel(connection);
        Sessions.Failed += message => active?.Chat.Show(message);
        Sessions.Discarding += Disarm;
        Sessions.Chosen += id => ShowSession(id);
        Sessions.ChangesRequested += id =>
        {
            if (ShowSession(id))
            {
                _ = active!.ShowSessionChanges();
            }
        };
        Sessions.Made += made => Await(made, false);
        ToggleUsageCommand = new AsyncCommand(_ =>
        {
            IsUsageOpen = !isUsageOpen;
            return Task.CompletedTask;
        });
        ToggleNotifyCommand = new AsyncCommand(_ =>
        {
            ToggleNotify();
            return Task.CompletedTask;
        });
        ToggleDrawerCommand = new AsyncCommand(_ =>
        {
            IsDrawerOpen = !isDrawerOpen;
            return Task.CompletedTask;
        });
        NewWorkspaceCommand = new AsyncCommand(_ =>
        {
            NewWorkspaceRequested?.Invoke();
            return Task.CompletedTask;
        });
        EnvironmentCommand = new AsyncCommand(_ =>
        {
            EnvironmentRequested?.Invoke();
            return Task.CompletedTask;
        });
        NewWindowCommand = new AsyncCommand(_ => OpenNewWindow());
        ChangeServerCommand = new AsyncCommand(_ =>
        {
            ChangeServerRequested?.Invoke();
            return Task.CompletedTask;
        });
        BeginStopCommand = new AsyncCommand(_ => Begin(EditMode.StopWork, string.Empty), () => active?.CanHalt ?? false);
        ConfirmHaltCommand = new AsyncCommand(_ => Halt());
        MoveWorkspaceToFolderCommand = new AsyncCommand(
            async _ =>
            {
                if (selected is not null && (active is null || await active.Settings.Apply()))
                {
                    MoveWorkspaceRequested?.Invoke(selected);
                }
            },
            () => CanChangeSelected);
        BeginRenameCommand = new AsyncCommand(_ => BeginRename(selected), () => CanChangeSelected);
        ConfirmRenameCommand = new AsyncCommand(_ => Rename());
        BeginDeleteCommand = new AsyncCommand(_ => BeginDelete(selected), () => CanEditSelected);
        ConfirmDeleteCommand = new AsyncCommand(_ => Delete());
        BeginNewGroupCommand = new AsyncCommand(_ => BeginNewGroup());
        ConfirmNewGroupCommand = new AsyncCommand(_ => CreateGroup());
        BeginRenameGroupCommand = new AsyncCommand(group => Begin(EditMode.RenameGroup, (group as WorkspaceGroup)?.Name ?? string.Empty, group as WorkspaceGroup));
        ConfirmRenameGroupCommand = new AsyncCommand(_ => RenameGroup());
        BeginDeleteGroupCommand = new AsyncCommand(group => Begin(EditMode.DeleteGroup, string.Empty, group as WorkspaceGroup));
        ConfirmDeleteGroupCommand = new AsyncCommand(_ => DeleteGroup());
        ShowTopRowCommand = new AsyncCommand(entry => ShowTopRow(entry as DrawerEntry), null, false);
        BeginRenameEntryCommand = new AsyncCommand(entry => entry is DrawerEntry { Group: { } group } ? Begin(EditMode.RenameGroup, group.Name, group) : BeginRename((entry as DrawerEntry)?.Workspace));
        BeginMoveEntryCommand = new AsyncCommand(entry => entry is DrawerEntry { Group: { } group } ? BeginMove(EditMode.MoveGroup, null, group) : BeginMove(EditMode.MoveWorkspace, (entry as DrawerEntry)?.Workspace, null));
        BeginDeleteEntryCommand = new AsyncCommand(entry => entry is DrawerEntry { Group: { } group } ? Begin(EditMode.DeleteGroup, string.Empty, group) : BeginDelete((entry as DrawerEntry)?.Workspace));
        ConfirmMoveCommand = new AsyncCommand(_ => Move());
        ShiftGroupUpCommand = new AsyncCommand(group => Shift(group as WorkspaceGroup, -1));
        ShiftGroupDownCommand = new AsyncCommand(group => Shift(group as WorkspaceGroup, 1));
        CancelEditCommand = new AsyncCommand(_ =>
        {
            EditMode = EditMode.None;
            Error = null;
            return Task.CompletedTask;
        });
    }

    private readonly IServerConnection connection;

    private readonly ClientLayout layout;

    private readonly IDraftStore? drafts;

    private readonly IViewPreferences? preferences;

    private readonly IVoiceRecorder? recorder;

    private readonly INewWindow? newWindow;

    private readonly IChime? chime;

    private readonly IReadyNotifier? notifier;

    private readonly IWorkKeeper? keeper;

    private readonly TimeProvider time;

    private readonly TimeSpan minimumBusy = TimeSpan.FromSeconds(2);

    private bool isUsageOpen;

    private readonly List<WorkspaceInfo> workspaces = [];

    private readonly List<WorkspaceInfo> sideSessions = [];

    private bool isMergeDenied;

    private readonly Dictionary<Guid, Guid> shownSessions = [];

    private Guid? awaited;

    // Sessions made here with a first task, which the user is told about once it is done, whatever is on screen by then.
    private readonly HashSet<Guid> tasked = [];

    private readonly List<WorkspaceGroup> groups = [];

    private readonly HashSet<Guid> expanded = [];

    private readonly HashSet<Guid> busy = [];

    private readonly Dictionary<Guid, ResourceBadge> badges = [];

    private readonly Dictionary<Guid, bool> busyHeard = [];

    private readonly Dictionary<Guid, bool> loopingHeard = [];

    private readonly Dictionary<Guid, bool> waitingHeard = [];

    // How many reads of the workspace list are under way.
    private int listing;

    // The workspaces that finished and that no client has had on screen since, with when each did.
    private readonly Dictionary<Guid, DateTimeOffset> finished = [];

    private readonly Dictionary<Guid, DateTimeOffset?> finishedHeard = [];

    private bool isOnScreen = true;

    private bool isInFront = true;

    // The list is being set up again, with the drawer closed for a moment although the user never saw behind it.
    private bool arranging;

    private readonly HashSet<Guid> looping = [];

    private readonly HashSet<Guid> waiting = [];

    private readonly Dictionary<Guid, WorkspaceDelegation> delegations = [];

    private readonly List<SwarmTaskInfo> swarmTasks = [];

    // The entries of the activity the user was told need attention, each of which is told once.
    private readonly HashSet<Guid> attended = [];

    private readonly HashSet<Guid> followed = [];

    private readonly HashSet<Guid> held = [];

    private bool refreshingSwarm;

    private bool refreshSwarmAgain;

    private readonly Dictionary<Guid, WorkspaceViewModel> opened = [];

    private WorkspaceInfo? selected;

    private WorkspaceViewModel? active;

    private DrawerEntry? selectedEntry;

    private EditMode editMode;

    private WorkspaceGroup? editingGroup;

    private WorkspaceInfo? editingWorkspace;

    private GroupChoice? destination;

    private bool building;

    private bool isDrawerOpen;

    private bool isOffline;

    private bool refreshing;

    private bool refreshAgain;

    private string renameText = string.Empty;

    private string filter = string.Empty;

    private bool deleteFolder = true;

    /// <summary>
    /// Raised when the user asks to create a workspace.
    /// </summary>
    public event Action? NewWorkspaceRequested;

    /// <summary>
    /// Raised when the user opens the environment settings of the server's AI.
    /// </summary>
    public event Action? EnvironmentRequested;

    /// <summary>
    /// Raised with the selected workspace when the user asks to move it to another folder.
    /// </summary>
    public event Action<WorkspaceInfo>? MoveWorkspaceRequested;

    /// <summary>
    /// Raised when the user asks to connect to a different server.
    /// </summary>
    public event Action? ChangeServerRequested;

    /// <summary>
    /// Gets the drawer rows: the group tree flattened in display order. Within the top level and within each group the groups come first, in their manual order, and then the workspaces: the working ones first, then the ones a loop runs in, and among each the one whose AI session was loaded last first. Groups start collapsed, and the groups holding a workspace that gets focused open so that it shows.
    /// </summary>
    public ObservableCollection<DrawerEntry> Entries { get; } = [];

    /// <summary>
    /// Gets the rows of the completed section, the first above the tree: every workspace that finished and that no client has had on screen since, wherever in the tree it is, the one that finished last first. The tree keeps its rows of them too. The filter narrows the section like the tree.
    /// </summary>
    public ObservableCollection<DrawerEntry> Completed { get; } = [];

    /// <summary>
    /// Gets the rows of the running section, between the completed one and the tree: every working workspace, wherever in the tree it is, also in a group that is closed, in the order the tree has them among their own: those a loop runs in first, and among each the one whose AI session was loaded last first. The tree keeps its rows of them too. The filter narrows the section like the tree.
    /// </summary>
    public ObservableCollection<DrawerEntry> Running { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the completed section shows, which it does while it has rows.
    /// </summary>
    public bool HasCompleted => Completed.Count > 0;

    /// <summary>
    /// Gets a value indicating whether the running section shows, which it does while it has rows.
    /// </summary>
    public bool HasRunning => Running.Count > 0;

    /// <summary>
    /// Gets a value indicating whether either section above the tree shows.
    /// </summary>
    public bool HasTopSections => HasCompleted || HasRunning;

    /// <summary>
    /// Gets or sets a value indicating whether this is the screen that shows, rather than one that covers it.
    /// </summary>
    public bool IsOnScreen
    {
        get => isOnScreen;
        set
        {
            isOnScreen = value;
            LookAtFocused();
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the app is the one the user looks at: its window is the active one, or on a phone it is in front.
    /// </summary>
    public bool IsInFront
    {
        get => isInFront;
        set
        {
            isInFront = value;
            LookAtFocused();
        }
    }

    /// <summary>
    /// Gets or sets the text the drawer is filtered by: only workspaces whose name or folder contains it show, with the groups that hold them or whose name contains it (everything in such a group shows). Groups are all open while it is set.
    /// </summary>
    public string Filter
    {
        get => filter;
        set
        {
            if (Set(ref filter, value ?? string.Empty))
            {
                BuildEntries();
            }
        }
    }

    private bool IsFiltering => !string.IsNullOrWhiteSpace(filter);

    /// <summary>
    /// Gets or sets the tapped drawer row; tapping a workspace focuses it and tapping a group expands or collapses it.
    /// </summary>
    public DrawerEntry? SelectedEntry
    {
        get => selectedEntry;
        set
        {
            if (!building && value is not null)
            {
                AfterSelection(() => Tap(value));
            }
        }
    }

    /// <summary>
    /// Gets or sets how a tap on a drawer row is acted on: at once, unless a view puts it off until its list has finished selecting the row, since the rows must not change while it does.
    /// </summary>
    public Action<Action> AfterSelection { get; set; } = action => action();

    /// <summary>
    /// Gets the usage limits of the AI service of the focused workspace.
    /// </summary>
    public UsageViewModel Usage { get; }

    /// <summary>
    /// Gets the dropdown that switches between servers, shown in the drawer, or <see langword="null" /> when the client keeps a single connection.
    /// </summary>
    public ServerSwitcherViewModel? Switcher { get; init; }

    /// <summary>
    /// Gets a value indicating whether the drawer shows the dropdown of servers.
    /// </summary>
    public bool HasSwitcher => Switcher is not null;

    /// <summary>
    /// Gets a value indicating whether the connection is a guest's, which reaches one workspace and shows none of the controls that change settings, workspaces, servers or keys.
    /// </summary>
    public bool IsGuest => connection.Guest is not null;

    /// <summary>
    /// Gets a value indicating whether the controls that manage workspaces and settings show, which they do not for a guest.
    /// </summary>
    public bool CanManage => connection.Guest is null;

    /// <summary>
    /// Gets a value indicating whether the button for the sessions of the workspace shows.
    /// </summary>
    public bool HasSessionsButton => HasSelection;

    /// <summary>
    /// Gets a value indicating whether the drawer offers to change the shown server, which a shared workspace has none to change.
    /// </summary>
    public bool CanChangeServer => HasSwitcher && CanManage;

    /// <summary>
    /// Gets what the workspaces take of the server's computer, which the workspace settings show for the focused workspace and the workspace list for the working ones.
    /// </summary>
    public ResourcesViewModel Resources { get; }

    /// <summary>
    /// Gets the tabs of the workspace settings, which stay as they are from one workspace to another.
    /// </summary>
    public SettingsTabsViewModel SettingsTabs { get; } = new("General");

    /// <summary>
    /// Gets the sessions of the selected workspace.
    /// </summary>
    public SessionsViewModel Sessions { get; }

    /// <summary>
    /// Gets a value indicating whether a side session of the selected workspace is on screen.
    /// </summary>
    public bool IsSideSession => active?.IsSideSession ?? false;

    /// <summary>
    /// Gets a value indicating whether the main session of the selected workspace is on screen.
    /// </summary>
    public bool IsMainSession => !IsSideSession;

    /// <summary>
    /// Gets a value indicating whether the marker of a side session shows, which a pending change does not have.
    /// </summary>
    public bool ShowSideMarker => IsSideSession && active?.Workspace.Side?.Title is null;

    /// <summary>
    /// Gets a value indicating whether the selected workspace can be renamed, moved or sandboxed, which an isolated one cannot.
    /// </summary>
    public bool CanRelocate => selected?.IsIsolated != true;

    /// <summary>
    /// Gets a value indicating whether the server cannot fully sandbox an AI.
    /// </summary>
    public bool IsSandboxPartial { get; private set; }

    /// <summary>
    /// Gets the command that shows or hides the usage limits.
    /// </summary>
    public AsyncCommand ToggleUsageCommand { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the usage limits are showing.
    /// </summary>
    public bool IsUsageOpen
    {
        get => isUsageOpen;
        set => Set(ref isUsageOpen, value);
    }

    /// <summary>
    /// Gets or sets the focused workspace; setting it switches to that workspace.
    /// </summary>
    public WorkspaceInfo? Selected
    {
        get => selected;
        set
        {
            if (!Set(ref selected, value))
            {
                return;
            }

            IsDrawerOpen = false;
            Raise(nameof(IsDrawerOpen));
            Resources.IsListed = IsDrawerOpen;
            IsUsageOpen = false;
            EditMode = EditMode.None;
            _ = active?.Settings.Apply();

            if (value is not null)
            {
                ForgetUnshowable(value);
            }

            Resources.Workspace = value?.Id;
            Active = value is null ? null : Open(Shown(value));
            BeginStopCommand.Refresh();
            _ = Active?.Focus();
            _ = Usage.Show(value?.Service);

            Raise(nameof(HasSelection));
            Raise(nameof(HasSessionsButton));
            RaiseSession();
            RefreshSessions();

            if (value is not null && ExpandAround(value))
            {
                BuildEntries();
            }

            BuildTopSections();
            LookAtFocused();
            SyncSelectedEntry();
            BeginRenameCommand.Refresh();
            MoveWorkspaceToFolderCommand.Refresh();
            BeginDeleteCommand.Refresh();
        }
    }

    /// <summary>
    /// Gets the view model of the focused workspace.
    /// </summary>
    public WorkspaceViewModel? Active
    {
        get => active;
        private set
        {
            WorkspaceViewModel? before = active;

            if (Set(ref active, value))
            {
                if (before is not null)
                {
                    before.Blur();
                    // What is open about the workspace that goes is closed with it.
                    before.PromptCombiner.IsOpen = false;
                    before.PromptEditor.IsOpen = false;
                    before.SendOptions.IsOpen = false;
                    before.LoopEditor.IsOpen = false;
                }

                Resources.IsSectionShown = value?.ShowSettings ?? false;

                if (value is { Settings.HasSessionSettings: false } && SettingsTabs.Selected == "Guests")
                {
                    SettingsTabs.Selected = "General";
                }

                Raise(nameof(IsAiWorking));
                Raise(nameof(IsWorking));
                RaiseNotify();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the button that turns the ready notification on and off shows: the app can notify, and the focused workspace has work that is not over, being busy, looping, having more to come by itself, waiting for the local AI or for tasks it delegated, or its notification is on.
    /// </summary>
    public bool CanNotify => notifier is not null && active is { } view && (view.NotifyWhenReady || view.State != WorkspaceState.Ready || view.IsLooping || view.HasMoreToCome || HasTasksUnderWay(view.Workspace.Id));

    /// <summary>
    /// Gets a value indicating whether the user is told once the work of the focused workspace is over.
    /// </summary>
    public bool IsNotifying => active?.NotifyWhenReady ?? false;

    /// <summary>
    /// Gets what the notification button says it does.
    /// </summary>
    public string NotifyTip => IsNotifying ? "You will be notified when this workspace is ready. Press to turn the notification off." : "Notify me when this workspace is ready";

    /// <summary>
    /// Gets the command that turns the ready notification of the focused workspace on or off.
    /// </summary>
    public AsyncCommand ToggleNotifyCommand { get; }

    /// <summary>
    /// Gets a value indicating whether the AI is working in the focused workspace.
    /// </summary>
    public bool IsAiWorking => active?.IsAiWorking ?? false;

    /// <summary>
    /// Gets a value indicating whether the focused workspace is busy (the AI works or git runs), which turns the header blue.
    /// </summary>
    public bool IsWorking => active?.IsWorking ?? false;

    /// <summary>
    /// Gets a value indicating whether the client is the desktop one, which has its own window controls and offers the workspace folder on the machine.
    /// </summary>
    public bool IsDesktop => layout == ClientLayout.Panels;

    /// <summary>
    /// Gets the width of the header cell on each side of the title, which the desktop client widens for the window controls.
    /// </summary>
    public GridLength HeaderSide => new(layout == ClientLayout.Panels ? 250 : 76);

    /// <summary>
    /// Gets a value indicating whether the focused workspace can be renamed or deleted: it is focused, shows its main session and is <see cref="WorkspaceState.Ready" />.
    /// </summary>
    public bool CanEditSelected => selected is not null && !IsSideSession && (active?.State ?? WorkspaceState.Ready) == WorkspaceState.Ready;

    /// <summary>
    /// Gets a value indicating whether the focused workspace can be renamed or moved: <see cref="CanEditSelected" />, and it runs no task another server delegated, which still lets it be deleted.
    /// </summary>
    public bool CanChangeSelected => CanEditSelected && active?.Delegation is null;

    /// <summary>
    /// Gets what stopping the work of a delegated workspace means, or <see langword="null" /> for any other workspace.
    /// </summary>
    public string? StopNote => active?.Delegation is { } task ? $"This cancels the task delegated by {task.From}, which is told." : null;

    /// <summary>
    /// Gets a value indicating whether <see cref="StopNote" /> has something to say.
    /// </summary>
    public bool HasStopNote => StopNote is not null;

    /// <summary>
    /// Gets a value indicating whether a workspace is focused.
    /// </summary>
    public bool HasSelection => selected is not null;

    /// <summary>
    /// Gets a value indicating whether the connection to the server is lost and being reopened, which the header says.
    /// </summary>
    public bool IsOffline
    {
        get => isOffline;
        private set
        {
            if (Set(ref isOffline, value))
            {
                Raise(nameof(Title));
            }
        }
    }

    /// <summary>
    /// Gets the header text: the name of the focused workspace, with that of the side session on screen, and a note while the server is out of reach.
    /// </summary>
    public string Title => (selected is null ? "Auto Remote" : sideSessions.FirstOrDefault(session => session.Id == active?.Workspace.Id) is { Side.Title: null } shown ? shown.Name : selected.Name) + (isOffline ? " (reconnecting…)" : string.Empty);

    /// <summary>
    /// Gets or sets a value indicating whether the workspace list drawer is open. It is always open while no workspace is.
    /// </summary>
    public bool IsDrawerOpen
    {
        get => isDrawerOpen || selected is null;
        set
        {
            if (Set(ref isDrawerOpen, value))
            {
                Resources.IsListed = value;
                LookAtFocused();
            }
        }
    }

    /// <summary>
    /// Gets the dialog showing now.
    /// </summary>
    public EditMode EditMode
    {
        get => editMode;
        private set
        {
            if (Set(ref editMode, value))
            {
                Raise(nameof(IsRenaming));
                Raise(nameof(IsDeleting));
                Raise(nameof(IsCreatingGroup));
                Raise(nameof(IsRenamingGroup));
                Raise(nameof(IsDeletingGroup));
                Raise(nameof(IsMovingWorkspace));
                Raise(nameof(IsMovingGroup));
                Raise(nameof(IsMoving));
                Raise(nameof(IsEditing));
                Raise(nameof(IsHalting));
                Raise(nameof(IsStoppingWork));
                Raise(nameof(StopNote));
                Raise(nameof(HasStopNote));
                Raise(nameof(CancelEditText));
                Raise(nameof(NeedsName));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the workspace rename dialog is showing.
    /// </summary>
    public bool IsRenaming => editMode == EditMode.RenameWorkspace;

    /// <summary>
    /// Gets a value indicating whether the workspace delete confirmation is showing.
    /// </summary>
    public bool IsDeleting => editMode == EditMode.DeleteWorkspace;

    /// <summary>
    /// Gets a value indicating whether the new group dialog is showing.
    /// </summary>
    public bool IsCreatingGroup => editMode == EditMode.NewGroup;

    /// <summary>
    /// Gets a value indicating whether the group rename dialog is showing.
    /// </summary>
    public bool IsRenamingGroup => editMode == EditMode.RenameGroup;

    /// <summary>
    /// Gets a value indicating whether the group delete confirmation is showing.
    /// </summary>
    public bool IsDeletingGroup => editMode == EditMode.DeleteGroup;

    /// <summary>
    /// Gets a value indicating whether the dialog for moving a workspace is showing.
    /// </summary>
    public bool IsMovingWorkspace => editMode == EditMode.MoveWorkspace;

    /// <summary>
    /// Gets a value indicating whether the dialog for moving a group is showing.
    /// </summary>
    public bool IsMovingGroup => editMode == EditMode.MoveGroup;

    /// <summary>
    /// Gets a value indicating whether a move dialog is showing.
    /// </summary>
    public bool IsMoving => editMode is EditMode.MoveWorkspace or EditMode.MoveGroup;

    /// <summary>
    /// Gets a value indicating whether the question whether to stop the work is showing.
    /// </summary>
    public bool IsHalting => editMode == EditMode.StopWork;

    /// <summary>
    /// Gets a value indicating whether the question whether to stop the work, keeping what it did, is showing.
    /// </summary>
    public bool IsStoppingWork => editMode == EditMode.StopWork;

    /// <summary>
    /// Gets the label of the button that closes the showing dialog without doing anything.
    /// </summary>
    public string CancelEditText => IsHalting ? "Keep Working" : "Cancel";

    /// <summary>
    /// Gets a value indicating whether any dialog is showing.
    /// </summary>
    public bool IsEditing => editMode != EditMode.None;

    /// <summary>
    /// Gets a value indicating whether the showing dialog has a name box.
    /// </summary>
    public bool NeedsName => editMode is EditMode.RenameWorkspace or EditMode.NewGroup or EditMode.RenameGroup;

    /// <summary>
    /// Gets the choice of the group the new group is created in.
    /// </summary>
    public GroupPickerViewModel NewGroupParent { get; } = new();

    /// <summary>
    /// Gets the name of what the rename, move or delete dialog is about: the workspace or the group.
    /// </summary>
    public string EditedName => editingWorkspace?.Name ?? editingGroup?.Name ?? string.Empty;

    /// <summary>
    /// Gets a value indicating whether the workspace the dialog is about has side sessions, which go when it is deleted.
    /// </summary>
    public bool HasEditedSideSessions => editingWorkspace is { } edited && sideSessions.Any(session => session.Side!.ParentId == edited.Id);

    /// <summary>
    /// Gets a value indicating whether the workspace the dialog is about runs in its own virtual machine.
    /// </summary>
    public bool IsEditedIsolated => editingWorkspace?.IsIsolated == true;

    /// <summary>
    /// Gets the places the move dialog offers, starting with the top level.
    /// </summary>
    public ObservableCollection<GroupChoice> Destinations { get; } = [];

    /// <summary>
    /// Gets or sets the place chosen in the move dialog.
    /// </summary>
    public GroupChoice? Destination
    {
        get => destination;
        set => Set(ref destination, value);
    }

    /// <summary>
    /// Gets or sets the name typed in the showing dialog.
    /// </summary>
    public string RenameText
    {
        get => renameText;
        set => Set(ref renameText, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether deleting the workspace also deletes its folder.
    /// </summary>
    public bool DeleteFolder
    {
        get => deleteFolder;
        set => Set(ref deleteFolder, value);
    }

    /// <summary>
    /// Gets the command that opens or closes the workspace drawer.
    /// </summary>
    public AsyncCommand ToggleDrawerCommand { get; }

    /// <summary>
    /// Gets the command that asks for a new workspace.
    /// </summary>
    public AsyncCommand NewWorkspaceCommand { get; }

    /// <summary>
    /// Gets the command that opens the environment settings of the server's AI.
    /// </summary>
    public AsyncCommand EnvironmentCommand { get; }

    /// <summary>
    /// Gets the command that asks to change server.
    /// </summary>
    public AsyncCommand ChangeServerCommand { get; }

    /// <summary>
    /// Gets the update of the client and the server that is offered next to the workspaces button, or <see langword="null" /> when none is.
    /// </summary>
    public UpdateViewModel? Update { get; }

    /// <summary>
    /// Gets a value indicating whether this client can open another window of the app, which shows the button for it.
    /// </summary>
    public bool CanOpenNewWindow => newWindow is not null;

    /// <summary>
    /// Gets the command that opens another window of the app as a process of its own.
    /// </summary>
    public AsyncCommand NewWindowCommand { get; }

    /// <summary>
    /// Gets the command that asks whether to stop the work in the focused workspace at once, keeping what it did.
    /// </summary>
    public AsyncCommand BeginStopCommand { get; }

    /// <summary>
    /// Gets the command that does what the showing stop or cancel question asks.
    /// </summary>
    public AsyncCommand ConfirmHaltCommand { get; }

    /// <summary>
    /// Gets the command that opens the workspace rename dialog.
    /// </summary>
    public AsyncCommand BeginRenameCommand { get; }

    /// <summary>
    /// Gets the command that opens the screen that moves the selected workspace to another folder.
    /// </summary>
    public AsyncCommand MoveWorkspaceToFolderCommand { get; }

    /// <summary>
    /// Gets the command that applies the workspace rename.
    /// </summary>
    public AsyncCommand ConfirmRenameCommand { get; }

    /// <summary>
    /// Gets the command that opens the workspace delete confirmation.
    /// </summary>
    public AsyncCommand BeginDeleteCommand { get; }

    /// <summary>
    /// Gets the command that deletes the workspace.
    /// </summary>
    public AsyncCommand ConfirmDeleteCommand { get; }

    /// <summary>
    /// Gets the command that opens the new group dialog, where the group it is created in is chosen.
    /// </summary>
    public AsyncCommand BeginNewGroupCommand { get; }

    /// <summary>
    /// Gets the command that creates the group.
    /// </summary>
    public AsyncCommand ConfirmNewGroupCommand { get; }

    /// <summary>
    /// Gets the command that opens the group rename dialog for the group passed as its parameter.
    /// </summary>
    public AsyncCommand BeginRenameGroupCommand { get; }

    /// <summary>
    /// Gets the command that applies the group rename.
    /// </summary>
    public AsyncCommand ConfirmRenameGroupCommand { get; }

    /// <summary>
    /// Gets the command that opens the group delete confirmation for the group passed as its parameter.
    /// </summary>
    public AsyncCommand BeginDeleteGroupCommand { get; }

    /// <summary>
    /// Gets the command that deletes the group.
    /// </summary>
    public AsyncCommand ConfirmDeleteGroupCommand { get; }

    /// <summary>
    /// Gets the command that focuses the workspace of the row of the running section passed as its parameter and closes the drawer, also when it is the focused one.
    /// </summary>
    public AsyncCommand ShowTopRowCommand { get; }

    /// <summary>
    /// Gets the command that opens the rename dialog for the workspace or group of a drawer row; the parameter is the row.
    /// </summary>
    public AsyncCommand BeginRenameEntryCommand { get; }

    /// <summary>
    /// Gets the command that opens the dialog for moving the workspace or group of a drawer row into another group or to the top level; the parameter is the row.
    /// </summary>
    public AsyncCommand BeginMoveEntryCommand { get; }

    /// <summary>
    /// Gets the command that asks to confirm deleting the workspace or group of a drawer row; the parameter is the row.
    /// </summary>
    public AsyncCommand BeginDeleteEntryCommand { get; }

    /// <summary>
    /// Gets the command that applies the move.
    /// </summary>
    public AsyncCommand ConfirmMoveCommand { get; }

    /// <summary>
    /// Gets the command that moves the group passed as its parameter up among the groups with the same parent.
    /// </summary>
    public AsyncCommand ShiftGroupUpCommand { get; }

    /// <summary>
    /// Gets the command that moves the group passed as its parameter down among the groups with the same parent.
    /// </summary>
    public AsyncCommand ShiftGroupDownCommand { get; }

    /// <summary>
    /// Gets the command that closes the showing dialog.
    /// </summary>
    public AsyncCommand CancelEditCommand { get; }

    /// <summary>
    /// Tells whether the server of this screen has a workspace or side session.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if the workspace is known.</returns>
    public bool Knows(Guid id) => Workspace(id) is not null;

    /// <summary>
    /// Brings a workspace to the front, as opening its notification does: it is focused with the drawer and any dialog closed, and the workspaces are read again when it is not known yet.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>A task that completes once the workspace is shown.</returns>
    public async Task Show(Guid id)
    {
        if (workspaces.FirstOrDefault(workspace => workspace.Id == MainOf(id)) is { } known)
        {
            Selected = known;
            ShowSession(id);
            EditMode = EditMode.None;
            IsDrawerOpen = false;
        }
        else
        {
            WorkspaceCatalog? catalog = null;

            // A notification can outlive what it is about, which then leaves the screen as it is.
            if (await Attempt(async () => catalog = await List()) && catalog!.Workspaces.Concat(catalog.Sessions).Any(workspace => workspace.Id == id))
            {
                await Start(id, false);
            }
        }

        Sessions.IsOpen = false;
    }

    // The main workspace of what the identifier names, which is itself unless it names a side session.
    private Guid MainOf(Guid id) => sideSessions.FirstOrDefault(session => session.Id == id)?.Side!.ParentId ?? id;

    // The session of a workspace that is on screen when it is selected.
    private WorkspaceInfo Shown(WorkspaceInfo workspace) => shownSessions.TryGetValue(workspace.Id, out Guid id) && sideSessions.FirstOrDefault(session => session.Id == id) is { Side.State: SideSessionState.Ready } side ? side : workspace;

    private bool ShowSession(Guid id)
    {
        if (selected is null || MainOf(id) != selected.Id)
        {
            return false;
        }

        if (id == selected.Id)
        {
            shownSessions.Remove(selected.Id);
        }
        else if (sideSessions.Any(session => session.Id == id && session.Side!.State == SideSessionState.Ready))
        {
            shownSessions[selected.Id] = id;
        }
        else
        {
            return false;
        }

        awaited = null;
        Swap();
        RefreshSessions();
        return true;
    }

    // Main shown in the place of a session that cannot be shown stays, rather than giving way to it again later.
    private void ForgetUnshowable(WorkspaceInfo workspace)
    {
        if (shownSessions.ContainsKey(workspace.Id) && Shown(workspace).Id == workspace.Id)
        {
            shownSessions.Remove(workspace.Id);
        }
    }

    // Work that is thrown away does not end in a notification that it is ready.
    private void Disarm(Guid id)
    {
        tasked.Remove(id);

        if (opened.TryGetValue(id, out WorkspaceViewModel? view))
        {
            view.NotifyWhenReady = false;
        }

        keeper?.Release(id);
        notifier?.Clear(id);
    }

    // The server sends a first task once the session is set up, and the user is told when it is done as for one typed here.
    private void FollowTasks()
    {
        foreach (Guid id in tasked.ToList())
        {
            if (sideSessions.FirstOrDefault(session => session.Id == id) is not { Side.State: not SideSessionState.Deleting } session)
            {
                Disarm(id);
            }
            else if (session.Side.State == SideSessionState.Ready)
            {
                tasked.Remove(id);

                if (session.Side.Error is null)
                {
                    Open(session).NotifyWhenReady = true;
                }
                else
                {
                    keeper?.Release(id);
                }
            }
        }
    }

    // Puts the view of the session that is to be on screen there, when it is not already.
    private void Swap()
    {
        if (selected is null || Shown(selected) is not { } wanted || active?.Workspace.Id == wanted.Id)
        {
            return;
        }

        _ = active?.Settings.Apply();
        EditMode = EditMode.None;
        Active = Open(wanted);
        BeginStopCommand.Refresh();
        _ = Active!.Focus();
        RaiseSession();
    }

    private void RaiseSession()
    {
        Raise(nameof(Title));
        Raise(nameof(IsSideSession));
        Raise(nameof(IsMainSession));
        Raise(nameof(ShowSideMarker));
        Raise(nameof(CanRelocate));
        BeginRenameCommand.Refresh();
        MoveWorkspaceToFolderCommand.Refresh();
        BeginDeleteCommand.Refresh();
    }

    // A new session is switched to as soon as it is set up, unless the user went somewhere else in the meantime.
    private void Await(WorkspaceInfo made, bool hasTask)
    {
        if (hasTask)
        {
            tasked.Add(made.Id);
            keeper?.Hold(made.Id, made.Name);
        }

        if (selected is not null && made.Side?.ParentId == selected.Id)
        {
            awaited = made.Id;
        }

        // The list may have said by now that the session is set up.
        if (sideSessions.Any(session => session.Id == made.Id))
        {
            FollowTasks();
            ShowAwaited();
        }
    }

    private void ShowAwaited()
    {
        if (awaited is not { } wanted || sideSessions.FirstOrDefault(session => session.Id == wanted) is not { Side.State: SideSessionState.Ready } ready)
        {
            return;
        }

        awaited = null;

        // Choosing a session meanwhile ends the wait, so only another workspace is left to look out for. The list would cover the session that was just made.
        if (selected?.Id == ready.Side.ParentId && ShowSession(ready.Id))
        {
            Sessions.IsOpen = false;
        }
    }

    private void RefreshSessions()
    {
        if (selected is null)
        {
            Sessions.Show(null, []);
            return;
        }

        bool simple = (Workspace(selected.Id) ?? selected).Tracking == TrackingMode.Simple;
        Sessions.IsSimple = simple;
        List<SessionEntry> rows = [simple ? Row(selected, "New Change", null) with { IsNewChange = true } : Row(selected, "Main", null)];
        IEnumerable<WorkspaceInfo> mine = sideSessions.Where(session => session.Side!.ParentId == selected.Id);

        if (simple)
        {
            mine = mine.OrderByDescending(session => session.Side!.IsComplete);

            if (mine.Any(session => session.Side!.IsMerging))
            {
                rows.Insert(0, new SessionEntry { Id = Guid.Empty, Name = "Integrating...", Status = string.Empty, IsIntegration = true, IsWorking = true });
            }
        }

        rows.AddRange(mine.Select(session => Row(session, session.Side!.Title ?? session.Side.Name, session.Side)));
        Sessions.Show(selected, rows, [.. swarmTasks.Where(task => task.WorkspaceId is { } owner && MainOf(owner) == selected.Id).OrderBy(task => task.CreatedAt)]);
    }

    private ResourceBadge Badge(Guid workspace)
    {
        if (!badges.TryGetValue(workspace, out ResourceBadge? badge))
        {
            badge = new ResourceBadge { Text = Resources.Brief(workspace, AnySession(workspace, busy)) };
            badges[workspace] = badge;
        }

        return badge;
    }

    private void RefreshBadges()
    {
        foreach ((Guid workspace, ResourceBadge badge) in badges)
        {
            badge.Text = Resources.Brief(workspace, AnySession(workspace, busy));
        }
    }

    private SessionEntry Row(WorkspaceInfo session, string name, SideSession? side) => new()
    {
        IsMergeDenied = isMergeDenied,
        Id = session.Id,
        Name = name,
        Side = side,
        IsShown = (active?.Workspace.Id ?? selected!.Id) == session.Id,
        IsWorking = busy.Contains(session.Id),
        Status = side?.State switch
        {
            SideSessionState.Creating => "Setting Up",
            SideSessionState.Integrating => "Bringing In",
            SideSessionState.Deleting => "Deleting",
            _ when side?.IsMerging == true => "Waiting to Merge",
            _ when side is { IsComplete: true, Error: not null } && !busy.Contains(session.Id) => "Merge Failed",
            _ when side?.IsComplete == true && !busy.Contains(session.Id) => "Complete",
            _ => busy.Contains(session.Id) ? "Working" : waiting.Contains(session.Id) ? "Waiting for Local AI" : looping.Contains(session.Id) ? "Loop" : "Ready"
        }
    };

    // A workspace counts as working, looping or queued when any of its sessions does.
    private bool AnySession(Guid workspace, HashSet<Guid> ids) => ids.Contains(workspace) || sideSessions.Any(session => session.Side!.ParentId == workspace && ids.Contains(session.Id));

    /// <summary>
    /// Loads the workspaces and groups and focuses a workspace.
    /// </summary>
    /// <param name="focus">The workspace to focus; the first workspace when <see langword="null" /> or not found, unless <paramref name="focusFirst" /> is <see langword="false" />.</param>
    /// <param name="focusFirst">Whether the first workspace is focused when <paramref name="focus" /> names none; otherwise nothing is focused.</param>
    /// <returns>A task that completes once the workspaces are shown.</returns>
    public async Task Start(Guid? focus = null, bool focusFirst = true)
    {
        WorkspaceCatalog? catalog = null;

        if (await Attempt(async () => catalog = await List()))
        {
            Fill(catalog!);

            foreach (Guid stale in Stale())
            {
                if (sideSessions.All(session => session.Id != stale) && workspaces.All(workspace => workspace.Id != stale))
                {
                    Disarm(stale);
                }

                Close(stale);
            }

            FollowTasks();
            BuildEntries();
            EditMode = EditMode.None;
            Selected = null;

            if (focus is { } wanted && sideSessions.FirstOrDefault(session => session.Id == wanted) is { } side)
            {
                shownSessions[side.Side!.ParentId] = side.Id;
            }

            Selected = workspaces.FirstOrDefault(workspace => focus is { } id && workspace.Id == MainOf(id)) ?? (focusFirst ? Entries.FirstOrDefault(entry => entry.IsWorkspace)?.Workspace : null);
            IsDrawerOpen = Selected is null;
            await RefreshSwarm();
        }
    }

    /// <summary>
    /// Says whether a drawer row offers to rename, move and delete what it shows, which a delegated task does not and nothing does for a guest.
    /// </summary>
    /// <param name="entry">The row.</param>
    /// <returns><see langword="true" /> when it does.</returns>
    public bool OffersActions(DrawerEntry entry) => CanManage && !entry.IsTask;

    /// <summary>
    /// Notifies the user when each of these tasks, delegated by hand from this client, ends.
    /// </summary>
    /// <param name="tasks">The tasks.</param>
    public void Follow(IReadOnlyList<Guid> tasks)
    {
        followed.UnionWith(tasks);
        _ = RefreshSwarm();
    }

    // The AI is told about a job whose remaining tasks wait on a lost one, so nothing of it is under way any more.
    private bool IsUnderWay(SwarmTaskInfo task) => task.IsActive && !(task.State == SwarmTaskState.Waiting && swarmTasks.Any(other => other.JobId == task.JobId && other.State == SwarmTaskState.Lost));

    /// <summary>
    /// Stops following the server and lets go of everything the screen opened, once it is replaced for good.
    /// </summary>
    public void Dispose()
    {
        connection.Lost -= Lose;
        connection.Reconnected -= Return;
        connection.EventReceived -= Receive;

        foreach ((Guid id, WorkspaceViewModel view) in opened)
        {
            keeper?.Release(id);
            view.Dispose();
        }

        opened.Clear();
        held.Clear();
        followed.Clear();
        Sessions.CloseTask();
        Usage.Dispose();
        Resources.Dispose();
    }

    private void Lose() => IsOffline = true;

    private void Return()
    {
        IsOffline = false;
        _ = Refresh();
        _ = RefreshSwarm();
    }

    private void Receive(RemoteEvent remoteEvent)
    {
        if (remoteEvent.Kind == RemoteEventKind.WorkspacesChanged)
        {
            _ = Refresh();
        }
        else if (remoteEvent.Kind == RemoteEventKind.ActivityChanged)
        {
            Attend(remoteEvent.WorkspaceId, remoteEvent.ActivityEntry);
        }
        else if (remoteEvent.Kind == RemoteEventKind.StateChanged && remoteEvent.State is { } state)
        {
            bool working = state != WorkspaceState.Ready;
            busyHeard[remoteEvent.WorkspaceId] = working;

            if (working ? busy.Add(remoteEvent.WorkspaceId) : busy.Remove(remoteEvent.WorkspaceId))
            {
                BuildEntries();
            }
        }
        else if (remoteEvent.Kind == RemoteEventKind.FinishedChanged)
        {
            finishedHeard[remoteEvent.WorkspaceId] = remoteEvent.Time;
            Finish(remoteEvent.WorkspaceId, remoteEvent.Time);
            BuildTopSections();
            LookAtFocused();
        }
        else if (remoteEvent.Kind == RemoteEventKind.LoopChanged)
        {
            loopingHeard[remoteEvent.WorkspaceId] = remoteEvent.Loop is not null;

            if (Mark(looping, remoteEvent.WorkspaceId, remoteEvent.Loop is not null))
            {
                BuildEntries();
            }
        }
        else if (remoteEvent.Kind == RemoteEventKind.SwarmChanged)
        {
            _ = RefreshSwarm();
        }
        else if (remoteEvent.Kind == RemoteEventKind.QueueChanged)
        {
            waitingHeard[remoteEvent.WorkspaceId] = remoteEvent.Queue is not null;

            if (Mark(waiting, remoteEvent.WorkspaceId, remoteEvent.Queue is not null))
            {
                BuildEntries();
            }
        }
    }

    private void Attend(Guid id, ActivityEntry? entry)
    {
        if (entry is { NeedsAttention: true, EndedAt: not null } && workspaces.Concat(sideSessions).FirstOrDefault(known => known.Id == id) is { } named && attended.Add(entry.Id))
        {
            notifier?.Announce(id, $"{named.Name} needs attention");
        }
    }

    private async Task RefreshSwarm()
    {
        if (IsGuest)
        {
            return;
        }

        if (refreshingSwarm)
        {
            refreshSwarmAgain = true;
            return;
        }

        refreshingSwarm = true;

        try
        {
            do
            {
                refreshSwarmAgain = false;
                SwarmStatus? status;

                try
                {
                    status = await connection.GetSwarm(CancellationToken.None);
                }
                catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
                {
                    return;
                }

                if (status is null)
                {
                    return;
                }

                foreach (SwarmTaskInfo task in status.Tasks.Where(task => !task.IsActive && followed.Contains(task.Id)))
                {
                    followed.Remove(task.Id);
                    notifier?.Announce(task.WorkspaceId ?? Guid.Empty, $"Delegated task \"{task.Title}\": {task.State}");
                }

                swarmTasks.Clear();
                swarmTasks.AddRange(status.Tasks.Where(task => !task.IsIncoming));
                RaiseNotify();

                foreach (Guid id in held.ToList())
                {
                    Recheck(id);
                }

                BuildEntries();
            }
            while (refreshSwarmAgain);
        }
        finally
        {
            refreshingSwarm = false;
        }
    }

    // A wait for delegated tasks can end without anything happening in the workspace itself.
    private void Recheck(Guid id)
    {
        List<SwarmTaskInfo> followedUp = [.. swarmTasks.Where(task => task.WorkspaceId == id && IsAwaited(task))];

        if (followedUp.Count == 0)
        {
            held.Remove(id);

            // Tasks that were all discarded lead to nothing, so nothing more would end the wait; ones that were brought in end it with the work that brought them in.
            if (opened.TryGetValue(id, out WorkspaceViewModel? discarded) && discarded.State == WorkspaceState.Ready && !discarded.HasMoreToCome)
            {
                keeper?.Release(id);
                discarded.NotifyWhenReady = false;
            }
        }
        else if (followedUp.All(task => task.IsManual && task.State is SwarmTaskState.Failed or SwarmTaskState.Cancelled or SwarmTaskState.Lost) && opened.TryGetValue(id, out WorkspaceViewModel? view) && view.State == WorkspaceState.Ready && view.NotifyWhenReady && Workspace(id) is { } workspace)
        {
            // A task of the user that did not end well brings nothing in.
            Conclude(view, workspace);
        }
    }

    private WorkspaceInfo? Workspace(Guid id) => workspaces.Concat(sideSessions).FirstOrDefault(known => known.Id == id);

    // A task delegated by hand that is to stay separate leads to no work of the workspace.
    private bool IsAwaited(SwarmTaskInfo task) => !task.IsManual || task.BringIn;

    private async Task Refresh()
    {
        if (refreshing)
        {
            refreshAgain = true;
            return;
        }

        refreshing = true;

        try
        {
            do
            {
                refreshAgain = false;
                WorkspaceCatalog catalog;

                try
                {
                    catalog = await List();
                }
                catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
                {
                    return;
                }

                Apply(catalog);
            }
            while (refreshAgain);
        }
        finally
        {
            refreshing = false;
        }
    }

    private void Apply(WorkspaceCatalog catalog)
    {
        WorkspaceInfo? before = selected;
        Fill(catalog);
        bool reopen = false;

        // Announced before the session's work is ended, which would otherwise be told as ready.
        foreach (Guid removing in sideSessions.Where(session => session.Side!.State == SideSessionState.Deleting).Select(session => session.Id).ToList())
        {
            Disarm(removing);
        }

        foreach (Guid stale in Stale())
        {
            reopen |= stale == before?.Id;

            if (sideSessions.All(session => session.Id != stale) && workspaces.All(workspace => workspace.Id != stale))
            {
                Disarm(stale);
            }

            // The view on screen is replaced below rather than left behind disposed.
            if (stale == active?.Workspace.Id && stale != before?.Id)
            {
                Active = null;
            }

            Close(stale);
        }

        BuildEntries();
        // The list may say that the workspace on screen finished, as after a connection that was lost.
        LookAtFocused();

        if (before is null)
        {
            return;
        }

        if (workspaces.FirstOrDefault(workspace => workspace.Id == before.Id) is not { } current)
        {
            Selected = null;
            IsDrawerOpen = true;
        }
        else if (reopen)
        {
            Selected = null;
            Selected = current;
        }
        else if (current != before)
        {
            selected = current;
            SyncSelectedEntry();
        }

        FollowTasks();

        if (selected is not null)
        {
            // A session that went, or that is being integrated, gives way to the main one.
            ForgetUnshowable(selected);
            Swap();
            RaiseSession();
            ShowAwaited();
            RefreshSessions();
        }
    }

    private List<Guid> Stale() => [.. opened.Where(pair => !workspaces.Concat(sideSessions).Any(workspace => Same(workspace, pair.Value.Workspace))).Select(pair => pair.Key)];

    private void Close(Guid id)
    {
        opened[id].Dispose();
        opened.Remove(id);
    }

    // A view reads one folder through one provider, so a workspace that changed either needs a new one.
    private bool Same(WorkspaceInfo now, WorkspaceInfo shown) => now.Id == shown.Id && now.Folder == shown.Folder && now.Service == shown.Service;

    private void Fill(WorkspaceCatalog catalog)
    {
        IsSandboxPartial = catalog.IsSandboxPartial;
        isMergeDenied = catalog.IsMergeDenied;
        Raise(nameof(IsSandboxPartial));
        workspaces.Clear();
        workspaces.AddRange(catalog.Workspaces);
        Dictionary<Guid, string> named = sideSessions.ToDictionary(session => session.Id, session => session.Side!.Name);
        sideSessions.Clear();
        sideSessions.AddRange(catalog.Sessions.Where(session => session.Side is not null));
        // History shows the branches of sessions by their names, which a rename changes without git changing.
        HashSet<Guid> renamed = [.. sideSessions.Where(session => named.TryGetValue(session.Id, out string? name) && name != session.Side!.Name).Select(session => session.Side!.ParentId)];

        foreach ((Guid id, WorkspaceViewModel view) in opened)
        {
            if (renamed.Contains(MainOf(id)))
            {
                _ = view.Git.History.Changed();
            }
        }
        groups.Clear();
        groups.AddRange(catalog.Groups);
        expanded.IntersectWith(groups.Select(group => group.Id));
        busy.Clear();
        busy.UnionWith(catalog.Busy);

        foreach ((Guid id, bool working) in busyHeard)
        {
            _ = working ? busy.Add(id) : busy.Remove(id);
        }

        finished.Clear();

        foreach (FinishedWorkspace done in catalog.Finished)
        {
            finished[done.WorkspaceId] = done.At;
        }

        foreach ((Guid id, DateTimeOffset? at) in finishedHeard)
        {
            Finish(id, at);
        }

        looping.Clear();
        looping.UnionWith(catalog.Looping);

        foreach ((Guid id, bool runs) in loopingHeard)
        {
            Mark(looping, id, runs);
        }

        waiting.Clear();
        waiting.UnionWith(catalog.Queued);

        foreach ((Guid id, bool waits) in waitingHeard)
        {
            Mark(waiting, id, waits);
        }

        delegations.Clear();

        foreach (WorkspaceDelegation delegation in catalog.Delegations)
        {
            delegations[delegation.WorkspaceId] = delegation;
        }

        foreach ((Guid id, WorkspaceViewModel view) in opened)
        {
            view.Delegation = delegations.GetValueOrDefault(id);

            if (Workspace(id) is { } known)
            {
                view.ShowTracking(known.Tracking, known.Side?.Title);
            }

            if (sideSessions.FirstOrDefault(session => session.Id == id) is { } side)
            {
                view.ShowSide(side.Side!);
            }
        }
    }

    // Puts a workspace into a set of them or takes it out, and says whether that changed the set.
    private bool Mark(HashSet<Guid> set, Guid id, bool isIn) => isIn ? set.Add(id) : set.Remove(id);

    // States change often, so one heard while the list was on its way may be newer than what the list says. What was heard is only forgotten when no other list is on its way, which may yet need it.
    private async Task<WorkspaceCatalog> List()
    {
        if (listing == 0)
        {
            busyHeard.Clear();
            loopingHeard.Clear();
            waitingHeard.Clear();
            finishedHeard.Clear();
        }

        listing++;

        try
        {
            return await connection.ListWorkspaces(CancellationToken.None);
        }
        finally
        {
            listing--;
        }
    }

    private WorkspaceViewModel Open(WorkspaceInfo workspace)
    {
        if (opened.TryGetValue(workspace.Id, out WorkspaceViewModel? existing))
        {
            return existing;
        }

        WorkspaceViewModel created = new(connection, workspace, layout, drafts, recorder, preferences)
        {
            Delegation = delegations.GetValueOrDefault(workspace.Id)
        };
        created.SessionMade += made => Await(made, true);
        created.Delegated += Follow;
        created.SessionNames = () => sideSessions.Where(session => session.Side!.ParentId == MainOf(workspace.Id)).Select(session => session.Side!.Name);
        // What was edited in main's settings applies to the session made next.
        created.SendOptions.PrepareMain = id => opened.TryGetValue(id, out WorkspaceViewModel? main) ? main.Settings.Apply() : Task.FromResult(true);
        created.SendOptions.IsMainWorking = id => opened.TryGetValue(id, out WorkspaceViewModel? main) && main.IsAiWorking || busy.Contains(id);
        created.Chat.PromptStarted += () => keeper?.Hold(workspace.Id, NameOf(workspace));
        created.Chat.PromptFailed += () =>
        {
            if (held.Contains(workspace.Id))
            {
                created.NotifyWhenReady = true;
            }
            else if (!created.NotifyWhenReady)
            {
                keeper?.Release(workspace.Id);
            }
        };
        WorkspaceState previous = created.State;
        DateTimeOffset busySince = time.GetUtcNow();
        created.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(WorkspaceViewModel.State) || created.State == previous)
            {
                return;
            }

            if (previous == WorkspaceState.Ready)
            {
                busySince = time.GetUtcNow();
                notifier?.Clear(workspace.Id);
            }
            else if (created.State == WorkspaceState.Ready)
            {
                _ = Settle(created, workspace, time.GetUtcNow() - busySince >= minimumBusy);
            }

            previous = created.State;
        };
        // What was still to come can end without any change of state, as when it is deleted or stopped, or a loop ends between its runs, though the work waited for is over with it.
        bool wasHeldBack = created.IsHeldBack;
        created.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.IsHeldBack))
            {
                bool ranOut = wasHeldBack && !created.IsHeldBack;
                wasHeldBack = created.IsHeldBack;

                if (ranOut && created.State == WorkspaceState.Ready && !created.Chat.IsQueued && created.NotifyWhenReady)
                {
                    Conclude(created, workspace);
                }
            }

            if (created == active && args.PropertyName is nameof(WorkspaceViewModel.State) or nameof(WorkspaceViewModel.IsLooping) or nameof(WorkspaceViewModel.NotifyWhenReady) or nameof(WorkspaceViewModel.HasMoreToCome))
            {
                RaiseNotify();
            }
        };
        created.PropertyChanged += (_, args) =>
        {
            if (created == active && args.PropertyName == nameof(WorkspaceViewModel.IsAiWorking))
            {
                Raise(nameof(IsAiWorking));
            }
            else if (created == active && args.PropertyName == nameof(WorkspaceViewModel.IsWorking))
            {
                Raise(nameof(IsWorking));
                BeginRenameCommand.Refresh();
                MoveWorkspaceToFolderCommand.Refresh();
                BeginDeleteCommand.Refresh();
            }

            if (created == active && args.PropertyName is nameof(WorkspaceViewModel.ShowSettings))
            {
                Resources.IsSectionShown = created.ShowSettings;
            }

            if (created == active && args.PropertyName is nameof(WorkspaceViewModel.State))
            {
                BeginStopCommand.Refresh();

                if (editMode == EditMode.StopWork && !created.CanHalt)
                {
                    EditMode = EditMode.None;
                }
            }
        };
        opened[workspace.Id] = created;
        _ = created.Start();
        return created;
    }

    // Sessions and workspaces can be renamed while their view stays.
    private string NameOf(WorkspaceInfo workspace) => workspaces.Concat(sideSessions).FirstOrDefault(known => known.Id == workspace.Id)?.Name ?? workspace.Name;

    private bool HasTasksUnderWay(Guid id) => swarmTasks.Any(task => task.WorkspaceId == id && IsAwaited(task) && IsUnderWay(task));

    // What is up next is read anew first: the server may not have told yet of what the work that just ended leads to, such as that it is tried again.
    private async Task Settle(WorkspaceViewModel view, WorkspaceInfo workspace, bool wasLong)
    {
        if (view.NotifyWhenReady || wasLong && chime is not null)
        {
            await view.Chat.ReadAgenda();
        }

        if (view.State != WorkspaceState.Ready || !opened.TryGetValue(workspace.Id, out WorkspaceViewModel? current) || current != view)
        {
            return;
        }

        if (view.NotifyWhenReady)
        {
            Conclude(view, workspace);
        }

        if (!view.HasMoreToCome && wasLong)
        {
            chime?.Play();
        }
    }

    // Tells the user that the work they wait for is over, unless more of it is still to come.
    private void Conclude(WorkspaceViewModel view, WorkspaceInfo workspace)
    {
        // While tasks delegated from the workspace are under way its work is not over, so the app stays kept alive and the user is told once it has dealt with them.
        if (HasTasksUnderWay(workspace.Id))
        {
            held.Add(workspace.Id);
            return;
        }

        held.Remove(workspace.Id);

        // Nor is it while more is to come by itself, such as queued inputs, a retry or the next run of a loop, unless it is all held until resumed, or while work waits for the local AI.
        if (view.HasMoreToCome)
        {
            return;
        }

        keeper?.Release(workspace.Id);
        view.NotifyWhenReady = false;
        notifier?.Notify(workspace.Id, NameOf(workspace));
    }

    private void ToggleNotify()
    {
        if (active is not { } view)
        {
            return;
        }

        Guid id = view.Workspace.Id;

        if (view.NotifyWhenReady)
        {
            view.NotifyWhenReady = false;
            held.Remove(id);
            keeper?.Release(id);
            return;
        }

        keeper?.Hold(id, NameOf(view.Workspace));
        view.NotifyWhenReady = true;

        // One that is ready while tasks it delegated are under way waits for them as if it had been waited for all along.
        if (view.State == WorkspaceState.Ready && HasTasksUnderWay(id))
        {
            held.Add(id);
        }
    }

    private void RaiseNotify()
    {
        Raise(nameof(CanNotify));
        Raise(nameof(IsNotifying));
        Raise(nameof(NotifyTip));
    }

    private Task Begin(EditMode mode, string text, WorkspaceGroup? group = null, WorkspaceInfo? workspace = null)
    {
        editingGroup = group;
        editingWorkspace = workspace;
        RenameText = text;
        Error = null;
        Raise(nameof(EditedName));
        Raise(nameof(HasEditedSideSessions));
        Raise(nameof(IsEditedIsolated));
        EditMode = mode;
        return Task.CompletedTask;
    }

    private Task BeginRename(WorkspaceInfo? workspace) => workspace is null ? Task.CompletedTask : Begin(EditMode.RenameWorkspace, workspace.Name, workspace: workspace);

    private Task BeginDelete(WorkspaceInfo? workspace)
    {
        if (workspace is null)
        {
            return Task.CompletedTask;
        }

        DeleteFolder = true;
        return Begin(EditMode.DeleteWorkspace, string.Empty, workspace: workspace);
    }

    private bool ExpandAround(WorkspaceInfo workspace)
    {
        bool changed = false;

        for (Guid? group = Parent(workspace.GroupId); group is { } id; group = Parent(groups.First(item => item.Id == id).ParentId))
        {
            changed |= expanded.Add(id);
        }

        return changed;
    }

    private Task BeginNewGroup()
    {
        NewGroupParent.Fill(groups);
        return Begin(EditMode.NewGroup, string.Empty);
    }

    private Task BeginMove(EditMode mode, WorkspaceInfo? workspace, WorkspaceGroup? group)
    {
        if (workspace is null && group is null)
        {
            return Task.CompletedTask;
        }

        HashSet<Guid> blocked = group is null ? [] : [group.Id, .. Descendants(group.Id)];
        Destinations.Clear();
        Destinations.Add(new GroupChoice(null, "Top level"));
        AddDestinations(null, string.Empty, blocked);
        Begin(mode, string.Empty, group, workspace);
        Guid? current = workspace is null ? group!.ParentId : workspace.GroupId;
        Destination = Destinations.FirstOrDefault(choice => choice.Id == current) ?? Destinations[0];
        return Task.CompletedTask;
    }

    private IEnumerable<Guid> Descendants(Guid id)
    {
        foreach (WorkspaceGroup child in groups.Where(group => group.ParentId == id))
        {
            yield return child.Id;

            foreach (Guid descendant in Descendants(child.Id))
            {
                yield return descendant;
            }
        }
    }

    private void AddDestinations(Guid? parent, string path, HashSet<Guid> blocked)
    {
        foreach (WorkspaceGroup group in Children(parent).Where(group => !blocked.Contains(group.Id)))
        {
            string name = path.Length == 0 ? group.Name : $"{path} / {group.Name}";
            Destinations.Add(new GroupChoice(group.Id, name));
            AddDestinations(group.Id, name, blocked);
        }
    }

    private IEnumerable<WorkspaceGroup> Children(Guid? parent) => groups.Where(group => Parent(group.ParentId) == parent);

    private Guid? Parent(Guid? id) => id is { } known && groups.Any(group => group.Id == known) ? known : null;

    private void BuildEntries()
    {
        List<DrawerEntry> wanted = [];
        AddEntries(null, 0, false, wanted);
        building = true;

        for (int index = Entries.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Entries[index]))
            {
                Entries.RemoveAt(index);
            }
        }

        // A list drops its selection when the selected row is moved, so that row stays and the others move around it.
        if (selectedEntry is not null && wanted.IndexOf(selectedEntry) is int pinned and >= 0)
        {
            for (int index = Entries.IndexOf(selectedEntry) - 1; index >= 0; index--)
            {
                if (wanted.IndexOf(Entries[index]) > pinned)
                {
                    Entries.Move(index, Entries.Count - 1);
                }
            }
        }

        for (int index = 0; index < wanted.Count; index++)
        {
            if (index < Entries.Count && Entries[index] == wanted[index])
            {
                continue;
            }

            int found = -1;

            for (int later = index + 1; later < Entries.Count && found < 0; later++)
            {
                if (Entries[later] == wanted[index])
                {
                    found = later;
                }
            }

            if (found >= 0)
            {
                Entries.Move(found, index);
            }
            else
            {
                Entries.Insert(index, wanted[index]);
            }
        }

        BuildTopSections();
        building = false;
        RefreshBadges();
        SyncSelectedEntry();
        RefreshSessions();
    }

    private bool Matches(WorkspaceInfo workspace) => workspace.Name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase) || workspace.Folder.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase);

    private bool Matches(WorkspaceGroup group) => group.Name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase);

    // A group whose name matches shows with everything in it, however deep.
    private bool IsInMatchingGroup(Guid? parent) => groups.FirstOrDefault(group => group.Id == parent) is { } found && (Matches(found) || IsInMatchingGroup(found.ParentId));

    private IEnumerable<WorkspaceInfo> Ordered(IEnumerable<WorkspaceInfo> listed) => listed.OrderByDescending(workspace => AnySession(workspace.Id, busy)).ThenByDescending(workspace => AnySession(workspace.Id, looping)).ThenByDescending(workspace => workspace.LastUpdated ?? DateTimeOffset.MinValue).ThenBy(workspace => workspace.Name, StringComparer.OrdinalIgnoreCase);

    private DrawerEntry WorkspaceRow(WorkspaceInfo workspace, int depth) => new() { Workspace = workspace, Depth = depth, IsWorking = AnySession(workspace.Id, busy), IsLooping = AnySession(workspace.Id, looping), IsQueued = AnySession(workspace.Id, waiting), IsBusy = busy.Contains(workspace.Id), Resources = Badge(workspace.Id), DelegatedBy = delegations.GetValueOrDefault(workspace.Id)?.From };

    private void BuildTopSections()
    {
        List<WorkspaceInfo> listed = [.. workspaces.Where(workspace => !IsFiltering || Matches(workspace) || IsInMatchingGroup(workspace.GroupId))];
        ShowTopRows(Completed, listed.Where(workspace => !AnySession(workspace.Id, busy) && finished.ContainsKey(workspace.Id)).OrderByDescending(workspace => finished[workspace.Id]).Select(workspace => WorkspaceRow(workspace, 0) with { IsFinished = true }));
        ShowTopRows(Running, Ordered(listed.Where(workspace => AnySession(workspace.Id, busy))).Select(workspace => WorkspaceRow(workspace, 0)));

        Raise(nameof(HasCompleted));
        Raise(nameof(HasRunning));
        Raise(nameof(HasTopSections));
    }

    // Only the rows that changed are replaced, so one that is being pressed stays while others come and go below it.
    private void ShowTopRows(ObservableCollection<DrawerEntry> rows, IEnumerable<DrawerEntry> entries)
    {
        List<DrawerEntry> wanted = [.. entries.Select(entry => entry with { IsFocused = entry.Workspace!.Id == selected?.Id })];

        while (rows.Count > wanted.Count)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        for (int index = 0; index < wanted.Count; index++)
        {
            if (index == rows.Count)
            {
                rows.Add(wanted[index]);
            }
            else if (rows[index] != wanted[index])
            {
                rows[index] = wanted[index];
            }
        }
    }

    private void Finish(Guid id, DateTimeOffset? at)
    {
        if (at is { } when)
        {
            finished[id] = when;
        }
        else
        {
            finished.Remove(id);
        }
    }

    // A finished workspace stops showing as finished, in every client, once one has it on screen with nothing in front of it.
    private void LookAtFocused()
    {
        if (arranging || !isOnScreen || !isInFront || isDrawerOpen || selected is not { } shown || !finished.Remove(shown.Id))
        {
            return;
        }

        finishedHeard[shown.Id] = null;
        BuildTopSections();
        _ = MarkOpened(shown.Id);
    }

    private async Task MarkOpened(Guid id)
    {
        try
        {
            await connection.MarkOpened(id, CancellationToken.None);
        }
        // What the server was not told it still says is finished, which the next read of the list brings back to be told again.
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
        }
    }

    // The task opens over the workspace it is listed under, whose session list holds it too.
    private void ShowDelegated(SwarmTaskInfo task)
    {
        if (task.WorkspaceId is not { } owner)
        {
            return;
        }

        if (selected?.Id != MainOf(owner) && workspaces.FirstOrDefault(workspace => workspace.Id == MainOf(owner)) is { } main)
        {
            Selected = main;
        }

        IsDrawerOpen = false;
        _ = Sessions.Open(task);
    }

    private Task ShowTopRow(DrawerEntry? entry)
    {
        if (entry?.Workspace is { } workspace)
        {
            Selected = workspace;
            IsDrawerOpen = false;
        }

        return Task.CompletedTask;
    }

    private bool HoldsMatch(Guid group) => workspaces.Any(workspace => Parent(workspace.GroupId) == group && Matches(workspace)) || Children(group).Any(child => Matches(child) || HoldsMatch(child.Id));

    private bool HoldsBusy(Guid group) => workspaces.Any(workspace => Parent(workspace.GroupId) == group && AnySession(workspace.Id, busy)) || Children(group).Any(child => HoldsBusy(child.Id));

    private void AddEntries(Guid? parent, int depth, bool showAll, List<DrawerEntry> into)
    {
        foreach (WorkspaceGroup group in Children(parent))
        {
            bool shown = !IsFiltering || showAll || Matches(group);

            if (!shown && !HoldsMatch(group.Id))
            {
                continue;
            }

            bool isCollapsed = !IsFiltering && !expanded.Contains(group.Id);
            into.Add(new DrawerEntry { Group = group, IsCollapsed = isCollapsed, Depth = depth, IsWorking = HoldsBusy(group.Id) });

            if (!isCollapsed)
            {
                AddEntries(group.Id, depth + 1, shown && IsFiltering, into);
            }
        }

        foreach (WorkspaceInfo workspace in Ordered(workspaces.Where(workspace => Parent(workspace.GroupId) == parent && (!IsFiltering || showAll || Matches(workspace)))))
        {
            into.Add(WorkspaceRow(workspace, depth));

            foreach (SwarmTaskInfo task in swarmTasks.Where(task => task.WorkspaceId is { } owner && MainOf(owner) == workspace.Id && (task.IsActive || task.State == SwarmTaskState.Lost)).OrderBy(task => task.CreatedAt))
            {
                into.Add(new DrawerEntry { DelegatedTask = task, Depth = depth + 1 });
            }
        }
    }

    private void Tap(DrawerEntry entry)
    {
        if (entry.Group is { } group)
        {
            if (!IsFiltering)
            {
                if (!expanded.Remove(group.Id))
                {
                    expanded.Add(group.Id);
                }

                BuildEntries();
            }

            ShowFocusedAsSelected();
        }
        else if (entry.DelegatedTask is { } task)
        {
            ShowFocusedAsSelected();
            ShowDelegated(task);
        }
        else if (entry.Workspace is { } workspace)
        {
            Selected = workspace;
        }
    }

    // The list took the tapped row as selected. Unless it goes back to the focused workspace, tapping that row again would change nothing.
    private void ShowFocusedAsSelected()
    {
        building = true;
        DrawerEntry? focused = selectedEntry;
        selectedEntry = null;
        Raise(nameof(SelectedEntry));
        selectedEntry = focused;
        Raise(nameof(SelectedEntry));
        building = false;
    }

    private void SyncSelectedEntry()
    {
        DrawerEntry? wanted = Entries.FirstOrDefault(entry => entry.Workspace is { } workspace && workspace.Id == selected?.Id);

        if (ReferenceEquals(wanted, selectedEntry))
        {
            return;
        }

        building = true;
        selectedEntry = wanted;
        Raise(nameof(SelectedEntry));
        building = false;
    }

    private async Task Reload()
    {
        bool open = IsDrawerOpen;
        arranging = true;

        try
        {
            // Where nothing was focused nothing is now; a focused workspace that is gone gives way to the first one.
            await Start(selected?.Id, selected is not null);
            IsDrawerOpen = open || selected is null;
        }
        finally
        {
            arranging = false;
        }

        LookAtFocused();
    }

    private async Task Rename()
    {
        if (editingWorkspace is not { } renamed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(renameText))
        {
            Error = "Enter a name.";
        }
        else if (await Attempt(async () => await connection.RenameWorkspace(renamed.Id, renameText, CancellationToken.None)))
        {
            await Reload();
        }
    }

    private Task OpenNewWindow()
    {
        try
        {
            newWindow?.Open();
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
        }

        return Task.CompletedTask;
    }

    private async Task Delete()
    {
        if (editingWorkspace is not { } deleted)
        {
            return;
        }

        if (await Attempt(() => connection.DeleteWorkspace(deleted.Id, deleteFolder, CancellationToken.None)))
        {
            if (drafts is not null)
            {
                await drafts.Save(deleted.Id, string.Empty, CancellationToken.None);
            }

            await Reload();
        }
    }

    private async Task CreateGroup()
    {
        if (string.IsNullOrWhiteSpace(renameText))
        {
            Error = "Enter a name.";
        }
        else if (await Attempt(() => connection.CreateGroup(renameText, NewGroupParent.GroupId, CancellationToken.None)))
        {
            if (NewGroupParent.GroupId is { } parent)
            {
                expanded.Add(parent);
            }

            await Reload();
        }
    }

    private async Task RenameGroup()
    {
        if (editingGroup is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(renameText))
        {
            Error = "Enter a name.";
        }
        else if (await Attempt(() => connection.RenameGroup(editingGroup.Id, renameText, CancellationToken.None)))
        {
            await Reload();
        }
    }

    private async Task Move()
    {
        if (destination is null)
        {
            return;
        }

        if (editingWorkspace is not null)
        {
            if (await Attempt(() => connection.MoveWorkspace(editingWorkspace.Id, destination.Id, CancellationToken.None)))
            {
                await Reload();
            }
        }
        else if (editingGroup is not null && await Attempt(() => connection.MoveGroup(editingGroup.Id, destination.Id, CancellationToken.None)))
        {
            await Reload();
        }
    }

    private async Task Shift(WorkspaceGroup? group, int offset)
    {
        WorkspaceCatalog? catalog = null;

        if (group is null)
        {
            return;
        }

        if (await Attempt(async () =>
        {
            await connection.ShiftGroup(group.Id, offset, CancellationToken.None);
            catalog = await List();
        }))
        {
            Fill(catalog!);
            BuildEntries();
        }
    }

    private async Task Halt()
    {
        EditMode = EditMode.None;

        if (active is { } workspace)
        {
            await workspace.Stop();
        }
    }

    private async Task DeleteGroup()
    {
        if (editingGroup is not null && await Attempt(() => connection.DeleteGroup(editingGroup.Id, CancellationToken.None)))
        {
            await Reload();
        }
    }
}
