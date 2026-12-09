namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The dropdown of the workspace sidebar that switches between the servers the client is connected to, with the buttons that add a server and change the shown one.
/// </summary>
internal sealed class ServerSwitcherViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ServerSwitcherViewModel" /> class.
    /// </summary>
    public ServerSwitcherViewModel()
    {
        Servers.CollectionChanged += (_, _) => Raise(nameof(HasServers));
        AddCommand = new AsyncCommand(_ =>
        {
            AddRequested?.Invoke();
            return Task.CompletedTask;
        });
        EditCommand = new AsyncCommand(
            _ =>
            {
                EditRequested?.Invoke();
                return Task.CompletedTask;
            },
            () => selected is ServerSession);
    }

    private ServerChoice? selected;

    /// <summary>
    /// Raised when the user picks an entry in the dropdown.
    /// </summary>
    public event Action<ServerChoice>? Chosen;

    /// <summary>
    /// Raised when the user asks to add a server.
    /// </summary>
    public event Action? AddRequested;

    /// <summary>
    /// Raised when the user asks to change the shown server.
    /// </summary>
    public event Action? EditRequested;

    /// <summary>
    /// Gets the entries: the servers in the order they were added, then the Shared entry.
    /// </summary>
    public ObservableCollection<ServerChoice> Servers { get; } = [];

    /// <summary>
    /// Gets a value indicating whether there is a server to switch to.
    /// </summary>
    public bool HasServers => Servers.Count > 0;

    /// <summary>
    /// Gets or sets the entry shown; setting it from the dropdown switches to it.
    /// </summary>
    public ServerChoice? Selected
    {
        get => selected;
        set
        {
            if (value is not null && !ReferenceEquals(value, selected))
            {
                Show(value);
                Chosen?.Invoke(value);
            }
        }
    }

    /// <summary>
    /// Gets the command that asks to add a server.
    /// </summary>
    public AsyncCommand AddCommand { get; }

    /// <summary>
    /// Gets the command that asks to change the shown server.
    /// </summary>
    public AsyncCommand EditCommand { get; }

    /// <summary>
    /// Adds a server before the Shared entry.
    /// </summary>
    /// <param name="server">The server.</param>
    public void Add(ServerSession server) => Servers.Insert(Servers.Count > 0 && Servers[^1] is SharedViewModel ? Servers.Count - 1 : Servers.Count, server);

    /// <summary>
    /// Marks an entry as the shown one without switching to it.
    /// </summary>
    /// <param name="server">The entry, or <see langword="null" /> for none.</param>
    public void Show(ServerChoice? server)
    {
        if (Set(ref selected, server, nameof(Selected)))
        {
            EditCommand.Refresh();
        }
    }
}
