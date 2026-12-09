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
            () => selected is not null);
    }

    private ServerSession? selected;

    /// <summary>
    /// Raised when the user picks a server in the dropdown.
    /// </summary>
    public event Action<ServerSession>? Chosen;

    /// <summary>
    /// Raised when the user asks to add a server.
    /// </summary>
    public event Action? AddRequested;

    /// <summary>
    /// Raised when the user asks to change the shown server.
    /// </summary>
    public event Action? EditRequested;

    /// <summary>
    /// Gets the servers, in the order they were added.
    /// </summary>
    public ObservableCollection<ServerSession> Servers { get; } = [];

    /// <summary>
    /// Gets a value indicating whether there is a server to switch to.
    /// </summary>
    public bool HasServers => Servers.Count > 0;

    /// <summary>
    /// Gets or sets the server shown; setting it from the dropdown switches to it.
    /// </summary>
    public ServerSession? Selected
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
    /// Marks a server as the shown one without switching to it.
    /// </summary>
    /// <param name="server">The server, or <see langword="null" /> for none.</param>
    public void Show(ServerSession? server)
    {
        if (Set(ref selected, server, nameof(Selected)))
        {
            EditCommand.Refresh();
        }
    }
}
