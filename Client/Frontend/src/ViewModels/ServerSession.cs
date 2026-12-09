namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One server the client keeps a connection to: owns the connection, its main screen and the screens that replace it, and keeps trying to reach the server while it is down.
/// </summary>
internal sealed class ServerSession : ServerChoice, IAsyncDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ServerSession" /> class.
    /// </summary>
    /// <param name="saved">The server.</param>
    /// <param name="services">What every session shares.</param>
    /// <param name="switcher">The dropdown of servers, shown in the sidebar of the screens of the session.</param>
    public ServerSession(SavedServer saved, ClientServices services, ServerSwitcherViewModel switcher)
    {
        Saved = saved;
        this.services = services;
        this.switcher = switcher;
        offline = new OfflineViewModel(switcher, true, services.Layout, saved.Connection.GuestKey is null);
        offline.RetryRequested += () => _ = RetryNow();
        offline.Begin();
        screen = offline;
    }

    private readonly ClientServices services;

    private readonly ServerSwitcherViewModel switcher;

    private readonly OfflineViewModel offline;

    private IServerConnection? connection;

    private HomeViewModel? home;

    private UpdateViewModel? update;

    private object? beforeUpdate;

    private object screen;

    private ServerState state = ServerState.Connecting;

    private SavedServer saved = null!;

    private bool isInFront;

    private int waitingRun;

    private int retryRun;

    /// <summary>
    /// Raised when the screen of the server changes.
    /// </summary>
    public event Action? ScreenChanged;

    /// <summary>
    /// Raised when the user asks to change the server's name, address or key.
    /// </summary>
    public event Action? ChangeServerRequested;

    /// <summary>
    /// Gets the server as saved.
    /// </summary>
    public SavedServer Saved
    {
        get => saved;
        private set
        {
            saved = value;
            Raise(nameof(Name));
        }
    }

    /// <summary>
    /// Gets a value indicating whether the session is a shared workspace, reached with a guest key, rather than a server.
    /// </summary>
    public bool IsGuest => saved.Connection.GuestKey is not null;

    /// <summary>
    /// Gets the identifier of the server.
    /// </summary>
    public Guid Id => saved.Id;

    /// <summary>
    /// Gets the name the server is listed under.
    /// </summary>
    public override string Name => saved.Name;

    /// <summary>
    /// Gets how the connection stands.
    /// </summary>
    public ServerState State
    {
        get => state;
        private set
        {
            if (Set(ref state, value))
            {
                Raise(nameof(Detail));
            }
        }
    }

    /// <summary>
    /// Gets a short note on the connection for the dropdown: empty while the server is connected.
    /// </summary>
    public override string Detail => state switch
    {
        ServerState.Connecting => "Connecting…",
        ServerState.Offline => "Offline",
        _ => home?.IsOffline == true ? "Reconnecting…" : string.Empty
    };

    /// <summary>
    /// Gets the view model of the screen the server shows now.
    /// </summary>
    public object Screen
    {
        get => screen;
        private set
        {
            if (Set(ref screen, value))
            {
                ScreenChanged?.Invoke();
            }
        }
    }

    /// <summary>
    /// Gets the main screen of the connected server, or <see langword="null" /> while it is not connected or its version differs.
    /// </summary>
    public HomeViewModel? Home => home;

    /// <summary>
    /// Gets or sets the workspace to show once the server is connected.
    /// </summary>
    public Guid? Requested { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user looks at this server: the app is in front and the server is the shown one.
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
    /// Connects to the server. One that cannot be reached yet, such as one that is restarting after an update, is tried again in the background for a while.
    /// </summary>
    /// <returns>A task that completes once the first screen of the server is showing.</returns>
    public async Task Start()
    {
        DateTime? updateStart = await services.Store.LoadUpdateStart(CancellationToken.None);

        try
        {
            IServerConnection opened = await services.Factory.Connect(saved.Connection, CancellationToken.None);

            if (updateStart is not null)
            {
                await services.Store.SaveUpdateStart(null, CancellationToken.None);
            }

            await Open(opened, null);
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException)
        {
            if (updateStart is { } started && exception is not UnauthorizedAccessException && DateTime.UtcNow - started < services.UpdateWait)
            {
                _ = WaitForUpdate(exception.Message, started + services.UpdateWait);
                return;
            }

            if (updateStart is not null)
            {
                await services.Store.SaveUpdateStart(null, CancellationToken.None);
            }

            GoOffline(exception.Message);

            if (exception is not UnauthorizedAccessException)
            {
                _ = Retry();
            }
        }
    }

    /// <summary>
    /// Replaces the connection with one that was opened for a changed address or key.
    /// </summary>
    /// <param name="changed">The server as changed.</param>
    /// <param name="opened">The open connection to it.</param>
    /// <returns>A task that completes once the server's screen is showing.</returns>
    public async Task Replace(SavedServer changed, IServerConnection opened)
    {
        retryRun++;
        waitingRun++;
        Saved = changed;
        await Open(opened, null);
    }

    /// <summary>
    /// Brings a workspace to the front, as opening its notification does. Before the server is connected the request waits and is carried out as soon as the workspaces are shown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>A task that completes once the workspace is shown, or at once when the request is left waiting.</returns>
    public async Task Focus(Guid workspaceId)
    {
        if (home is { } shown && connection is not null && update is not { IsUpdating: true })
        {
            // Leaving a settings screen this way sends its edits as closing it would, and it stays when they are refused.
            if (screen is EnvironmentViewModel environment)
            {
                if (!await environment.Leave())
                {
                    return;
                }

                environment.Dispose();
            }

            Screen = shown;
            await shown.Show(workspaceId);
        }
        else
        {
            Requested = workspaceId;
        }
    }

    /// <summary>
    /// Replaces the connection with a fresh one after the app was away for a while, since a connection that was open then may have died without telling, and the screens read what they missed.
    /// </summary>
    /// <returns>A task that completes once the new connection is open or the server cannot be reached.</returns>
    public async Task Resume()
    {
        if (connection is not { } current)
        {
            return;
        }

        try
        {
            await current.Reconnect(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Lets go of the connection and everything its screens opened.
    /// </summary>
    /// <returns>A task that completes once the connection is closed.</returns>
    public async ValueTask DisposeAsync()
    {
        retryRun++;
        waitingRun++;
        await Close();
    }

    private void GoOffline(string message)
    {
        offline.Fail(message);
        State = ServerState.Offline;
        Screen = offline;
    }

    private async Task RetryNow()
    {
        retryRun++;
        offline.Begin();
        State = ServerState.Connecting;

        try
        {
            IServerConnection opened = await services.Factory.Connect(saved.Connection, CancellationToken.None);
            await Open(opened, null);
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException)
        {
            GoOffline(exception.Message);
        }
    }

    private async Task WaitForUpdate(string error, DateTime end)
    {
        UpdateWaitViewModel waiting = new();
        string last = error;
        waiting.Closed += async () => await GiveUp(waiting, last);
        State = ServerState.Connecting;
        Screen = waiting;

        while (ReferenceEquals(screen, waiting) && DateTime.UtcNow < end)
        {
            await Task.Delay(services.RetryEvery);

            if (!ReferenceEquals(screen, waiting))
            {
                return;
            }

            IServerConnection opened;

            try
            {
                opened = await services.Factory.Connect(saved.Connection, CancellationToken.None);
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

            if (ReferenceEquals(screen, waiting))
            {
                await services.Store.SaveUpdateStart(null, CancellationToken.None);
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
        if (!ReferenceEquals(screen, waiting))
        {
            return;
        }

        await services.Store.SaveUpdateStart(null, CancellationToken.None);
        GoOffline(error);

        if (retry)
        {
            _ = Retry();
        }
    }

    private async Task WaitForServer(UpdateViewModel updating)
    {
        int run = ++waitingRun;
        await Task.Delay(services.UpdateWait);

        if (run != waitingRun || !ReferenceEquals(update, updating) || updating.Phase != UpdatePhase.Waiting)
        {
            return;
        }

        await services.Store.SaveUpdateStart(null, CancellationToken.None);
        await Close();
        GoOffline("The server did not come back after the update.");
        _ = Retry();
    }

    private async Task Retry()
    {
        int run = ++retryRun;
        DateTime end = DateTime.UtcNow + services.RetryFor;

        while (DateTime.UtcNow < end)
        {
            await Task.Delay(services.RetryEvery);

            if (run != retryRun || !ReferenceEquals(screen, offline) || offline.IsConnecting)
            {
                return;
            }

            IServerConnection opened;

            try
            {
                opened = await services.Factory.Connect(saved.Connection, CancellationToken.None);
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                continue;
            }

            if (run == retryRun && ReferenceEquals(screen, offline) && !offline.IsConnecting)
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
        State = ServerState.Connected;

        if (IsGuest && IsMismatched(opened))
        {
            await Close();
            GoOffline("The server runs another version of Auto Remote than this app.");
            return;
        }

        UpdateViewModel? updating = IsGuest ? null : update ??= Track(opened);

        if (updating is not null && IsMismatched(opened))
        {
            VersionMismatchViewModel mismatch = new(services.Info, opened, updating);
            mismatch.ChangeServerRequested += () => ChangeServerRequested?.Invoke();
            Screen = mismatch;
            home?.Dispose();
            home = null;
            return;
        }

        // The same connection keeps its main screen: another one would follow the server beside it and know nothing of the work it waits for.
        if (home is { } kept)
        {
            Screen = kept;
            await kept.Start(Target(focus), false);
            return;
        }

        HomeViewModel opening = new(opened, services.Layout, services.Drafts, services.Chime, null, services.Notifier, services.Keeper, services.Recorder, services.NewWindow, updating, services.Preferences) { Switcher = switcher };
        home = opening;
        opening.IsInFront = isInFront;
        opening.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(HomeViewModel.IsOffline))
            {
                Raise(nameof(Detail));
            }
        };
        opening.ChangeServerRequested += () => ChangeServerRequested?.Invoke();
        opening.NewWorkspaceRequested += async () =>
        {
            NewWorkspaceViewModel creating = new(opened);
            creating.Created += async workspace => await Open(opened, workspace.Id);
            creating.Cancelled += () => Screen = opening;
            Screen = creating;
            await creating.Open();
        };
        opening.MoveWorkspaceRequested += async workspace =>
        {
            MoveWorkspaceViewModel moving = new(opened, workspace);
            moving.Moved += async moved => await Open(opened, moved.Id);
            moving.Cancelled += () => Screen = opening;
            Screen = moving;
            await moving.Open();
        };
        opening.EnvironmentRequested += async () =>
        {
            EnvironmentViewModel configuring = new(opened, update);
            configuring.Closed += () =>
            {
                configuring.Dispose();
                Screen = opening;
            };
            Screen = configuring;
            await configuring.Load();
        };
        Screen = opening;
        await opening.Start(Target(focus), false);
    }

    private Guid? Target(Guid? focus)
    {
        Guid? target = Requested ?? focus;
        Requested = null;
        return target;
    }

    private UpdateViewModel Track(IServerConnection opened)
    {
        UpdateViewModel tracking = new(services.Info, opened, services.Feed, services.Updater, null, services.Store);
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

    private bool IsMismatched(IServerConnection opened) => opened.ServerVersion != services.Info.Version;

    private void ShowUpdate(UpdateViewModel updating)
    {
        if (updating.Phase == UpdatePhase.Waiting)
        {
            _ = WaitForServer(updating);
        }

        if (updating.IsUpdating && screen is not UpdateViewModel)
        {
            beforeUpdate = screen;
            Screen = updating;
        }
        else if (!updating.IsUpdating && screen is UpdateViewModel)
        {
            Screen = beforeUpdate ?? offline;
            beforeUpdate = null;
        }
    }

    private async Task Recheck()
    {
        if (connection is not { } opened || update is not { IsInstalling: false })
        {
            return;
        }

        if (IsMismatched(opened))
        {
            if (screen is HomeViewModel)
            {
                await Open(opened, null);
            }
        }
        else if (screen is VersionMismatchViewModel)
        {
            await Open(opened, null);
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
