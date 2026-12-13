namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The isolation of one workspace, as the owner sees it in its settings: moving the workspace into its own virtual machine, the machine's snapshots and the git login kept inside it.
/// </summary>
internal sealed class IsolationViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IsolationViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspaceId">The workspace.</param>
    public IsolationViewModel(IServerConnection connection, Guid workspaceId)
    {
        this.connection = connection;
        this.workspaceId = workspaceId;
        CanManage = connection.Guest is null;
        MakeCommand = new AsyncCommand(_ =>
        {
            Ask("Make this workspace isolated?", "It will work on a copy of the folder inside a virtual machine. This cannot be undone.", "Make Isolated", Make);
            return Task.CompletedTask;
        });
        SnapshotCommand = new AsyncCommand(_ => Snapshot());
        ResetCommand = new AsyncCommand(parameter =>
        {
            if (parameter is string name)
            {
                Ask($"Reset to '{name}'?", "Everything changed in the machine since then is lost.", "Reset", () => Reset(name));
            }

            return Task.CompletedTask;
        });
        DeleteCommand = new AsyncCommand(parameter =>
        {
            if (parameter is string name)
            {
                Ask($"Delete the snapshot '{name}'?", null, "Delete", () => Delete(name));
            }

            return Task.CompletedTask;
        });
        ConfirmCommand = new AsyncCommand(_ => Confirm());
        DeclineCommand = new AsyncCommand(_ =>
        {
            Warning = null;
            pending = null;
            return Task.CompletedTask;
        });
        SaveCredentialCommand = new AsyncCommand(_ => SaveCredential());
    }

    private readonly IServerConnection connection;

    private readonly Guid workspaceId;

    private bool isIsolated;

    private string? notice;

    private string snapshotName = string.Empty;

    private string gitHost = string.Empty;

    private string gitUser = string.Empty;

    private string gitSecret = string.Empty;

    private string? warning;

    private string? warningDetail;

    private string confirmText = string.Empty;

    private string? progress;

    private Func<Task>? pending;

    /// <summary>
    /// Raised once the workspace was moved into its own machine.
    /// </summary>
    public event Action? Isolated;

    /// <summary>
    /// Gets a value indicating whether isolation can be managed, which a guest's connection cannot.
    /// </summary>
    public bool CanManage { get; }

    /// <summary>
    /// Gets the snapshots of the workspace's machine.
    /// </summary>
    public ObservableCollection<string> Snapshots { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the workspace runs in its own machine.
    /// </summary>
    public bool IsIsolated
    {
        get => isIsolated;
        private set
        {
            if (Set(ref isIsolated, value))
            {
                Raise(nameof(CanMake));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the workspace can be moved into a machine: it is not isolated and the server can run machines.
    /// </summary>
    public bool CanMake => !isIsolated && notice is null;

    /// <summary>
    /// Gets what the user must do before the server can isolate a workspace, or <see langword="null" /> when it can.
    /// </summary>
    public string? Notice
    {
        get => notice;
        private set
        {
            if (Set(ref notice, value))
            {
                Raise(nameof(HasNotice));
                Raise(nameof(CanMake));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a notice shows.
    /// </summary>
    public bool HasNotice => notice is not null;

    /// <summary>
    /// Gets the question to confirm before the workspace is isolated or a snapshot is restored or deleted, or <see langword="null" />.
    /// </summary>
    public string? Warning
    {
        get => warning;
        private set
        {
            if (Set(ref warning, value))
            {
                Raise(nameof(HasWarning));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a question waits to be confirmed.
    /// </summary>
    public bool HasWarning => warning is not null;

    /// <summary>
    /// Gets what confirming the question does, or <see langword="null" /> when the question says it all.
    /// </summary>
    public string? WarningDetail
    {
        get => warningDetail;
        private set
        {
            if (Set(ref warningDetail, value))
            {
                Raise(nameof(HasWarningDetail));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether there is more to say about what waits to be confirmed.
    /// </summary>
    public bool HasWarningDetail => warningDetail is not null;

    /// <summary>
    /// Gets the text of the button that confirms.
    /// </summary>
    public string ConfirmText
    {
        get => confirmText;
        private set => Set(ref confirmText, value);
    }

    /// <summary>
    /// Gets what is taking a while, or <see langword="null" />.
    /// </summary>
    public string? Progress
    {
        get => progress;
        private set
        {
            if (Set(ref progress, value))
            {
                Raise(nameof(HasProgress));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether something is taking a while.
    /// </summary>
    public bool HasProgress => progress is not null;

    /// <summary>
    /// Gets the command that does what the question asked about.
    /// </summary>
    public AsyncCommand ConfirmCommand { get; }

    /// <summary>
    /// Gets the command that drops the question.
    /// </summary>
    public AsyncCommand DeclineCommand { get; }

    /// <summary>
    /// Gets or sets the name of the snapshot to take.
    /// </summary>
    public string SnapshotName
    {
        get => snapshotName;
        set => Set(ref snapshotName, value);
    }

    /// <summary>
    /// Gets or sets the git host a login is stored for.
    /// </summary>
    public string GitHost
    {
        get => gitHost;
        set => Set(ref gitHost, value);
    }

    /// <summary>
    /// Gets or sets the user of the git login.
    /// </summary>
    public string GitUser
    {
        get => gitUser;
        set => Set(ref gitUser, value);
    }

    /// <summary>
    /// Gets or sets the password or token of the git login.
    /// </summary>
    public string GitSecret
    {
        get => gitSecret;
        set => Set(ref gitSecret, value);
    }

    /// <summary>
    /// Gets the command that asks whether to move the workspace into its own machine.
    /// </summary>
    public AsyncCommand MakeCommand { get; }

    /// <summary>
    /// Gets the command that takes a snapshot.
    /// </summary>
    public AsyncCommand SnapshotCommand { get; }

    /// <summary>
    /// Gets the command that sets the machine back to the snapshot given as its parameter.
    /// </summary>
    public AsyncCommand ResetCommand { get; }

    /// <summary>
    /// Gets the command that deletes the snapshot given as its parameter.
    /// </summary>
    public AsyncCommand DeleteCommand { get; }

    /// <summary>
    /// Gets the command that stores the git login in the machine.
    /// </summary>
    public AsyncCommand SaveCredentialCommand { get; }

    /// <summary>
    /// Reads what the server offers and the state of the workspace's machine.
    /// </summary>
    /// <returns>A task that completes once it is read.</returns>
    public async Task Load()
    {
        if (!CanManage)
        {
            return;
        }

        IsolationStatus? read = null;

        if (await Attempt(async () => read = await connection.GetIsolation(workspaceId, CancellationToken.None)) && read is not null)
        {
            Show(read);
        }
    }

    private void Show(IsolationStatus status)
    {
        Notice = status.Notice;
        IsIsolated = status.IsIsolated;
        Snapshots.Clear();

        foreach (string snapshot in status.Snapshots)
        {
            Snapshots.Add(snapshot);
        }
    }

    private async Task Make()
    {
        WorkspaceInfo? made = null;

        Progress = "Making the virtual machine, which takes several minutes…";
        bool succeeded = await Attempt(async () => made = await connection.MakeIsolated(workspaceId, CancellationToken.None));
        Progress = null;

        if (succeeded && made is not null)
        {
            await Load();
            Isolated?.Invoke();
        }
    }

    private async Task Snapshot()
    {
        if (string.IsNullOrWhiteSpace(snapshotName))
        {
            Error = "Enter a name for the snapshot.";
            return;
        }

        IsolationStatus? read = null;

        if (await Attempt(async () => read = await connection.CreateSnapshot(workspaceId, snapshotName.Trim(), CancellationToken.None)) && read is not null)
        {
            SnapshotName = string.Empty;
            Show(read);
        }
    }

    private void Ask(string question, string? detail, string confirm, Func<Task> action)
    {
        WarningDetail = detail;
        ConfirmText = confirm;
        pending = action;
        Warning = question;
    }

    private async Task Confirm()
    {
        Func<Task>? action = pending;
        pending = null;
        Warning = null;

        if (action is not null)
        {
            await action();
        }
    }

    private async Task Reset(string name)
    {
        IsolationStatus? read = null;

        if (await Attempt(async () => read = await connection.ResetToSnapshot(workspaceId, name, CancellationToken.None)) && read is not null)
        {
            Show(read);
        }
    }

    private async Task Delete(string name)
    {
        IsolationStatus? read = null;

        if (await Attempt(async () => read = await connection.DeleteSnapshot(workspaceId, name, CancellationToken.None)) && read is not null)
        {
            Show(read);
        }
    }

    private async Task SaveCredential()
    {
        if (string.IsNullOrWhiteSpace(gitHost) || string.IsNullOrWhiteSpace(gitUser) || string.IsNullOrEmpty(gitSecret))
        {
            Error = "Enter the host, user and token.";
            return;
        }

        if (await Attempt(() => connection.SetGitCredential(workspaceId, gitHost.Trim(), gitUser.Trim(), gitSecret, CancellationToken.None)))
        {
            GitSecret = string.Empty;
        }
    }
}
