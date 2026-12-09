namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The Shared entry of the dropdown and its screen: the shared workspaces the client opens with a guest key, each with its own connection, and the way to add one.
/// </summary>
internal sealed class SharedViewModel : ServerChoice
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SharedViewModel" /> class.
    /// </summary>
    /// <param name="switcher">The dropdown shown in the sidebar.</param>
    /// <param name="layout">How a focused workspace lays out its conversation and files.</param>
    public SharedViewModel(ServerSwitcherViewModel switcher, ClientLayout layout)
    {
        Switcher = switcher;
        IsDesktop = layout == ClientLayout.Panels;
        Workspaces.CollectionChanged += (_, _) => Raise(nameof(HasWorkspaces));
        AddCommand = new AsyncCommand(_ =>
        {
            AddRequested?.Invoke();
            return Task.CompletedTask;
        });
        OpenCommand = new AsyncCommand(workspace =>
        {
            if (workspace is ServerSession session)
            {
                Opened?.Invoke(session);
            }

            return Task.CompletedTask;
        });
        RemoveCommand = new AsyncCommand(workspace =>
        {
            Removing = workspace as ServerSession;
            return Task.CompletedTask;
        });
        KeepCommand = new AsyncCommand(_ =>
        {
            Removing = null;
            return Task.CompletedTask;
        });
        ConfirmRemoveCommand = new AsyncCommand(_ =>
        {
            if (removing is { } session)
            {
                Removing = null;
                RemoveRequested?.Invoke(session);
            }

            return Task.CompletedTask;
        });
    }

    private ServerSession? removing;

    /// <summary>
    /// Raised when the user asks to add a shared workspace.
    /// </summary>
    public event Action? AddRequested;

    /// <summary>
    /// Raised when the user opens a shared workspace.
    /// </summary>
    public event Action<ServerSession>? Opened;

    /// <summary>
    /// Raised when the user asks to remove a shared workspace.
    /// </summary>
    public event Action<ServerSession>? RemoveRequested;

    /// <inheritdoc />
    public override string Name => "Shared";

    /// <inheritdoc />
    public override string Detail => string.Empty;

    /// <summary>
    /// Gets the dropdown shown in the sidebar.
    /// </summary>
    public ServerSwitcherViewModel Switcher { get; }

    /// <summary>
    /// Gets a value indicating whether the client is a desktop one, whose sidebar sits beside the content rather than covering it.
    /// </summary>
    public bool IsDesktop { get; }

    /// <summary>
    /// Gets the shared workspaces, in the order they were added.
    /// </summary>
    public ObservableCollection<ServerSession> Workspaces { get; } = [];

    /// <summary>
    /// Gets a value indicating whether there is a shared workspace.
    /// </summary>
    public bool HasWorkspaces => Workspaces.Count > 0;

    /// <summary>
    /// Gets the command that asks to add a shared workspace.
    /// </summary>
    public AsyncCommand AddCommand { get; }

    /// <summary>
    /// Gets the command that opens the shared workspace given as its parameter.
    /// </summary>
    public AsyncCommand OpenCommand { get; }

    /// <summary>
    /// Gets the command that asks whether to remove the shared workspace given as its parameter.
    /// </summary>
    public AsyncCommand RemoveCommand { get; }

    /// <summary>
    /// Gets the command that keeps the shared workspace after all.
    /// </summary>
    public AsyncCommand KeepCommand { get; }

    /// <summary>
    /// Gets the command that removes the shared workspace.
    /// </summary>
    public AsyncCommand ConfirmRemoveCommand { get; }

    /// <summary>
    /// Gets the shared workspace that is asked about, or <see langword="null" /> when none is.
    /// </summary>
    public ServerSession? Removing
    {
        get => removing;
        private set
        {
            if (Set(ref removing, value))
            {
                Raise(nameof(IsRemoving));
                Raise(nameof(RemoveQuestion));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a removal is asked about.
    /// </summary>
    public bool IsRemoving => removing is not null;

    /// <summary>
    /// Gets the question that asks to confirm the removal.
    /// </summary>
    public string RemoveQuestion => removing is null ? string.Empty : $"Remove {removing.Name} from this app? The key stays valid until its owner revokes it.";
}
