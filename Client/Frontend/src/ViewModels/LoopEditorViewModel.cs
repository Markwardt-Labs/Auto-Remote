namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The editor of the loop that runs in a workspace: what its prompt is made of, how often it is sent, when it ends by itself and whether each run is committed, which are changed from its next run on.
/// </summary>
internal sealed class LoopEditorViewModel : ViewModelBase, IAttaching
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LoopEditorViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace the loop runs in.</param>
    /// <param name="git">Its git state, since what is about commits only shows for a repository.</param>
    /// <param name="running">Tells which loop runs in the workspace, or <see langword="null" />.</param>
    /// <param name="next">Tells in words when the loop sends its next prompt.</param>
    /// <param name="editor">The listing that edits what the prompt is made of.</param>
    public LoopEditorViewModel(IServerConnection connection, WorkspaceInfo workspace, GitViewModel git, Func<LoopInfo?> running, Func<string> next, PromptCombinerViewModel editor)
    {
        this.connection = connection;
        this.workspace = workspace;
        this.git = git;
        this.running = running;
        this.next = next;
        this.editor = editor;
        Loop = new LoopViewModel(connection, workspace);
        EditPromptCommand = new AsyncCommand(_ => EditPrompt(), () => isOpen && !HasEnded, false);
        SaveCommand = new AsyncCommand(_ => Save(), () => isOpen && !HasEnded);
        RemoveFileCommand = new AsyncCommand(parameter =>
        {
            if (parameter is ChatAttachment file)
            {
                Files.Remove(file);
            }

            return Task.CompletedTask;
        }, null, false);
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

    private readonly PromptCombinerViewModel editor;

    // Counts the times the editor was opened, so what a slow request ends with is not taken for the one on screen by then.
    private int turn;

    private bool isOpen;

    // The loop that is edited, as it was when the editor opened.
    private LoopInfo? edited;

    // What the prompt every run sends is made of.
    private IReadOnlyList<PromptPart> parts = [];

    // The lines that carry what was chosen for running the prompt, which editing it leaves as they are.
    private string run = string.Empty;
    private bool planned;

    private LoopCommit commits;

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
                EditPromptCommand.Refresh();

                // What edits the prompt goes with the panel.
                if (!value)
                {
                    editor.IsOpen = false;
                }
            }
        }
    }

    /// <summary>
    /// Gets what names the parts of the prompt every run sends, in order: the saved prompts, and "Custom" for a prompt of the user's own.
    /// </summary>
    public IReadOnlyList<PromptLabel> PromptLabels => [.. parts.Select(part => new PromptLabel { Title = part.Title, Text = part.Text })];

    /// <summary>
    /// Gets the files every run sends.
    /// </summary>
    public ObservableCollection<ChatAttachment> Files { get; } = [];

    /// <summary>
    /// Gets the command that removes the <see cref="ChatAttachment" /> given as its parameter from <see cref="Files" />.
    /// </summary>
    public AsyncCommand RemoveFileCommand { get; }

    /// <inheritdoc />
    public int MaxAttachment { get; } = 20 * 1024 * 1024;

    /// <summary>
    /// Gets the command that opens the listing on the parts of the prompt, to add and remove them.
    /// </summary>
    public AsyncCommand EditPromptCommand { get; }

    /// <summary>
    /// Gets a value indicating whether it can be chosen when the loop commits, which a git repository offers.
    /// </summary>
    public bool ShowCommitChoice => git.IsRepo;

    /// <summary>
    /// Gets or sets a value indicating whether the changes are committed once, when the loop ends. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool CommitsAfter
    {
        get => commits == LoopCommit.AtEnd;
        set => SetCommits(LoopCommit.AtEnd, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes are committed after each run. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool CommitsEachRound
    {
        get => commits == LoopCommit.EachRound;
        set => SetCommits(LoopCommit.EachRound, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes of the loop are left uncommitted. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool KeepsChanges
    {
        get => commits == LoopCommit.Never;
        set => SetCommits(LoopCommit.Never, value);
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
        editor.IsOpen = false;
        (string body, string files) = PromptPart.Split(loop.Settings.Prompt);
        run = RunChoice.Of(loop.Settings.Prompt).Lines;
        planned = PlanMode.Of(loop.Settings.Prompt);
        Files.Clear();

        foreach (AttachedFile file in MessageParts.Parse(files).Files)
        {
            Files.Add(new() { Name = file.Name, Data = ReadOnlyMemory<byte>.Empty, ServerPath = file.Path });
        }

        Show(PromptPart.Of(body, loop.Settings.Parts));
        commits = loop.Settings.Commit;
        Raise(nameof(CommitsAfter));
        Raise(nameof(CommitsEachRound));
        Raise(nameof(KeepsChanges));
        Follow();
        IsOpen = true;
        await Loop.Load(loop.Settings);
    }

    /// <inheritdoc />
    public void Attach(string name, ReadOnlyMemory<byte> data)
    {
        if (data.Length == 0 || data.Length > MaxAttachment)
        {
            Error = $"{name} is empty or larger than {MaxAttachment / 1024 / 1024} MB.";
            return;
        }

        Error = null;
        Files.Add(new() { Name = name, Data = data });
    }

    /// <inheritdoc />
    public void FailAttachment(string reason) => Error = $"The file could not be attached: {reason}";

    /// <summary>
    /// Takes note that the loop of the workspace changed, which leaves what is being edited as it is.
    /// </summary>
    public void Follow()
    {
        Raise(nameof(HasEnded));
        Raise(nameof(Status));
        SaveCommand.Refresh();
        EditPromptCommand.Refresh();
    }

    /// <summary>
    /// Takes note that what is said about the next run changed, as it does while time passes.
    /// </summary>
    public void Tick() => Raise(nameof(Status));

    private void Show(IReadOnlyList<PromptPart> shown)
    {
        parts = shown;
        Raise(nameof(PromptLabels));
    }

    private Task EditPrompt()
    {
        int mine = turn;
        return editor.Edit(parts, parts.FirstOrDefault(part => part.IsCustom)?.Text ?? string.Empty, Files.Count > 0, edited =>
        {
            if (mine == turn && isOpen)
            {
                Error = null;
                Show(edited);
            }
        });
    }

    private void SetCommits(LoopCommit value, bool selected)
    {
        if (selected && commits != value)
        {
            commits = value;
            Raise(nameof(CommitsAfter));
            Raise(nameof(CommitsEachRound));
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
        int opened = turn;

        // What was added is put on the server first, since the loop only names files.
        if (!await Attempt(() => Files.Upload(connection, workspace.Id)) || opened != turn || !isOpen || HasEnded)
        {
            return;
        }

        try
        {
            string prompt = PlanMode.Mark(PromptPart.Attach(PromptPart.Attach(PromptPart.Join(parts).Trim(), run), string.Join('\n', Files.Select(file => $"Attached file: {file.ServerPath}"))), planned);
            settings = Loop.Build(DateTimeOffset.Now, prompt) with { Parts = PromptPart.Kept(prompt, parts) };
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
            return;
        }

        // Where nothing is committed there is no choice, and what the loop has stays.
        settings = settings.Committing(git.IsRepo ? commits : loop.Settings.Commit);
        int mine = turn;
        bool saved = await Attempt(() => connection.UpdateLoop(workspace.Id, settings, loop.StartedAt, CancellationToken.None));

        if (saved && mine == turn)
        {
            IsOpen = false;
        }
    }
}
