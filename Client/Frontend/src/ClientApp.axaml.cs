namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The Avalonia application shared by every client head: the theme plus the root view wired to the real services.
/// </summary>
public class ClientApp : Avalonia.Application
{
    private readonly TimeSpan awayLimit = TimeSpan.FromSeconds(3);

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>
    /// Builds the root view wired to the real services, for heads that host the view themselves.
    /// </summary>
    /// <param name="head">The executable assembly of the head, whose version is reported to the server.</param>
    /// <param name="layout">How a focused workspace lays out its conversation and files.</param>
    /// <param name="dataFolder">The folder holding the saved settings, message box drafts and display preferences, or <see langword="null" /> for the <c>AutoRemote</c> folder of the user's application data.</param>
    /// <param name="chime">Plays the ding when a workspace becomes ready again, or <see langword="null" /> for silence.</param>
    /// <param name="notifier">Tells the user outside the app that a workspace they gave work to is ready, or <see langword="null" /> for no notifications.</param>
    /// <param name="keeper">Keeps the app alive while work this client gave a workspace runs, or <see langword="null" /> when the app is not stopped in the background.</param>
    /// <param name="recorder">Records speech for the voice input button of the message box, or <see langword="null" /> when this client cannot record, which hides the button.</param>
    /// <param name="newWindow">Opens another window of the app as a process of its own, or <see langword="null" /> when this client cannot, which hides the button.</param>
    /// <param name="updater">Installs a newer release over this app, or <see langword="null" /> when this app cannot update itself, in which case it still updates its server.</param>
    /// <param name="localServers">Whether the connect screen offers a button for each server on this machine that allows the account running the app, which only suits a desktop client.</param>
    /// <returns>The root view, already starting up.</returns>
    public MainView CreateMainView(Assembly head, ClientLayout layout, string? dataFolder = null, IChime? chime = null, IReadyNotifier? notifier = null, IWorkKeeper? keeper = null, IVoiceRecorder? recorder = null, INewWindow? newWindow = null, IClientUpdater? updater = null, bool localServers = false)
    {
        string folder = dataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoRemote");
        IAppInfo info = new IAppInfo.Factory().Create(head);
        LocalServers locals = new(new LocalEndpoint());
        MainViewModel model = new(info, new IServerConnection.Factory(new IMessageChannel.Factory(), new ConsoleLog(), null, localServers ? locals : null), new SettingsStore(Path.Combine(folder, "settings.json")), layout, new DraftStore(Path.Combine(folder, "drafts.json")), chime, notifier, keeper, recorder, newWindow, new IReleaseFeed.Factory().Create(), updater, null, null, localServers ? locals : null, new ViewPreferences(Path.Combine(folder, "preferences.json")));
        MainView view = new() { DataContext = model };
        _ = model.Start();

        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime lifetime)
        {
            DateTime? left = null;
            bool changed = false;
            model.PropertyChanged += (_, args) => changed |= left is not null && args.PropertyName == nameof(MainViewModel.Current);
            lifetime.Deactivated += (_, _) =>
            {
                model.IsInFront = false;
                left = DateTime.UtcNow;
                changed = false;
            };
            lifetime.Activated += (_, _) =>
            {
                model.IsInFront = true;

                if (left is { } at && DateTime.UtcNow - at > awayLimit)
                {
                    _ = model.Resume();
                }

                if (changed)
                {
                    view.Redraw();
                }

                left = null;
                changed = false;
            };
        }

        return view;
    }
}
