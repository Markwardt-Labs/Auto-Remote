namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The settings of one workspace's AI session: how capable it is, how hard it thinks, what it may do and its standing instructions, plus the saved prompts the workspace has of its own and which of the global ones it offers. The provider is fixed when the workspace is created and only shown. Edits are pending and are sent to the server together by <see cref="Apply" /> when the settings are closed; the server reads the values from the session and writes them back to it, so nothing is kept here beyond what is on screen.
/// </summary>
internal sealed class SettingsViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace.</param>
    public SettingsViewModel(IServerConnection connection, WorkspaceInfo workspace)
    {
        this.connection = connection;
        ProviderName = workspace.Service.Label();
        workspaceId = workspace.Id;
        HasSessionSettings = workspace.Side is null;
        SavedPrompts.Edited += () =>
        {
            IReadOnlyList<SavedPrompt> own = SavedPrompts.Build();
            Edit(settings => settings with { SavedPrompts = own });
        };
        ClearStatusMinutesCommand = new AsyncCommand(_ =>
        {
            StatusMinutes = null;
            return Task.CompletedTask;
        });
        _ = Load();
    }

    private readonly IServerConnection connection;

    private readonly Guid workspaceId;

    private WorkspaceSettings current = new();

    private WorkspaceSettings pending = new();

    private IReadOnlyList<DetailLine> details = [];

    private readonly List<Func<WorkspaceSettings, WorkspaceSettings>> changes = [];

    private int edits;

    private bool loaded;

    private string? trackingError;

    private bool isLocked;

    /// <summary>
    /// Gets the name of the provider the workspace runs on, which never changes.
    /// </summary>
    public string ProviderName { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the settings can only be read, which is the case while the workspace runs a task another server delegated; closing them then sends nothing.
    /// </summary>
    public bool IsLocked
    {
        get => isLocked;
        set
        {
            if (Set(ref isLocked, value))
            {
                Raise(nameof(CanEdit));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the settings can be changed.
    /// </summary>
    public bool CanEdit => !isLocked;

    /// <summary>
    /// Gets the capabilities to choose from.
    /// </summary>
    public IReadOnlyList<Choice<AiCapability>> Capabilities { get; } = [.. Enum.GetValues<AiCapability>().Select(value => new Choice<AiCapability>(value, value.ToString()))];

    /// <summary>
    /// Gets the efforts to choose from.
    /// </summary>
    public IReadOnlyList<Choice<AiEffort>> Efforts { get; } = [.. Enum.GetValues<AiEffort>().Select(value => new Choice<AiEffort>(value, value.ToString()))];

    /// <summary>
    /// Gets what the session says about how it runs (the model it chose and the settings it runs that model with).
    /// </summary>
    public IReadOnlyList<DetailLine> Details => details;

    /// <summary>
    /// Gets a value indicating whether the session says anything about how it runs.
    /// </summary>
    public bool HasDetails => details.Count > 0;

    /// <summary>
    /// Gets a value indicating whether something was changed that <see cref="Apply" /> has not sent yet.
    /// </summary>
    public bool HasPending => Differs(pending, current);

    /// <summary>
    /// Gets or sets the capability, which decides the model.
    /// </summary>
    // A combo box writes back what it shows, a default before the settings were read, which as an edit would replace what the server has.
    public Choice<AiCapability> SelectedCapability
    {
        get => Capabilities.First(choice => choice.Value == pending.Capability);
        set
        {
            if (value is not null && value.Value != pending.Capability)
            {
                Edit(settings => settings with { Capability = value.Value });
            }
        }
    }

    /// <summary>
    /// Gets or sets the effort.
    /// </summary>
    public Choice<AiEffort> SelectedEffort
    {
        get => Efforts.First(choice => choice.Value == pending.Effort);
        set
        {
            if (value is not null && value.Value != pending.Effort)
            {
                Edit(settings => settings with { Effort = value.Value });
            }
        }
    }

    /// <summary>
    /// Gets the ways a workspace can track its history.
    /// </summary>
    public IReadOnlyList<Choice<TrackingMode>> Trackings { get; } = [.. Enum.GetValues<TrackingMode>().Select(value => new Choice<TrackingMode>(value, value.ToString()))];

    /// <summary>
    /// Gets or sets how the history of the workspace is tracked.
    /// </summary>
    public Choice<TrackingMode> SelectedTracking
    {
        get => Trackings.First(choice => choice.Value == pending.Tracking);
        set
        {
            if (value is not null && value.Value != pending.Tracking)
            {
                TrackingError = null;
                Edit(settings => settings with { Tracking = value.Value });
            }
        }
    }

    /// <summary>
    /// Gets why the server refused the tracking that was picked, or <see langword="null" />. The pick is taken back then, so that it does not keep the rest of the settings from being applied.
    /// </summary>
    public string? TrackingError
    {
        get => trackingError;
        private set
        {
            if (Set(ref trackingError, value))
            {
                Raise(nameof(HasTrackingError));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the picked tracking was refused.
    /// </summary>
    public bool HasTrackingError => trackingError is not null;

    /// <summary>
    /// Gets a value indicating whether the workspace is tracked in simple mode, which has changes that can be merged.
    /// </summary>
    public bool IsSimple => pending.Tracking == TrackingMode.Simple;

    /// <summary>
    /// Gets a value indicating whether the owner's commit name is set here: for a tracked workspace, not one of its sessions, which use the workspace's.
    /// </summary>
    public bool IsTracked => HasSessionSettings && pending.Tracking != TrackingMode.None;

    /// <summary>
    /// Gets or sets the name the owner's commits and those the server makes by itself are made with.
    /// </summary>
    public string CommitName
    {
        get => pending.CommitName ?? string.Empty;
        set
        {
            if ((value ?? string.Empty) != CommitName)
            {
                Edit(settings => settings with { CommitName = value });
            }
        }
    }

    /// <summary>
    /// Gets the name that applies while the workspace has none, from the server settings.
    /// </summary>
    public string GlobalCommitName => pending.GlobalCommitName ?? string.Empty;

    /// <summary>
    /// Gets the email that applies while the workspace has none, from the server settings.
    /// </summary>
    public string GlobalCommitEmail => pending.GlobalCommitEmail ?? string.Empty;

    /// <summary>
    /// Gets or sets the email that goes with <see cref="CommitName" />.
    /// </summary>
    public string CommitEmail
    {
        get => pending.CommitEmail ?? string.Empty;
        set
        {
            if ((value ?? string.Empty) != CommitEmail)
            {
                Edit(settings => settings with { CommitEmail = value });
            }
        }
    }

    /// <summary>
    /// Gets the choices of which pending changes are merged once they are marked complete.
    /// </summary>
    public IReadOnlyList<Choice<AutoMergeMode>> AutoMerges { get; } = [.. Enum.GetValues<AutoMergeMode>().Select(value => new Choice<AutoMergeMode>(value, value.ToString()))];

    /// <summary>
    /// Gets or sets which pending changes are marked to be merged once they are marked complete.
    /// </summary>
    public Choice<AutoMergeMode> SelectedAutoMerge
    {
        get => AutoMerges.First(choice => choice.Value == pending.AutoMerge);
        set
        {
            if (value is not null && value.Value != pending.AutoMerge)
            {
                Edit(settings => settings with { AutoMerge = value.Value });
            }
        }
    }

    /// <summary>
    /// Gets or sets whether the AI is sandboxed: it has no shell and reaches no files outside the workspace but what the server shares with it.
    /// </summary>
    public bool IsSandboxed
    {
        get => pending.IsSandboxed;
        set => Edit(settings => settings with { IsSandboxed = value });
    }

    /// <summary>
    /// Gets or sets whether the AI may use the web.
    /// </summary>
    public bool IsWebAllowed
    {
        get => pending.IsWebAllowed;
        set => Edit(settings => settings with { IsWebAllowed = value });
    }

    /// <summary>
    /// Gets or sets whether the AI may delegate tasks to paired servers, which sends them the code of the workspace.
    /// </summary>
    public bool IsDelegationAllowed
    {
        get => pending.IsDelegationAllowed;
        set => Edit(settings => settings with { IsDelegationAllowed = value });
    }

    /// <summary>
    /// Gets or sets whether the AI may generate images.
    /// </summary>
    public bool IsImageGenerationAllowed
    {
        get => pending.IsImageGenerationAllowed;
        set => Edit(settings => settings with { IsImageGenerationAllowed = value });
    }

    /// <summary>
    /// Gets or sets the standing instructions the AI is given.
    /// </summary>
    public string Instructions
    {
        get => pending.Instructions ?? string.Empty;
        set => Edit(settings => settings with { Instructions = value });
    }

    /// <summary>
    /// Gets the saved prompts the workspace has of its own.
    /// </summary>
    public SavedPromptListViewModel SavedPrompts { get; } = new();

    /// <summary>
    /// Gets the saved prompts of the global settings, each of which this workspace offers unless it is turned off.
    /// </summary>
    public ObservableCollection<InheritedPromptViewModel> GlobalPrompts { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the global settings have any saved prompt.
    /// </summary>
    public bool HasGlobalPrompts => GlobalPrompts.Count > 0;

    /// <summary>
    /// Gets or sets how often, in minutes, the AI of this workspace is told to report its status; empty uses the interval of the global settings.
    /// </summary>
    public decimal? StatusMinutes
    {
        get => pending.StatusMinutes;
        set
        {
            Edit(settings => settings with { StatusMinutes = value is { } minutes ? (int)Math.Clamp(Math.Round(minutes), 1, 1440) : null });
            Raise(nameof(StatusMinutes));
        }
    }

    /// <summary>
    /// Gets the status interval of the global settings, which applies while this workspace has none of its own.
    /// </summary>
    public int GlobalStatusMinutes => pending.GlobalStatusMinutes;

    /// <summary>
    /// Gets the command that clears the status interval of this workspace, so that the global one is used again.
    /// </summary>
    public AsyncCommand ClearStatusMinutesCommand { get; }

    /// <summary>
    /// Gets a value indicating whether there are settings for new side sessions, which only a workspace itself has.
    /// </summary>
    public bool HasSessionSettings { get; }

    /// <summary>
    /// Gets or sets the files and folders copied into every new side session, one path per line.
    /// </summary>
    public string SessionFiles
    {
        get => pending.SessionFiles ?? string.Empty;
        set => Edit(settings => settings with { SessionFiles = value });
    }

    /// <summary>
    /// Gets or sets the script run in every new side session to set it up.
    /// </summary>
    public string SessionSetupScript
    {
        get => pending.SessionSetupScript ?? string.Empty;
        set => Edit(settings => settings with { SessionSetupScript = value });
    }

    /// <summary>
    /// Reads the settings from the server again, unless there are edits that were not applied (they stay).
    /// </summary>
    /// <returns>A task that completes once the read has finished.</returns>
    public Task Reload() => HasPending ? Task.CompletedTask : Load();

    /// <summary>
    /// Sends the edits to the server, which gives them to the session from its next prompt on. Nothing is sent before the settings were read from the server once, since an edit made before that sits on top of default values that would turn off what the workspace is allowed to do.
    /// </summary>
    /// <returns><see langword="true" /> when there was nothing to send or the server took the edits; <see langword="false" /> when it refused, which <see cref="ViewModelBase.Error" /> says, and the edits stay pending.</returns>
    public async Task<bool> Apply()
    {
        if (!loaded || !HasPending || isLocked)
        {
            return true;
        }

        WorkspaceSettings? saved = null;
        WorkspaceSettings wanted = pending with { Instructions = (pending.Instructions ?? string.Empty).Trim(), SessionFiles = Blank(pending.SessionFiles), SessionSetupScript = Blank(pending.SessionSetupScript) };

        if (await Attempt(async () => saved = await connection.SetWorkspaceSettings(workspaceId, wanted, CancellationToken.None)) && saved is not null)
        {
            Show(saved);
            return true;
        }

        if (pending.Tracking != current.Tracking)
        {
            TrackingError = Error;
            Error = null;
            TrackingMode kept = current.Tracking;
            Edit(settings => settings with { Tracking = kept });
            Raise(nameof(SelectedTracking));
        }

        return false;
    }

    private bool Differs(WorkspaceSettings first, WorkspaceSettings second)
        => (first.Capability, first.Effort, first.Tracking, first.AutoMerge, Blank(first.CommitName), Blank(first.CommitEmail), first.IsSandboxed, first.IsWebAllowed, first.IsImageGenerationAllowed, first.IsDelegationAllowed, (first.Instructions ?? string.Empty).Trim(), first.StatusMinutes, Blank(first.SessionFiles), Blank(first.SessionSetupScript)) != (second.Capability, second.Effort, second.Tracking, second.AutoMerge, Blank(second.CommitName), Blank(second.CommitEmail), second.IsSandboxed, second.IsWebAllowed, second.IsImageGenerationAllowed, second.IsDelegationAllowed, (second.Instructions ?? string.Empty).Trim(), second.StatusMinutes, Blank(second.SessionFiles), Blank(second.SessionSetupScript))
            || !first.SavedPrompts.SequenceEqual(second.SavedPrompts)
            || !first.DisabledPrompts.ToHashSet().SetEquals(second.DisabledPrompts);

    private string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void Edit(Func<WorkspaceSettings, WorkspaceSettings> change)
    {
        edits++;
        changes.Add(change);
        pending = change(pending);

        // Switching workspaces makes a combo box write another value and take it back, which before the first read would be replayed on the server's settings as the default.
        if (!loaded && changes.Count > 1 && !HasPending)
        {
            changes.Clear();
        }

        Raise(nameof(HasPending));
        Raise(nameof(IsSimple));
        Raise(nameof(IsTracked));
    }

    private void ShowPrompts()
    {
        SavedPrompts.Show(pending.SavedPrompts);

        // Rows that show the same stay, so that a switch being pressed is not replaced under the finger.
        if (!GlobalPrompts.Select(row => (row.Source, row.IsOn)).SequenceEqual(pending.GlobalSavedPrompts.Select(prompt => (prompt, !pending.DisabledPrompts.Contains(prompt.Id)))))
        {
            GlobalPrompts.Clear();

            foreach (SavedPrompt prompt in pending.GlobalSavedPrompts)
            {
                GlobalPrompts.Add(new InheritedPromptViewModel(prompt, !pending.DisabledPrompts.Contains(prompt.Id), Offer));
            }

            Raise(nameof(HasGlobalPrompts));
        }
    }

    private void Offer(Guid prompt, bool isOn) => Edit(settings => settings with { DisabledPrompts = isOn ? [.. settings.DisabledPrompts.Where(id => id != prompt)] : [.. settings.DisabledPrompts.Where(id => id != prompt), prompt] });

    private async Task Load()
    {
        if (connection.Guest is not null)
        {
            return;
        }

        WorkspaceSettings? read = null;
        int before = edits;

        if (await Attempt(async () => read = await connection.GetWorkspaceSettings(workspaceId, CancellationToken.None)) && read is not null)
        {
            if (edits == before)
            {
                Show(read);
                return;
            }

            loaded = true;
            current = read;
            pending = changes.Aggregate(read, (settings, change) => change(settings));
            details = [.. read.Descriptors.Select(pair => new DetailLine(pair.Key, pair.Value))];
            Raise(nameof(Details));
            Raise(nameof(HasDetails));
            Raise(nameof(HasPending));
            RaiseValues();
        }
    }

    private void Show(WorkspaceSettings settings)
    {
        loaded = true;
        changes.Clear();
        current = settings;
        pending = settings;
        details = [.. settings.Descriptors.Select(pair => new DetailLine(pair.Key, pair.Value))];
        Raise(nameof(Details));
        Raise(nameof(HasDetails));
        Raise(nameof(HasPending));
        RaiseValues();
    }

    private void RaiseValues()
    {
        Raise(nameof(SelectedCapability));
        Raise(nameof(SelectedEffort));
        Raise(nameof(SelectedTracking));
        Raise(nameof(IsSimple));
        Raise(nameof(SelectedAutoMerge));
        Raise(nameof(IsTracked));
        Raise(nameof(CommitName));
        Raise(nameof(CommitEmail));
        Raise(nameof(GlobalCommitName));
        Raise(nameof(GlobalCommitEmail));
        Raise(nameof(IsSandboxed));
        Raise(nameof(IsWebAllowed));
        Raise(nameof(IsImageGenerationAllowed));
        Raise(nameof(IsDelegationAllowed));
        Raise(nameof(Instructions));
        Raise(nameof(StatusMinutes));
        Raise(nameof(GlobalStatusMinutes));
        ShowPrompts();
        Raise(nameof(SessionFiles));
        Raise(nameof(SessionSetupScript));
    }
}
