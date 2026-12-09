namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The app's root: keeps a session for every server, decides which screen shows and owns the dialog that adds or changes a server.
/// </summary>
internal sealed class MainViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MainViewModel" /> class.
    /// </summary>
    /// <param name="info">What is known about the app, such as its version.</param>
    /// <param name="factory">Makes the connections to servers.</param>
    /// <param name="store">Where the servers are kept.</param>
    /// <param name="layout">How a focused workspace lays out its conversation and files.</param>
    /// <param name="drafts">Where the text typed in each workspace's message box is kept, or <see langword="null" /> to keep none.</param>
    /// <param name="chime">Plays the ding when a workspace becomes ready again, or <see langword="null" /> for silence.</param>
    /// <param name="notifier">Tells the user outside the app that a workspace they gave work to is ready, or <see langword="null" /> for no notifications.</param>
    /// <param name="keeper">Keeps the app alive while work this client gave a workspace runs, or <see langword="null" /> when the app is not stopped in the background.</param>
    /// <param name="recorder">Records speech for voice input, or <see langword="null" /> when this client cannot record.</param>
    /// <param name="newWindow">Opens another window of the app as a process of its own, or <see langword="null" /> when this client cannot.</param>
    /// <param name="feed">Tells which releases there are to update to, or <see langword="null" /> when no update is offered.</param>
    /// <param name="updater">Installs a release in place of the app, or <see langword="null" /> when no update is offered.</param>
    /// <param name="retryInterval">How long to wait between attempts to connect again, or <see langword="null" /> for the default.</param>
    /// <param name="updateWait">How long to wait for an update, or <see langword="null" /> for the default.</param>
    /// <param name="locals">Finds the servers on this machine, or <see langword="null" /> when this client does not offer to connect to one.</param>
    /// <param name="preferences">Where display choices such as numbered markdown sections are kept, or <see langword="null" /> to keep none.</param>
    public MainViewModel(IAppInfo info, IServerConnection.IFactory factory, ISettingsStore store, ClientLayout layout = ClientLayout.Tabs, IDraftStore? drafts = null, IChime? chime = null, IReadyNotifier? notifier = null, IWorkKeeper? keeper = null, IVoiceRecorder? recorder = null, INewWindow? newWindow = null, IReleaseFeed? feed = null, IClientUpdater? updater = null, TimeSpan? retryInterval = null, TimeSpan? updateWait = null, ILocalServers? locals = null, IViewPreferences? preferences = null)
    {
        services = new ClientServices
        {
            Info = info,
            Factory = factory,
            Store = store,
            Layout = layout,
            Drafts = drafts,
            Chime = chime,
            Notifier = notifier,
            Keeper = keeper,
            Recorder = recorder,
            NewWindow = newWindow,
            Feed = feed,
            Updater = updater,
            RetryEvery = retryInterval ?? TimeSpan.FromSeconds(3),
            UpdateWait = updateWait ?? TimeSpan.FromMinutes(10),
            Locals = locals,
            Preferences = preferences
        };
        empty = new OfflineViewModel(Switcher, false, layout);
        shared = new SharedViewModel(Switcher, layout);
        Switcher.Servers.Add(shared);
        current = empty;
        Switcher.Chosen += choice => _ = Choose(choice);
        Switcher.AddRequested += () => ShowDialog(null);
        shared.AddRequested += ShowSharedDialog;
        shared.Opened += session => _ = Select(session);
        shared.RemoveRequested += session => _ = RemoveShared(session);
        Switcher.EditRequested += () =>
        {
            if (selected is not null)
            {
                ShowDialog(selected);
            }
        };
    }

    private readonly ClientServices services;

    private readonly OfflineViewModel empty;

    private readonly SharedViewModel shared;

    private readonly List<ServerSession> sessions = [];

    private readonly List<ServerSession> guests = [];

    private bool showingShared;

    private ServerSession? selected;

    private ViewModelBase? dialog;

    private Guid? requested;

    private object? current;

    private bool isInFront = true;

    /// <summary>
    /// Gets the dropdown that switches between the servers.
    /// </summary>
    public ServerSwitcherViewModel Switcher { get; } = new();

    /// <summary>
    /// Gets the servers the client keeps connections to.
    /// </summary>
    public IReadOnlyList<ServerSession> Servers => sessions;

    /// <summary>
    /// Gets the server whose workspaces show, or <see langword="null" /> when there is none.
    /// </summary>
    public ServerSession? Selected => selected;

    /// <summary>
    /// Gets the shared workspaces entry of the dropdown and its screen.
    /// </summary>
    public SharedViewModel Shared => shared;

    /// <summary>
    /// Gets the dialog that adds or changes a server, or adds a shared workspace, or <see langword="null" /> when none is open.
    /// </summary>
    public ViewModelBase? Dialog
    {
        get => dialog;
        private set
        {
            if (ReferenceEquals(dialog, value))
            {
                return;
            }

            (dialog as ConnectViewModel)?.Stop();

            if (Set(ref dialog, value))
            {
                Raise(nameof(HasDialog));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a dialog that adds or changes a server is open.
    /// </summary>
    public bool HasDialog => dialog is not null;

    /// <summary>
    /// Gets or sets a value indicating whether the app is the one the user looks at: its window is the active one, or on a phone it is in front.
    /// </summary>
    public bool IsInFront
    {
        get => isInFront;
        set
        {
            isInFront = value;
            Place();
        }
    }

    /// <summary>
    /// Gets the view model of the screen showing now.
    /// </summary>
    public object? Current
    {
        get => current;
        private set
        {
            if (ReferenceEquals(current, value))
            {
                return;
            }

            if (current is HomeViewModel previous)
            {
                previous.PropertyChanged -= HomeChanged;
            }

            SetOnScreen(current, false);
            SetOnScreen(value, true);

            if (Set(ref current, value))
            {
                if (value is HomeViewModel home)
                {
                    home.PropertyChanged += HomeChanged;
                }

                Raise(nameof(WindowTitle));
            }
        }
    }

    /// <summary>
    /// Gets the title for the window of a desktop client: the open workspace's name, or the app's name when none is open.
    /// </summary>
    public string WindowTitle => current is HomeViewModel home ? home.Title : "Auto Remote";

    /// <summary>
    /// Opens the app: connects to every saved server at once and shows the one that showed last. With no saved server the add server dialog opens over the empty workspace list. A server that cannot be reached yet, such as one that is restarting after an update, is tried again in the background for a while.
    /// </summary>
    /// <returns>A task that completes once every server answered or failed.</returns>
    public async Task Start()
    {
        ClientSettings saved = await services.Store.Load(CancellationToken.None);

        foreach (SavedServer server in saved.Servers)
        {
            Attach(server);
        }

        foreach (SavedServer server in saved.Shared)
        {
            Attach(server);
        }

        ServerSession? chosen = sessions.Concat(guests).FirstOrDefault(session => session.Id == saved.Selected) ?? sessions.FirstOrDefault();
        Place(chosen, saved.ShowShared || (chosen is null && guests.Count > 0));

        if (requested is { } wanted)
        {
            requested = null;

            if (selected is not null)
            {
                selected.Requested = wanted;
            }
        }

        if (sessions.Count == 0 && guests.Count == 0)
        {
            ShowDialog(null);
            return;
        }

        await Task.WhenAll(sessions.Concat(guests).Select(session => session.Start()));
    }

    /// <summary>
    /// Brings a workspace to the front, as opening its notification does, on the server that has it. Before the app is connected, which is when it was started by the notification, the request waits and is carried out as soon as the workspaces are shown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>A task that completes once the workspace is shown, or at once when the request is left waiting.</returns>
    public async Task Focus(Guid workspaceId)
    {
        ServerSession? owner = sessions.Concat(guests).FirstOrDefault(session => session.Home?.Knows(workspaceId) == true) ?? selected;

        if (owner is null)
        {
            requested = workspaceId;
            return;
        }

        if (!ReferenceEquals(owner, selected) && owner.Home is not null)
        {
            await Select(owner);
        }

        await owner.Focus(workspaceId);
    }

    /// <summary>
    /// Replaces every connection with a fresh one after the app was away for a while, since a connection that was open then may have died without telling, and the screens read what they missed.
    /// </summary>
    /// <returns>A task that completes once the new connections are open or their servers cannot be reached.</returns>
    public Task Resume() => Task.WhenAll(sessions.Concat(guests).Select(session => session.Resume()));

    private void HomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.Title))
        {
            Raise(nameof(WindowTitle));
        }
    }

    private ServerSession Attach(SavedServer server)
    {
        ServerSession session = new(server, services, Switcher);
        session.ScreenChanged += () =>
        {
            if (ReferenceEquals(session, selected))
            {
                Show();
            }
        };
        session.ChangeServerRequested += () => ShowDialog(session);

        if (session.IsGuest)
        {
            guests.Add(session);
            shared.Workspaces.Add(session);
        }
        else
        {
            sessions.Add(session);
            Switcher.Add(session);
        }

        return session;
    }

    private void Choose(ServerSession? session) => Place(session, false);

    private void Place(ServerSession? session, bool listing)
    {
        selected = session;
        showingShared = listing;
        Switcher.Show(listing || session?.IsGuest == true ? shared : session);
        Place();
        Show();
    }

    private async Task Choose(ServerChoice choice)
    {
        if (choice is SharedViewModel)
        {
            Place(selected is { IsGuest: true } ? sessions.FirstOrDefault() : selected, true);
            await Persist();
        }
        else if (choice is ServerSession session)
        {
            await Select(session);
        }
    }

    private async Task Select(ServerSession session)
    {
        if (sessions.Contains(session) || guests.Contains(session))
        {
            Choose(session);
            await Persist();
        }
    }

    private void Show() => Current = showingShared ? shared : selected?.Screen ?? empty;

    private void Place()
    {
        foreach (ServerSession session in sessions.Concat(guests))
        {
            session.IsInFront = isInFront && !showingShared && ReferenceEquals(session, selected);
        }
    }

    private async Task Persist()
    {
        try
        {
            await services.Store.Save(new ClientSettings { Servers = [.. sessions.Select(session => session.Saved)], Shared = [.. guests.Select(session => session.Saved)], Selected = selected?.Id, ShowShared = showingShared }, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void ShowDialog(ServerSession? editing)
    {
        ConnectViewModel connect = new(services.Factory, editing?.Saved, $"{services.Info.Name} {services.Info.Version}", services.Locals, services.RetryEvery);
        connect.Connected += async (opened, server) => await Accept(editing, opened, server);
        connect.Cancelled += () => Dialog = null;
        connect.Removed += async () => await Remove(editing);
        Dialog = connect;
        _ = connect.Watch();
    }

    private void ShowSharedDialog()
    {
        SharedDialogViewModel adding = new(services.Factory, $"{services.Info.Name} {services.Info.Version}");
        adding.Connected += async (opened, server) =>
        {
            ServerSession session = Attach(server);
            Choose(session);
            Dialog = null;
            await session.Replace(server, opened);
            await Persist();
        };
        adding.Cancelled += () => Dialog = null;
        Dialog = adding;
    }

    private async Task RemoveShared(ServerSession session)
    {
        if (!guests.Remove(session))
        {
            return;
        }

        shared.Workspaces.Remove(session);

        if (ReferenceEquals(selected, session))
        {
            Place(sessions.FirstOrDefault(), true);
        }

        await session.DisposeAsync();
        await Persist();
    }

    private async Task Accept(ServerSession? editing, IServerConnection opened, SavedServer server)
    {
        if (editing is not null && sessions.Contains(editing))
        {
            await editing.Replace(server, opened);
            Dialog = null;
            await Persist();
            return;
        }

        ServerSession session = Attach(server);
        Choose(session);
        Dialog = null;
        await session.Replace(server, opened);
        await Persist();
    }

    private async Task Remove(ServerSession? session)
    {
        Dialog = null;

        if (session is null || !sessions.Remove(session))
        {
            return;
        }

        Switcher.Servers.Remove(session);

        if (ReferenceEquals(selected, session))
        {
            Place(sessions.FirstOrDefault(), showingShared);
        }

        await session.DisposeAsync();
        await Persist();
    }

    // Only the screen that is showing reads the resources of the server.
    private void SetOnScreen(object? screen, bool isOnScreen)
    {
        ResourcesViewModel? resources = screen switch { HomeViewModel shown => shown.Resources, EnvironmentViewModel environment => environment.Resources, _ => null };
        resources?.IsOnScreen = isOnScreen;

        if (screen is HomeViewModel covered)
        {
            covered.IsOnScreen = isOnScreen;
        }
    }
}
