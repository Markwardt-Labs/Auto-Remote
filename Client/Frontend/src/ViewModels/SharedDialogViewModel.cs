namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The dialog that adds a shared workspace: asks for the invitation the owner gave out and a name for it.
/// </summary>
internal sealed class SharedDialogViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SharedDialogViewModel" /> class.
    /// </summary>
    /// <param name="factory">Opens the connection.</param>
    /// <param name="version">The product name and version to show.</param>
    public SharedDialogViewModel(IServerConnection.IFactory factory, string version)
    {
        this.factory = factory;
        Version = version;
        ConnectCommand = new AsyncCommand(_ => Connect());
        CancelCommand = new AsyncCommand(_ =>
        {
            Cancelled?.Invoke();
            return Task.CompletedTask;
        });
    }

    private readonly IServerConnection.IFactory factory;

    private string key = string.Empty;

    private string name = string.Empty;

    /// <summary>
    /// Raised when the guest key opened a connection; the dialog then has nothing left to do.
    /// </summary>
    public event Action<IServerConnection, SavedServer>? Connected;

    /// <summary>
    /// Raised when the user closes the dialog without connecting.
    /// </summary>
    public event Action? Cancelled;

    /// <summary>
    /// Gets the product name and version.
    /// </summary>
    public string Version { get; }

    /// <summary>
    /// Gets or sets the invitation, which holds the address and the key.
    /// </summary>
    public string Key
    {
        get => key;
        set => Set(ref key, value);
    }

    /// <summary>
    /// Gets or sets the name the shared workspace is listed under; the workspace's own name when empty.
    /// </summary>
    public string Name
    {
        get => name;
        set => Set(ref name, value);
    }

    /// <summary>
    /// Gets the command that connects.
    /// </summary>
    public AsyncCommand ConnectCommand { get; }

    /// <summary>
    /// Gets the command that closes the dialog.
    /// </summary>
    public AsyncCommand CancelCommand { get; }

    private async Task Connect()
    {
        Invitation? invitation = Invitation.Parse(key);

        if (invitation is null)
        {
            Error = "Paste the invitation the owner gave you.";
            return;
        }

        ConnectionSettings settings = new() { Host = invitation.Host, Port = invitation.Port, AccessKey = string.Empty, GuestKey = invitation.Key };
        IServerConnection? connection = null;

        if (await Attempt(async () => connection = await factory.Connect(settings, CancellationToken.None)) && connection is not null)
        {
            string workspace = connection.Guest?.WorkspaceName ?? invitation.Host;
            Connected?.Invoke(connection, new SavedServer { Id = Guid.NewGuid(), Name = string.IsNullOrWhiteSpace(name) ? workspace : name.Trim(), Connection = settings });
        }
    }
}
