namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The guest keys of one workspace, as the owner sees them in its settings: the keys with their use, creating a key and revoking one. A new key is shown once, as an invitation to copy, because the server keeps only a hash of it.
/// </summary>
internal sealed class GuestKeysViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GuestKeysViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="time">The clock that tells the day an expiry is counted from.</param>
    public GuestKeysViewModel(IServerConnection connection, Guid workspaceId, TimeProvider? time = null)
    {
        this.connection = connection;
        this.workspaceId = workspaceId;
        this.time = time ?? TimeProvider.System;
        CanManage = connection.Guest is null;
        CreateCommand = new AsyncCommand(_ => Create(false));
        ConfirmCommand = new AsyncCommand(_ => Create(true));
        DeclineCommand = new AsyncCommand(_ =>
        {
            Warning = null;
            return Task.CompletedTask;
        });
        RevokeCommand = new AsyncCommand(key => Revoke(key as GuestKeyRow));
        ToggleMergeCommand = new AsyncCommand(key => ToggleMerge(key as GuestKeyRow));
        EditCommand = new AsyncCommand(key =>
        {
            Edit(key as GuestKeyRow);
            return Task.CompletedTask;
        });
        CancelEditCommand = new AsyncCommand(_ =>
        {
            Edit(null);
            return Task.CompletedTask;
        });
        SaveEditCommand = new AsyncCommand(key => SaveEdit(key as GuestKeyRow));
        DismissCommand = new AsyncCommand(_ =>
        {
            Invitation = null;
            return Task.CompletedTask;
        });
    }

    private readonly IServerConnection connection;

    private bool isSimple;

    private readonly Guid workspaceId;

    private readonly TimeProvider time;

    private readonly string confirmation = "Guests of this workspace can run commands";

    private string label = string.Empty;

    private string email = string.Empty;

    private string days = string.Empty;

    private string uses = string.Empty;

    private string editedLabel = string.Empty;

    private string editedEmail = string.Empty;

    private bool isolate;

    private bool canIsolate;

    private string? warning;

    private string? invitation;

    /// <summary>
    /// Raised once a key was created, changed or revoked, which changes who the chat, the activity and the queue name.
    /// </summary>
    public event Action? NamingChanged;

    /// <summary>
    /// Gets a value indicating whether the keys can be managed, which a guest's connection cannot.
    /// </summary>
    public bool CanManage { get; }

    /// <summary>
    /// Gets the keys of the workspace, newest first.
    /// </summary>
    public ObservableCollection<GuestKeyRow> Keys { get; } = [];

    /// <summary>
    /// Gets or sets the label of the key to create, which says who it is for.
    /// </summary>
    public string Label
    {
        get => label;
        set => Set(ref label, value);
    }

    /// <summary>
    /// Gets or sets the email of who the key to create is for.
    /// </summary>
    public string Email
    {
        get => email;
        set => Set(ref email, value);
    }

    /// <summary>
    /// Gets or sets the new name of the key being edited.
    /// </summary>
    public string EditedLabel
    {
        get => editedLabel;
        set => Set(ref editedLabel, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the new email of the key being edited.
    /// </summary>
    public string EditedEmail
    {
        get => editedEmail;
        set => Set(ref editedEmail, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the number of days the key to create works for, or empty for a key that does not expire.
    /// </summary>
    public string Days
    {
        get => days;
        set => Set(ref days, value);
    }

    /// <summary>
    /// Gets or sets how many times the key to create may be used to connect, or empty for no limit.
    /// </summary>
    public string Uses
    {
        get => uses;
        set => Set(ref uses, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the workspace is made isolated before the key is created.
    /// </summary>
    public bool Isolate
    {
        get => isolate;
        set => Set(ref isolate, value);
    }

    /// <summary>
    /// Gets a value indicating whether the workspace can still be made isolated, which is offered with the key.
    /// </summary>
    public bool CanIsolate
    {
        get => canIsolate;
        private set => Set(ref canIsolate, value);
    }

    /// <summary>
    /// Gets the warning the owner has to confirm before the key is created, or <see langword="null" /> when there is none.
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
    /// Gets a value indicating whether a warning waits for confirmation.
    /// </summary>
    public bool HasWarning => warning is not null;

    /// <summary>
    /// Gets the invitation of the key that was just created, or <see langword="null" /> once it was dismissed.
    /// </summary>
    public string? Invitation
    {
        get => invitation;
        private set
        {
            if (Set(ref invitation, value))
            {
                Raise(nameof(HasInvitation));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the invitation of a new key shows.
    /// </summary>
    public bool HasInvitation => invitation is not null;

    /// <summary>
    /// Gets the command that creates a key.
    /// </summary>
    public AsyncCommand CreateCommand { get; }

    /// <summary>
    /// Gets the command that creates the key after the warning.
    /// </summary>
    public AsyncCommand ConfirmCommand { get; }

    /// <summary>
    /// Gets the command that drops the warning and creates nothing.
    /// </summary>
    public AsyncCommand DeclineCommand { get; }

    /// <summary>
    /// Gets the command that revokes the key given as its parameter.
    /// </summary>
    public AsyncCommand RevokeCommand { get; }

    /// <summary>
    /// Gets the command that gives a key merge access to pending changes or takes it away.
    /// </summary>
    public AsyncCommand ToggleMergeCommand { get; }

    /// <summary>
    /// Gets the command that opens the name and email of the key given as its parameter for editing.
    /// </summary>
    public AsyncCommand EditCommand { get; }

    /// <summary>
    /// Gets the command that leaves the key being edited as it was.
    /// </summary>
    public AsyncCommand CancelEditCommand { get; }

    /// <summary>
    /// Gets the command that saves the name and email of the key given as its parameter.
    /// </summary>
    public AsyncCommand SaveEditCommand { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the workspace is tracked in simple mode, where keys can have merge access.
    /// </summary>
    public bool IsSimple
    {
        get => isSimple;
        set => Set(ref isSimple, value);
    }

    /// <summary>
    /// Gets the command that hides the invitation of the new key.
    /// </summary>
    public AsyncCommand DismissCommand { get; }

    /// <summary>
    /// Reads the keys of the workspace.
    /// </summary>
    /// <returns>A task that completes once they are listed.</returns>
    public async Task Load()
    {
        if (!CanManage)
        {
            return;
        }

        IReadOnlyList<GuestKeyInfo>? read = null;

        if (await Attempt(async () => read = await connection.ListGuestKeys(workspaceId, CancellationToken.None)) && read is not null)
        {
            Show(read);
        }

        IsolationStatus? status = null;

        if (await Attempt(async () => status = await connection.GetIsolation(workspaceId, CancellationToken.None)) && status is not null)
        {
            CanIsolate = status.Available && !status.IsIsolated;

            if (!CanIsolate)
            {
                Isolate = false;
            }
        }
    }

    private void Show(IReadOnlyList<GuestKeyInfo> keys)
    {
        Keys.Clear();

        foreach (GuestKeyInfo key in keys.OrderByDescending(key => key.CreatedAt))
        {
            Keys.Add(new GuestKeyRow(key));
        }
    }

    private async Task Create(bool confirmed)
    {
        int? limit = null;
        DateTimeOffset? expires = null;

        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(email))
        {
            Error = "Enter a name and email for the key.";
            return;
        }

        if (!string.IsNullOrWhiteSpace(days))
        {
            if (!int.TryParse(days, out int count) || count < 1)
            {
                Error = "The days must be a whole number of at least 1.";
                return;
            }

            expires = time.GetUtcNow().AddDays(count);
        }

        if (!string.IsNullOrWhiteSpace(uses))
        {
            if (!int.TryParse(uses, out int count) || count < 1)
            {
                Error = "The uses must be a whole number of at least 1.";
                return;
            }

            limit = count;
        }

        (string Secret, IReadOnlyList<GuestKeyInfo> Keys)? made = null;

        try
        {
            if (isolate && canIsolate)
            {
                WorkspaceInfo? isolated = null;

                if (!await Attempt(async () => isolated = await connection.MakeIsolated(workspaceId, CancellationToken.None)) || isolated is null)
                {
                    return;
                }

                CanIsolate = false;
                Isolate = false;
            }

            if (await Attempt(async () => made = await connection.CreateGuestKey(workspaceId, label.Trim(), email.Trim(), expires, limit, confirmed, CancellationToken.None)) && made is { } result)
            {
                Warning = null;
                Show(result.Keys);
                NamingChanged?.Invoke();
                (string host, int port) = Split(connection.Address);
                Invitation = new Invitation(host, port, result.Secret).ToString();
                Label = string.Empty;
                Email = string.Empty;
                Days = string.Empty;
                Uses = string.Empty;
            }
        }
        finally
        {
            if (!confirmed && Error is { } message && message.StartsWith(confirmation, StringComparison.Ordinal))
            {
                Warning = message;
                Error = null;
            }
        }
    }

    private void Edit(GuestKeyRow? key)
    {
        EditedLabel = key?.Label ?? string.Empty;
        EditedEmail = key?.Email ?? string.Empty;

        for (int index = 0; index < Keys.Count; index++)
        {
            bool editing = Keys[index].Id == key?.Id;

            if (Keys[index].IsEditing != editing)
            {
                Keys[index] = Keys[index] with { IsEditing = editing };
            }
        }
    }

    private async Task SaveEdit(GuestKeyRow? key)
    {
        IReadOnlyList<GuestKeyInfo>? read = null;

        if (key is not null && await Attempt(async () => read = await connection.UpdateGuestKey(workspaceId, key.Id, editedLabel.Trim(), editedEmail.Trim(), CancellationToken.None)) && read is not null)
        {
            Show(read);
            NamingChanged?.Invoke();
        }
    }

    private async Task ToggleMerge(GuestKeyRow? key)
    {
        IReadOnlyList<GuestKeyInfo>? read = null;

        if (key is not null && await Attempt(async () => read = await connection.SetGuestKeyMerge(workspaceId, key.Id, !key.Info.CanMerge, CancellationToken.None)) && read is not null)
        {
            Show(read);
        }
    }

    private async Task Revoke(GuestKeyRow? key)
    {
        IReadOnlyList<GuestKeyInfo>? read = null;

        if (key is not null && await Attempt(async () => read = await connection.RevokeGuestKey(workspaceId, key.Id, CancellationToken.None)) && read is not null)
        {
            Show(read);
            NamingChanged?.Invoke();
        }
    }

    private (string Host, int Port) Split(string? address)
    {
        int colon = address?.LastIndexOf(':') ?? -1;
        return colon > 0 && int.TryParse(address![(colon + 1)..], out int port) ? (address[..colon], port) : (address ?? string.Empty, 0);
    }
}
