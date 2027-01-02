namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The screen while the server is not connected: the workspace sidebar with nothing to list, and what the connection is doing.
/// </summary>
internal sealed class OfflineViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="OfflineViewModel" /> class.
    /// </summary>
    public OfflineViewModel()
    {
        RetryCommand = new AsyncCommand(
            _ =>
            {
                RetryRequested?.Invoke();
                return Task.CompletedTask;
            },
            () => CanRetry);
        ChangeServerCommand = new AsyncCommand(_ =>
        {
            ChangeServerRequested?.Invoke();
            return Task.CompletedTask;
        });
    }

    private bool isConnecting;

    private string status = string.Empty;

    /// <summary>
    /// Raised when the user asks to try the server again.
    /// </summary>
    public event Action? RetryRequested;

    /// <summary>
    /// Raised when the user asks to connect to a different server.
    /// </summary>
    public event Action? ChangeServerRequested;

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
    public bool CanRetry => !isConnecting;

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
    /// Gets the command that asks to change server.
    /// </summary>
    public AsyncCommand ChangeServerCommand { get; }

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
