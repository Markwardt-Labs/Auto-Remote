namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The app's root: owns the connection to the server, decides which screen shows and keeps trying to reach the server while it is down.
/// </summary>
internal sealed class MainViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MainViewModel" /> class.
    /// </summary>
    /// <param name="info">What is known about the app, such as its version.</param>
    /// <param name="factory">Makes the connections to the server.</param>
    /// <param name="store">Where the connection settings are kept.</param>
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
        this.info = info;
        this.factory = factory;
        this.store = store;
        this.layout = layout;
        this.drafts = drafts;
        this.chime = chime;
        this.notifier = notifier;
        this.keeper = keeper;
        this.recorder = recorder;
        this.newWindow = newWindow;
        this.feed = feed;
        this.updater = updater;
        this.locals = locals;
        this.preferences = preferences;
        retryEvery = retryInterval ?? TimeSpan.FromSeconds(3);
        updateWaitFor = updateWait ?? TimeSpan.FromMinutes(10);
        offline.RetryRequested += () => _ = RetryNow();
        offline.ChangeServerRequested += ShowConnect;
    }

    private readonly IAppInfo info;

    private readonly IServerConnection.IFactory factory;

    private readonly ISettingsStore store;

    private readonly ClientLayout layout;

    private readonly IDraftStore? drafts;

    private readonly IChime? chime;

    private readonly IReadyNotifier? notifier;

    private readonly IWorkKeeper? keeper;

    private readonly IVoiceRecorder? recorder;

    private readonly INewWindow? newWindow;

    private readonly IReleaseFeed? feed;

    private readonly IClientUpdater? updater;

    private readonly ILocalServers? locals;

    private readonly IViewPreferences? preferences;

    private readonly TimeSpan retryEvery;

    private readonly TimeSpan retryFor = TimeSpan.FromMinutes(2);

    private readonly TimeSpan updateWaitFor;

    private readonly OfflineViewModel offline = new();

    private ConnectionSettings? saved;

    private IServerConnection? connection;

    private HomeViewModel? home;

    private UpdateViewModel? update;

    private object? beforeUpdate;

    private ConnectViewModel? connect;

    private object? current;

    private Guid? requested;

    private bool isInFront = true;

    private int waitingRun;

    private int retryRun;

    /// <summary>
    /// Gets the connect screen, which covers the one showing now, or <see langword="null" /> when it is not open.
    /// </summary>
    public ConnectViewModel? Connect
    {
        get => connect;
        private set
        {
            connect?.Stop();

            if (Set(ref connect, value))
            {
                Raise(nameof(IsConnectOpen));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the connect screen is open.
    /// </summary>
    public bool IsConnectOpen => connect is not null;

    /// <summary>
    /// Gets or sets a value indicating whether the app is the one the user looks at: its window is the active one, or on a phone it is in front.
    /// </summary>
    public bool IsInFront
    {
        get => isInFront;
        set
        {
            isInFront = value;
            home?.IsInFront = value;
        }
    }

    /// <summary>
    /// Gets the view model of the screen showing now, or <see langword="null" /> before the server is known.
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
                if (value is HomeViewModel shown)
                {
                    shown.PropertyChanged += HomeChanged;
                }

                Raise(nameof(WindowTitle));
            }
        }
    }

    /// <summary>
    /// Gets the title for the window of a desktop client: the open workspace's name, or the app's name when none is open.
    /// </summary>
    public string WindowTitle => current is HomeViewModel shown ? shown.Title : "Auto Remote";

    /// <summary>
    /// Opens the app: connects to the saved server, or asks for one when none is saved. A server that cannot be reached yet, such as one that is restarting after an update, is tried again in the background for a while.
    /// </summary>
    /// <returns>A task that completes once the first screen is showing.</returns>
    public async Task Start()
    {
        saved = await store.Load(CancellationToken.None);

        if (saved is null)
        {
            ShowConnect();
            return;
        }

        int run = ++retryRun;
        offline.Begin();
        Current = offline;
        DateTime? updateStart = await store.LoadUpdateStart(CancellationToken.None);

        try
        {
            IServerConnection opened = await factory.Connect(saved, CancellationToken.None);

            if (updateStart is not null)
            {
                await store.SaveUpdateStart(null, CancellationToken.None);
            }

            // Another server may have been connected to meanwhile.
            if (run != retryRun)
            {
                await opened.DisposeAsync();
                return;
            }

            await Open(opened, null);
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException)
        {
            if (run != retryRun)
            {
                return;
            }

            if (updateStart is { } started && exception is not UnauthorizedAccessException && DateTime.UtcNow - started < updateWaitFor)
            {
                _ = WaitForUpdate(saved, exception.Message, started + updateWaitFor);
                return;
            }

            if (updateStart is not null)
            {
                await store.SaveUpdateStart(null, CancellationToken.None);
            }

            GoOffline(exception.Message);

            if (exception is not UnauthorizedAccessException)
            {
                _ = Retry();
            }
        }
    }

    /// <summary>
    /// Brings a workspace to the front, as opening its notification does. Before the app is connected, which is when it was started by the notification, the request waits and is carried out as soon as the workspaces are shown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>A task that completes once the workspace is shown, or at once when the request is left waiting.</returns>
    public async Task Focus(Guid workspaceId)
    {
        if (home is { } shown && connection is not null && update is not { IsUpdating: true })
        {
            // Leaving a settings screen this way sends its edits as closing it would, and it stays when they are refused.
            if (current is EnvironmentViewModel environment && !await environment.Leave())
            {
                return;
            }

            Connect = null;
            Current = shown;
            await shown.Show(workspaceId);
        }
        else
        {
            requested = workspaceId;
        }
    }

    /// <summary>
    /// Replaces the connection with a fresh one after the app was away for a while, since a connection that was open then may have died without telling, and the screens read what they missed.
    /// </summary>
    /// <returns>A task that completes once the new connection is open or the server cannot be reached.</returns>
    public async Task Resume()
    {
        if (connection is not { } opened)
        {
            return;
        }

        try
        {
            await opened.Reconnect(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
        }
    }

    private void HomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.Title))
        {
            Raise(nameof(WindowTitle));
        }
    }

    private void ShowConnect()
    {
        ConnectViewModel asking = new(factory, saved, $"{info.Name} {info.Version}", locals, retryEvery);
        asking.Connected += async (opened, used) => await Accept(opened, used);
        asking.Cancelled += () => Connect = null;
        Connect = asking;
        _ = asking.Watch();
    }

    private async Task Accept(IServerConnection opened, ConnectionSettings used)
    {
        retryRun++;
        waitingRun++;
        saved = used;
        Connect = null;

        try
        {
            await store.Save(used, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        await Open(opened, null);
    }

    private void GoOffline(string message)
    {
        offline.Fail(message);
        Current = offline;
    }

    private async Task RetryNow()
    {
        int run = ++retryRun;
        offline.Begin();

        try
        {
            IServerConnection opened = await factory.Connect(saved!, CancellationToken.None);

            if (run == retryRun)
            {
                await Open(opened, null);
            }
            else
            {
                await opened.DisposeAsync();
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException)
        {
            if (run == retryRun)
            {
                GoOffline(exception.Message);
            }
        }
    }

    private async Task WaitForUpdate(ConnectionSettings settings, string error, DateTime end)
    {
        UpdateWaitViewModel waiting = new();
        string last = error;
        waiting.Closed += async () => await GiveUp(waiting, last);
        Current = waiting;

        while (ReferenceEquals(current, waiting) && DateTime.UtcNow < end)
        {
            await Task.Delay(retryEvery);

            if (!ReferenceEquals(current, waiting))
            {
                return;
            }

            IServerConnection opened;

            try
            {
                opened = await factory.Connect(settings, CancellationToken.None);
            }
            catch (UnauthorizedAccessException exception)
            {
                await GiveUp(waiting, exception.Message, false);
                return;
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                last = exception.Message;
                continue;
            }

            if (ReferenceEquals(current, waiting))
            {
                await store.SaveUpdateStart(null, CancellationToken.None);
                await Open(opened, null);
            }
            else
            {
                await opened.DisposeAsync();
            }

            return;
        }

        await GiveUp(waiting, last);
    }

    private async Task GiveUp(UpdateWaitViewModel waiting, string error, bool retry = true)
    {
        if (!ReferenceEquals(current, waiting))
        {
            return;
        }

        await store.SaveUpdateStart(null, CancellationToken.None);
        GoOffline(error);

        if (retry)
        {
            _ = Retry();
        }
    }

    private async Task WaitForServer(UpdateViewModel updating)
    {
        int run = ++waitingRun;
        await Task.Delay(updateWaitFor);

        if (run != waitingRun || !ReferenceEquals(update, updating) || updating.Phase != UpdatePhase.Waiting)
        {
            return;
        }

        await store.SaveUpdateStart(null, CancellationToken.None);
        await Close();
        GoOffline("The server did not come back after the update.");
        _ = Retry();
    }

    private async Task Retry()
    {
        int run = ++retryRun;
        DateTime end = DateTime.UtcNow + retryFor;

        while (DateTime.UtcNow < end)
        {
            await Task.Delay(retryEvery);

            if (run != retryRun || !ReferenceEquals(current, offline) || offline.IsConnecting)
            {
                return;
            }

            IServerConnection opened;

            try
            {
                opened = await factory.Connect(saved!, CancellationToken.None);
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                continue;
            }

            if (run == retryRun && ReferenceEquals(current, offline) && !offline.IsConnecting)
            {
                await Open(opened, null);
            }
            else
            {
                await opened.DisposeAsync();
            }

            return;
        }
    }

    private async Task Open(IServerConnection opened, Guid? focus)
    {
        if (!ReferenceEquals(connection, opened))
        {
            await Close();
        }

        connection = opened;
        UpdateViewModel updating = update ??= Track(opened);

        if (IsMismatched(opened))
        {
            VersionMismatchViewModel mismatch = new(info, opened, updating);
            mismatch.ChangeServerRequested += ShowConnect;
            Current = mismatch;
            home?.Dispose();
            home = null;
            return;
        }

        // The same connection keeps its main screen: another one would follow the server beside it and know nothing of the work it waits for.
        if (home is { } kept)
        {
            Current = kept;
            await kept.Start(Target(focus), false);
            return;
        }

        HomeViewModel opening = new(opened, layout, drafts, chime, null, notifier, keeper, recorder, newWindow, updating, preferences);
        home = opening;
        opening.IsInFront = isInFront;
        opening.ChangeServerRequested += ShowConnect;
        opening.NewWorkspaceRequested += async () =>
        {
            NewWorkspaceViewModel creating = new(opened);
            creating.Created += async workspace => await Open(opened, workspace.Id);
            creating.Cancelled += () => Current = opening;
            Current = creating;
            await creating.Open();
        };
        opening.MoveWorkspaceRequested += async workspace =>
        {
            MoveWorkspaceViewModel moving = new(opened, workspace);
            moving.Moved += async moved => await Open(opened, moved.Id);
            moving.Cancelled += () => Current = opening;
            Current = moving;
            await moving.Open();
        };
        opening.EnvironmentRequested += async () =>
        {
            EnvironmentViewModel configuring = new(opened, update);
            configuring.Closed += () => Current = opening;
            Current = configuring;
            await configuring.Load();
        };
        Current = opening;
        await opening.Start(Target(focus), false);
    }

    private Guid? Target(Guid? focus)
    {
        Guid? target = requested ?? focus;
        requested = null;
        return target;
    }

    private UpdateViewModel Track(IServerConnection opened)
    {
        UpdateViewModel tracking = new(info, opened, feed, updater, null, store);
        tracking.ServerReconnected += () => _ = Recheck();
        tracking.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UpdateViewModel.Phase))
            {
                ShowUpdate(tracking);
            }
        };
        _ = tracking.Watch();
        return tracking;
    }

    private bool IsMismatched(IServerConnection opened) => opened.ServerVersion != info.Version;

    private void ShowUpdate(UpdateViewModel updating)
    {
        if (updating.Phase == UpdatePhase.Waiting)
        {
            _ = WaitForServer(updating);
        }

        if (updating.IsUpdating && current is not UpdateViewModel)
        {
            beforeUpdate = current;
            Current = updating;
        }
        else if (!updating.IsUpdating && current is UpdateViewModel)
        {
            Current = beforeUpdate ?? offline;
            beforeUpdate = null;
        }
    }

    private async Task Recheck()
    {
        if (connection is not { } opened || update is not { IsInstalling: false })
        {
            return;
        }

        if (IsMismatched(opened) ? current is HomeViewModel : current is VersionMismatchViewModel)
        {
            await Open(opened, null);
        }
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

    private async Task Close()
    {
        if (connection is { } old)
        {
            connection = null;
            home?.Dispose();
            home = null;
            beforeUpdate = null;
            update?.Dispose();
            update = null;
            await old.DisposeAsync();
        }
    }
}
