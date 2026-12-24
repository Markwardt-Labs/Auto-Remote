namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The change cycles of a workspace that is tracked in managed mode: the list of them, the editor of one and the question before one is deleted.
/// </summary>
internal sealed class CyclesViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CyclesViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace.</param>
    public CyclesViewModel(IServerConnection connection, WorkspaceInfo workspace)
    {
        this.connection = connection;
        this.workspace = workspace;
        Editor = new CycleViewModel(connection, workspace);
        EditCommand = new AsyncCommand(parameter => parameter is CycleRowViewModel row ? Edit(row.Cycle) : Task.CompletedTask, null, false);
        ToggleCommand = new AsyncCommand(parameter => parameter is CycleRowViewModel row ? Request(() => connection.SetCycleEnabled(workspace.Id, row.Cycle.Id, row.Cycle.IsPaused, CancellationToken.None)) : Task.CompletedTask, null, false);
        DeleteCommand = new AsyncCommand(parameter =>
        {
            Deleting = parameter as CycleRowViewModel;
            return Task.CompletedTask;
        }, null, false);
        ConfirmDeleteCommand = new AsyncCommand(async _ =>
        {
            if (deleting is { } row)
            {
                Deleting = null;
                await Request(() => connection.DeleteCycle(workspace.Id, row.Cycle.Id, CancellationToken.None));
            }
        });
        SaveCommand = new AsyncCommand(_ => Save());
        CloseCommand = new AsyncCommand(_ =>
        {
            IsEditing = false;
            Deleting = null;
            return Task.CompletedTask;
        }, null, false);
    }

    private readonly IServerConnection connection;

    private readonly WorkspaceInfo workspace;

    private IReadOnlyList<CycleRowViewModel> rows = [];

    private CycleRowViewModel? deleting;

    private bool isEditing;

    private ChangeCycle? edited;

    private string promptText = string.Empty;

    /// <summary>
    /// Occurs when an action of the list was refused, with why, which the chat shows.
    /// </summary>
    public event Action<string>? Failed;

    /// <summary>
    /// Gets the cycles.
    /// </summary>
    public IReadOnlyList<CycleRowViewModel> Rows => rows;

    /// <summary>
    /// Gets a value indicating whether there is any.
    /// </summary>
    public bool HasRows => rows.Count > 0;

    /// <summary>
    /// Gets the cycle that is asked about before it is deleted, or <see langword="null" />.
    /// </summary>
    public CycleRowViewModel? Deleting
    {
        get => deleting;
        private set
        {
            if (Set(ref deleting, value))
            {
                Raise(nameof(IsDeleting));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the question before a deletion shows.
    /// </summary>
    public bool IsDeleting => deleting is not null;

    /// <summary>
    /// Gets or sets a value indicating whether the editor shows.
    /// </summary>
    public bool IsEditing
    {
        get => isEditing;
        set => Set(ref isEditing, value);
    }

    /// <summary>
    /// Gets or sets the prompt of the cycle that is edited.
    /// </summary>
    public string PromptText
    {
        get => promptText;
        set => Set(ref promptText, value ?? string.Empty);
    }

    /// <summary>
    /// Gets the settings of the cycle that is edited.
    /// </summary>
    public CycleViewModel Editor { get; }

    /// <summary>
    /// Gets the command that opens the editor of a row.
    /// </summary>
    public AsyncCommand EditCommand { get; }

    /// <summary>
    /// Gets the command that pauses or resumes the cycle of a row.
    /// </summary>
    public AsyncCommand ToggleCommand { get; }

    /// <summary>
    /// Gets the command that asks before the cycle of a row is deleted.
    /// </summary>
    public AsyncCommand DeleteCommand { get; }

    /// <summary>
    /// Gets the command that deletes the cycle that was asked about.
    /// </summary>
    public AsyncCommand ConfirmDeleteCommand { get; }

    /// <summary>
    /// Gets the command that saves what was edited.
    /// </summary>
    public AsyncCommand SaveCommand { get; }

    /// <summary>
    /// Gets the command that closes the editor or the question.
    /// </summary>
    public AsyncCommand CloseCommand { get; }

    /// <summary>
    /// Takes the cycles the workspace has now.
    /// </summary>
    /// <param name="cycles">The cycles.</param>
    /// <param name="sessions">The sessions of the workspace, whose changes are counted.</param>
    public void Show(IReadOnlyList<ChangeCycle> cycles, IEnumerable<WorkspaceInfo> sessions)
    {
        List<SideSession> changes = [.. sessions.Select(session => session.Side).OfType<SideSession>()];
        IReadOnlyList<CycleRowViewModel> shown = [.. cycles.Select(cycle => new CycleRowViewModel { Cycle = cycle, Status = Describe(cycle, changes, DateTimeOffset.UtcNow) })];

        if (!shown.SequenceEqual(rows))
        {
            rows = shown;
            Raise(nameof(Rows));
            Raise(nameof(HasRows));
        }
    }

    private string Describe(ChangeCycle cycle, IReadOnlyList<SideSession> changes, DateTimeOffset now)
    {
        List<SideSession> made = [.. changes.Where(change => change.CycleId == cycle.Id)];
        LoopSettings repeat = cycle.Settings.Repeat;
        return string.Join(" · ", new[]
        {
            cycle.IsPaused ? "Paused" : null,
            $"{made.Count(change => change is { IsComplete: false, IsMerging: false, IsClosed: false })} working",
            $"{made.Count(change => change.IsComplete || change.IsMerging)} complete",
            repeat.Condition == LoopCondition.Runs ? $"{cycle.Created} of {repeat.Runs} started" : $"{cycle.Created} started",
            !cycle.IsPaused && cycle.NextAt is { } next && next > now ? $"next {next.ToStamp(now)}" : null,
            cycle.EndsAt is { } ends ? $"ends {ends.ToStamp(now)}" : null
        }.OfType<string>());
    }

    private Task Edit(ChangeCycle cycle)
    {
        edited = cycle;
        Error = null;
        Deleting = null;
        PromptText = PromptPart.Split(cycle.Settings.Repeat.Prompt).Body;
        IsEditing = true;
        return Editor.Load(cycle.Settings);
    }

    private async Task Save()
    {
        if (edited is not { } cycle)
        {
            return;
        }

        Error = null;
        (string body, string files) = PromptPart.Split(cycle.Settings.Repeat.Prompt);
        bool unchanged = promptText == body;
        CycleSettings settings;

        try
        {
            if (promptText.Trim().Length == 0)
            {
                throw new InvalidOperationException("Describe the change.");
            }

            settings = Editor.Build(DateTimeOffset.Now, unchanged ? cycle.Settings.Repeat.Prompt : PromptPart.Attach(promptText.Trim(), files));
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
            return;
        }

        // An untouched prompt keeps the saved prompts it takes in.
        if (unchanged)
        {
            settings = settings with { Repeat = settings.Repeat with { Parts = cycle.Settings.Repeat.Parts } };
        }

        if (await Attempt(() => connection.SaveCycle(workspace.Id, cycle.Id, settings, CancellationToken.None)))
        {
            IsEditing = false;
        }
    }

    private async Task Request(Func<Task> action)
    {
        if (!await Attempt(action))
        {
            Failed?.Invoke(Error!);
        }
    }
}
