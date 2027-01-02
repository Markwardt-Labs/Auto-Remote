namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The Resume Options panel of a workspace: the model, version and effort its work goes on with once it is resumed.
/// </summary>
internal sealed class ResumeOptionsViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ResumeOptionsViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspaceId">The workspace that is resumed.</param>
    /// <param name="resume">Resumes it with a choice, or as its settings say when given <see langword="null" />.</param>
    public ResumeOptionsViewModel(IServerConnection connection, Guid workspaceId, Func<RunChoice?, Task> resume)
    {
        this.connection = connection;
        this.workspaceId = workspaceId;
        this.resume = resume;
        OpenCommand = new AsyncCommand(_ => Open(), null, false);
        ResumeCommand = new AsyncCommand(_ => Resume(), () => current is not null);
        CancelCommand = new AsyncCommand(_ =>
        {
            IsOpen = false;
            return Task.CompletedTask;
        }, null, false);
    }

    private readonly IServerConnection connection;

    private readonly Guid workspaceId;

    private readonly Func<RunChoice?, Task> resume;

    private bool isOpen;

    // Counts the times the panel was opened, so that a slow answer is not taken for the one on screen by then.
    private int turn;

    // What the settings say, once they were read.
    private RunChoice? current;

    /// <summary>
    /// Gets or sets a value indicating whether the panel is showing.
    /// </summary>
    public bool IsOpen
    {
        get => isOpen;
        set => Set(ref isOpen, value);
    }

    /// <summary>
    /// Gets the pickers of the model, version and effort.
    /// </summary>
    public RunPickerViewModel Run { get; } = new(false);

    /// <summary>
    /// Gets the command that opens the panel on what the workspace runs now.
    /// </summary>
    public AsyncCommand OpenCommand { get; }

    /// <summary>
    /// Gets the command that resumes the workspace with what is picked, available once its settings were read.
    /// </summary>
    public AsyncCommand ResumeCommand { get; }

    /// <summary>
    /// Gets the command that closes the panel.
    /// </summary>
    public AsyncCommand CancelCommand { get; }

    private async Task Open()
    {
        int mine = ++turn;
        Error = null;
        Take(null);
        IsOpen = true;
        WorkspaceSettings? settings = null;
        bool read = await Attempt(async () => settings = await connection.GetWorkspaceSettings(workspaceId, CancellationToken.None));

        if (mine != turn || !read)
        {
            return;
        }

        Take(new() { Model = settings!.Model, Version = settings.ModelVersion, Effort = settings.Effort });
        ModelCatalog? listed = null;

        if (await Attempt(async () => listed = await connection.ListModels(null, workspaceId, CancellationToken.None)) && mine == turn && listed is not null)
        {
            Run.List(listed);
        }
    }

    private Task Resume()
    {
        RunChoice? run = Run.Choice == current ? null : Run.Choice;
        IsOpen = false;
        return resume(run);
    }

    private void Take(RunChoice? settings)
    {
        current = settings;
        Run.Show(settings ?? RunChoice.Default);
        ResumeCommand.Refresh();
    }
}
