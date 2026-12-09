namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The screen for a server that is not connected, or for no server at all: the workspace sidebar with nothing to list, and what the connection is doing.
/// </summary>
internal sealed class OfflineViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="OfflineViewModel" /> class.
    /// </summary>
    /// <param name="switcher">The dropdown of servers shown in the sidebar.</param>
    /// <param name="hasServer">Whether the screen stands for a saved server, which can be tried again, rather than for none.</param>
    /// <param name="layout">How a focused workspace lays out its conversation and files.</param>
    /// <param name="canEdit">Whether the saved server can be changed, which a shared workspace cannot.</param>
    public OfflineViewModel(ServerSwitcherViewModel switcher, bool hasServer, ClientLayout layout, bool canEdit = true)
    {
        CanEdit = hasServer && canEdit;
        Switcher = switcher;
        HasServer = hasServer;
        IsDesktop = layout == ClientLayout.Panels;
        RetryCommand = new AsyncCommand(
            _ =>
            {
                RetryRequested?.Invoke();
                return Task.CompletedTask;
            },
            () => HasServer && !isConnecting);
    }

    private bool isConnecting;

    private string status = string.Empty;

    /// <summary>
    /// Raised when the user asks to try the server again.
    /// </summary>
    public event Action? RetryRequested;

    /// <summary>
    /// Gets the dropdown of servers.
    /// </summary>
    public ServerSwitcherViewModel Switcher { get; }

    /// <summary>
    /// Gets a value indicating whether the screen stands for a saved server.
    /// </summary>
    public bool HasServer { get; }

    /// <summary>
    /// Gets a value indicating whether the button that changes the saved server shows.
    /// </summary>
    public bool CanEdit { get; }

    /// <summary>
    /// Gets a value indicating whether the client is a desktop one, whose sidebar sits beside the content rather than covering it.
    /// </summary>
    public bool IsDesktop { get; }

    /// <summary>
    /// Gets a value indicating whether the server is being reached.
    /// </summary>
    public bool IsConnecting
    {
        get => isConnecting;
        private set
        {
            if (Set(ref isConnecting, value))
            {
                RetryCommand.Refresh();
                Raise(nameof(CanRetry));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the button that tries the server again shows.
    /// </summary>
    public bool CanRetry => HasServer && !isConnecting;

    /// <summary>
    /// Gets what the connection is doing, or why it failed.
    /// </summary>
    public string Status
    {
        get => status;
        private set
        {
            if (Set(ref status, value))
            {
                Raise(nameof(HasStatus));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether there is a status to show.
    /// </summary>
    public bool HasStatus => status.Length > 0;

    /// <summary>
    /// Gets the command that tries the server again.
    /// </summary>
    public AsyncCommand RetryCommand { get; }

    /// <summary>
    /// Shows that the server is being reached.
    /// </summary>
    public void Begin()
    {
        Error = null;
        Status = "Connecting…";
        IsConnecting = true;
    }

    /// <summary>
    /// Shows that the server could not be reached.
    /// </summary>
    /// <param name="message">Why.</param>
    public void Fail(string message)
    {
        Error = message;
        Status = message;
        IsConnecting = false;
    }
}
