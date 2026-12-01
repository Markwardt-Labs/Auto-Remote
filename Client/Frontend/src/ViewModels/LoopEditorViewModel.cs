namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The editor of the loop that runs in a workspace: its prompt, how often it is sent, when it ends by itself and whether each run is committed, which are changed from its next run on.
/// </summary>
internal sealed class LoopEditorViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LoopEditorViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace the loop runs in.</param>
    /// <param name="git">Its git state, since what is about commits only shows for a repository.</param>
    /// <param name="running">Tells which loop runs in the workspace, or <see langword="null" />.</param>
    /// <param name="next">Tells in words when the loop sends its next prompt.</param>
    public LoopEditorViewModel(IServerConnection connection, WorkspaceInfo workspace, GitViewModel git, Func<LoopInfo?> running, Func<string> next)
    {
        this.connection = connection;
        this.workspace = workspace;
        this.git = git;
        this.running = running;
        this.next = next;
        Loop = new LoopViewModel(connection, workspace);
        SaveCommand = new AsyncCommand(_ => Save(), () => isOpen && !HasEnded);
        CloseCommand = new AsyncCommand(_ =>
        {
            IsOpen = false;
            return Task.CompletedTask;
        });
        git.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GitViewModel.IsRepo))
            {
                Raise(nameof(ShowCommitChoice));
            }
        };
    }

    private readonly IServerConnection connection;

    private readonly WorkspaceInfo workspace;

    private readonly GitViewModel git;

    private readonly Func<LoopInfo?> running;

    private readonly Func<string> next;

    // Counts the times the editor was opened, so what a slow request ends with is not taken for the one on screen by then.
    private int turn;

    private bool isOpen;

    // The loop that is edited, as it was when the editor opened.
    private LoopInfo? edited;

    private string prompt = string.Empty;

    private bool commits;

    /// <summary>
    /// Gets the settings of the loop that say how often it runs and when it ends.
    /// </summary>
    public LoopViewModel Loop { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the editor is showing.
    /// </summary>
    public bool IsOpen
    {
        get => isOpen;
        set
        {
            if (Set(ref isOpen, value))
            {
                SaveCommand.Refresh();
            }
        }
    }

    /// <summary>
    /// Gets or sets the prompt every run sends.
    /// </summary>
    public string Prompt
    {
        get => prompt;
        set => Set(ref prompt, value);
    }

    /// <summary>
    /// Gets a value indicating whether it can be chosen whether each run is committed, which a git repository offers.
    /// </summary>
    public bool ShowCommitChoice => git.IsRepo;

    /// <summary>
    /// Gets or sets a value indicating whether the changes are committed after each run. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool CommitsAfter
    {
        get => commits;
        set => SetCommits(true, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes are left uncommitted after each run. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool KeepsChanges
    {
        get => !commits;
        set => SetCommits(false, value);
    }

    /// <summary>
    /// Gets a value indicating whether the loop that is edited does not run any more, so there is nothing left to change.
    /// </summary>
    public bool HasEnded => edited is not null && running()?.StartedAt != edited.StartedAt;

    /// <summary>
    /// Gets what the loop is doing: how many runs it made and when it sends its next prompt, or that it has ended.
    /// </summary>
    public string Status => running() is { } loop && !HasEnded ? $"{loop.Runs} run{(loop.Runs == 1 ? string.Empty : "s")} so far. {next()}" : "This loop has ended, so there is nothing left to change.";

    /// <summary>
    /// Gets the command that changes the loop to what the editor holds, and closes it once the server took it.
    /// </summary>
    public AsyncCommand SaveCommand { get; }

    /// <summary>
    /// Gets the command that closes the editor and changes nothing.
    /// </summary>
    public AsyncCommand CloseCommand { get; }

    /// <summary>
    /// Opens the editor on the loop that runs. Does nothing when none does.
    /// </summary>
    /// <returns>A task that completes once what the editor offers is read.</returns>
    public async Task Open()
    {
        if (running() is not { } loop)
        {
            return;
        }

        turn++;
        edited = loop;
        Error = null;
        Prompt = loop.Settings.Prompt;
        commits = loop.Settings.AutoCommit;
        Raise(nameof(CommitsAfter));
        Raise(nameof(KeepsChanges));
        Follow();
        IsOpen = true;
        await Loop.Load(loop.Settings);
    }

    /// <summary>
    /// Takes note that the loop of the workspace changed, which leaves what is being edited as it is.
    /// </summary>
    public void Follow()
    {
        Raise(nameof(HasEnded));
        Raise(nameof(Status));
        SaveCommand.Refresh();
    }

    /// <summary>
    /// Takes note that what is said about the next run changed, as it does while time passes.
    /// </summary>
    public void Tick() => Raise(nameof(Status));

    private void SetCommits(bool value, bool selected)
    {
        if (selected && commits != value)
        {
            commits = value;
            Raise(nameof(CommitsAfter));
            Raise(nameof(KeepsChanges));
        }
    }

    private async Task Save()
    {
        if (edited is not { } loop || HasEnded)
        {
            return;
        }

        LoopSettings settings;
        Error = null;

        try
        {
            settings = Loop.Build(DateTimeOffset.Now, prompt.Trim());
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
            return;
        }

        // Where nothing is committed there is no choice, and what the loop has stays.
        settings = settings with { AutoCommit = git.IsRepo ? commits : loop.Settings.AutoCommit };
        int mine = turn;
        bool saved = await Attempt(() => connection.UpdateLoop(workspace.Id, settings, loop.StartedAt, CancellationToken.None));

        if (saved && mine == turn)
        {
            IsOpen = false;
        }
    }
}
