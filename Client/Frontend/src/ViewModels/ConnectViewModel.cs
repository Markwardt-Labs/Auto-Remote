namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The dialog that adds a server or changes a saved one: asks for its name, host, port and access key.
/// </summary>
internal sealed class ConnectViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectViewModel" /> class.
    /// </summary>
    /// <param name="factory">Opens the connection.</param>
    /// <param name="initial">The saved server to change, or <see langword="null" /> to add a new one.</param>
    /// <param name="version">The product name and version to show.</param>
    /// <param name="locals">Finds the servers on this machine, or <see langword="null" /> when this client does not offer to connect to one.</param>
    /// <param name="rescan">How often to look for servers on this machine again, or <see langword="null" /> for every three seconds.</param>
    public ConnectViewModel(IServerConnection.IFactory factory, SavedServer? initial, string version, ILocalServers? locals = null, TimeSpan? rescan = null)
    {
        this.factory = factory;
        this.locals = locals;
        this.rescan = rescan ?? TimeSpan.FromSeconds(3);
        this.initial = initial;
        Version = version;
        name = initial?.Name ?? string.Empty;
        host = initial?.Connection.Host ?? string.Empty;
        port = initial?.Connection.Port.ToString() ?? "52679";
        accessKey = initial?.Connection.AccessKey ?? string.Empty;
        ConnectCommand = new AsyncCommand(_ => Connect());
        CancelCommand = new AsyncCommand(_ =>
        {
            Cancelled?.Invoke();
            return Task.CompletedTask;
        });
        RemoveCommand = new AsyncCommand(_ =>
        {
            IsConfirmingRemove = true;
            return Task.CompletedTask;
        });
        KeepCommand = new AsyncCommand(_ =>
        {
            IsConfirmingRemove = false;
            return Task.CompletedTask;
        });
        ConfirmRemoveCommand = new AsyncCommand(_ =>
        {
            Removed?.Invoke();
            return Task.CompletedTask;
        });
    }

    private readonly IServerConnection.IFactory factory;

    private readonly SavedServer? initial;

    private readonly ILocalServers? locals;

    private readonly TimeSpan rescan;

    private readonly CancellationTokenSource stopping = new();

    private string name;

    private string host;

    private string port;

    private string accessKey;

    private bool isConfirmingRemove;

    /// <summary>
    /// Raised with the open connection and the server it was opened for; a changed server keeps its identifier.
    /// </summary>
    public event Action<IServerConnection, SavedServer>? Connected;

    /// <summary>
    /// Raised when the dialog is closed without connecting.
    /// </summary>
    public event Action? Cancelled;

    /// <summary>
    /// Raised when removing the server was confirmed.
    /// </summary>
    public event Action? Removed;

    /// <summary>
    /// Gets the product name and version.
    /// </summary>
    public string Version { get; }

    /// <summary>
    /// Gets a value indicating whether a saved server is changed, which can also be removed, rather than a new one added.
    /// </summary>
    public bool IsEditing => initial is not null;

    /// <summary>
    /// Gets the title of the dialog.
    /// </summary>
    public string Title => IsEditing ? "Edit Server" : "Add Server";

    /// <summary>
    /// Gets or sets the name the server is listed under; the host name when left empty.
    /// </summary>
    public string Name
    {
        get => name;
        set => Set(ref name, value);
    }

    /// <summary>
    /// Gets a value indicating whether the user was asked to confirm removing the server.
    /// </summary>
    public bool IsConfirmingRemove
    {
        get => isConfirmingRemove;
        private set
        {
            if (Set(ref isConfirmingRemove, value))
            {
                Raise(nameof(CanRemove));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the button that starts removing the server shows.
    /// </summary>
    public bool CanRemove => IsEditing && !isConfirmingRemove;

    /// <summary>
    /// Gets the question that asks to confirm removing the server.
    /// </summary>
    public string RemoveQuestion => $"Remove {initial?.Name} from this client?";

    /// <summary>
    /// Gets or sets the server host name or address.
    /// </summary>
    public string Host
    {
        get => host;
        set => Set(ref host, value);
    }

    /// <summary>
    /// Gets or sets the server TCP port as typed.
    /// </summary>
    public string Port
    {
        get => port;
        set => Set(ref port, value);
    }

    /// <summary>
    /// Gets or sets the access key.
    /// </summary>
    public string AccessKey
    {
        get => accessKey;
        set => Set(ref accessKey, value);
    }

    /// <summary>
    /// Gets the command that connects.
    /// </summary>
    public AsyncCommand ConnectCommand { get; }

    /// <summary>
    /// Gets the command that closes the dialog without connecting.
    /// </summary>
    public AsyncCommand CancelCommand { get; }

    /// <summary>
    /// Gets the command that asks whether to remove the server.
    /// </summary>
    public AsyncCommand RemoveCommand { get; }

    /// <summary>
    /// Gets the command that keeps the server after all.
    /// </summary>
    public AsyncCommand KeepCommand { get; }

    /// <summary>
    /// Gets the command that removes the server.
    /// </summary>
    public AsyncCommand ConfirmRemoveCommand { get; }

    /// <summary>
    /// Gets the buttons that connect to a server on this machine, one for each that allows this account.
    /// </summary>
    public ObservableCollection<LocalServerChoice> LocalServers { get; } = [];

    /// <summary>
    /// Gets a value indicating whether a server on this machine can be connected to with one button.
    /// </summary>
    public bool HasLocalServers => LocalServers.Count > 0;

    /// <summary>
    /// Shows a failure, such as a failed automatic reconnect, on this screen.
    /// </summary>
    /// <param name="message">The failure message.</param>
    public void Fail(string message) => Error = message;

    /// <summary>
    /// Looks for servers on this machine now and then again every few seconds, so that one that starts later shows up, until <see cref="Stop" /> is called. Does nothing without a way to find them.
    /// </summary>
    /// <returns>A task that ends once <see cref="Stop" /> was called.</returns>
    public async Task Watch()
    {
        if (locals is null)
        {
            return;
        }

        try
        {
            while (!stopping.IsCancellationRequested)
            {
                Show(await locals.Find(stopping.Token));
                await Task.Delay(rescan, stopping.Token);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Stops looking for servers on this machine, because another screen replaced this one.
    /// </summary>
    public void Stop() => stopping.Cancel();

    private void Show(IReadOnlyList<LocalServer> servers)
    {
        if (servers.Select(server => server.Port).SequenceEqual(LocalServers.Select(choice => choice.Port)))
        {
            return;
        }

        LocalServers.Clear();

        foreach (LocalServer server in servers)
        {
            LocalServers.Add(new LocalServerChoice(server.Port, servers.Count == 1 ? "Connect to Local Server" : $"Connect to Local Server (Port {server.Port})", new AsyncCommand(_ => ConnectLocal(server.Port))));
        }

        Raise(nameof(HasLocalServers));
    }

    private async Task ConnectLocal(int serverPort)
    {
        ConnectionSettings settings = new() { Host = IPAddress.Loopback.ToString(), Port = serverPort, AccessKey = string.Empty, Local = true };
        IServerConnection? connection = null;

        if (await Attempt(async () => connection = await factory.Connect(settings, CancellationToken.None)) && connection is not null)
        {
            Connected?.Invoke(connection, Save(settings, "Local Server"));
        }
    }

    private SavedServer Save(ConnectionSettings settings, string fallbackName) => new() { Id = initial?.Id ?? Guid.NewGuid(), Name = string.IsNullOrWhiteSpace(name) ? fallbackName : name.Trim(), Connection = settings };

    private async Task Connect()
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            Error = "Enter the server host.";
            return;
        }

        if (!int.TryParse(port, out int number) || number is < 1 or > 65535)
        {
            Error = "The port must be a number from 1 to 65535.";
            return;
        }

        if (string.IsNullOrEmpty(accessKey))
        {
            Error = "Enter the access key.";
            return;
        }

        ConnectionSettings settings = new() { Host = host.Trim(), Port = number, AccessKey = accessKey };
        IServerConnection? connection = null;

        if (await Attempt(async () => connection = await factory.Connect(settings, CancellationToken.None)) && connection is not null)
        {
            Connected?.Invoke(connection, Save(settings, settings.Host));
        }
    }
}
