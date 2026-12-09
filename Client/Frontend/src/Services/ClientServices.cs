namespace Markwardt.AutoRemote.Client;

/// <summary>
/// What every server session of the client shares: the app, the way servers are reached and the platform services.
/// </summary>
internal sealed record ClientServices
{
    /// <summary>
    /// Gets what is known about the app, such as its version.
    /// </summary>
    public required IAppInfo Info { get; init; }

    /// <summary>
    /// Gets the maker of the connections to servers.
    /// </summary>
    public required IServerConnection.IFactory Factory { get; init; }

    /// <summary>
    /// Gets where the servers and the update wait are kept.
    /// </summary>
    public required ISettingsStore Store { get; init; }

    /// <summary>
    /// Gets how a focused workspace lays out its conversation and files.
    /// </summary>
    public ClientLayout Layout { get; init; } = ClientLayout.Tabs;

    /// <summary>
    /// Gets where the text typed in each workspace's message box is kept, or <see langword="null" /> to keep none.
    /// </summary>
    public IDraftStore? Drafts { get; init; }

    /// <summary>
    /// Gets the player of the ding when a workspace becomes ready again, or <see langword="null" /> for silence.
    /// </summary>
    public IChime? Chime { get; init; }

    /// <summary>
    /// Gets what tells the user outside the app that a workspace is ready, or <see langword="null" /> for no notifications.
    /// </summary>
    public IReadyNotifier? Notifier { get; init; }

    /// <summary>
    /// Gets what keeps the app alive while work this client gave a workspace runs, or <see langword="null" /> when the app is not stopped in the background.
    /// </summary>
    public IWorkKeeper? Keeper { get; init; }

    /// <summary>
    /// Gets the recorder of speech for voice input, or <see langword="null" /> when this client cannot record.
    /// </summary>
    public IVoiceRecorder? Recorder { get; init; }

    /// <summary>
    /// Gets what opens another window of the app, or <see langword="null" /> when this client cannot.
    /// </summary>
    public INewWindow? NewWindow { get; init; }

    /// <summary>
    /// Gets what tells which releases there are to update to, or <see langword="null" /> when no update is offered.
    /// </summary>
    public IReleaseFeed? Feed { get; init; }

    /// <summary>
    /// Gets what installs a release in place of the app, or <see langword="null" /> when no update is offered.
    /// </summary>
    public IClientUpdater? Updater { get; init; }

    /// <summary>
    /// Gets how long to wait between attempts to connect again.
    /// </summary>
    public TimeSpan RetryEvery { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Gets how long a server that cannot be reached is tried again.
    /// </summary>
    public TimeSpan RetryFor { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Gets how long to wait for a server to come back after an update.
    /// </summary>
    public TimeSpan UpdateWait { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets what finds the servers on this machine, or <see langword="null" /> when this client does not offer to connect to one.
    /// </summary>
    public ILocalServers? Locals { get; init; }

    /// <summary>
    /// Gets where display choices such as numbered markdown sections are kept, or <see langword="null" /> to keep none.
    /// </summary>
    public IViewPreferences? Preferences { get; init; }
}
