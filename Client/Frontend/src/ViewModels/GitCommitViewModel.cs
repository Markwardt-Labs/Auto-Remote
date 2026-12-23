namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One commit in the history timeline; opening it lists the files it changed.
/// </summary>
internal sealed class GitCommitViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GitCommitViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="opened">Called when a file the commit changed is opened.</param>
    /// <param name="git">The git state whose actions the commit's branches, tags and checkout use.</param>
    public GitCommitViewModel(IServerConnection connection, Guid workspaceId, GitCommit commit, Action<ChangeNode> opened, GitViewModel git)
    {
        this.connection = connection;
        this.workspaceId = workspaceId;
        this.opened = opened;
        this.git = git;
        Commit = commit;
        string? current = commit.Refs.FirstOrDefault(item => item.IsCurrent)?.Name ?? git.CurrentBranch;
        ToggleCommand = new AsyncCommand(_ => Toggle());
        Refs = [.. commit.Refs.Where(item => !IsShared(commit, item)).Select(item => new GitRefViewModel(item, git, current, RemotesOf(commit, item), ToggleCommand))];
        CheckoutCommand = new AsyncCommand(_ => git.Checkout(commit.Hash));
    }

    private readonly IServerConnection connection;

    private readonly Guid workspaceId;

    private readonly Action<ChangeNode> opened;

    private readonly GitViewModel git;

    private readonly GitGraphColors colors = new();

    private GitGraphRow? graph;

    private int graphLanes = 1;

    private bool isExpanded;

    private bool isLoading;

    private bool loaded;

    /// <summary>
    /// Gets the commit.
    /// </summary>
    public GitCommit Commit { get; }

    /// <summary>
    /// Gets the branches and tags that point at the commit.
    /// </summary>
    public IReadOnlyList<GitRefViewModel> Refs { get; }

    /// <summary>
    /// Gets the tree of the files the commit changed, once it has been opened.
    /// </summary>
    public ObservableCollection<ChangeNode> Changes { get; } = [];

    /// <summary>
    /// Gets the subject of the commit.
    /// </summary>
    public string Subject => Commit.Subject;

    /// <summary>
    /// Gets the abbreviated hash.
    /// </summary>
    public string ShortHash => Commit.Hash[..Math.Min(7, Commit.Hash.Length)];

    /// <summary>
    /// Gets or sets the graph drawn beside the commit.
    /// </summary>
    public GitGraphRow? Graph
    {
        get => graph;
        set
        {
            if (Set(ref graph, value))
            {
                Raise(nameof(GraphBrush));

                foreach (GitRefViewModel item in Refs)
                {
                    item.Accent = GraphBrush;
                }
            }
        }
    }

    /// <summary>
    /// Gets or sets how many lanes the whole graph needs, which keeps the graph beside every commit the same width.
    /// </summary>
    public int GraphLanes
    {
        get => graphLanes;
        set => Set(ref graphLanes, value);
    }

    /// <summary>
    /// Gets the color of the commit's node and its branch labels.
    /// </summary>
    public IBrush GraphBrush => new SolidColorBrush(colors.At(graph?.Color ?? 0));

    /// <summary>
    /// Gets a value indicating whether the hash shows, which it does not where Auto Remote manages the repository.
    /// </summary>
    public bool ShowDetails => !git.IsManaged;

    /// <summary>
    /// Gets the author's name.
    /// </summary>
    public string Author => Commit.Author;

    /// <summary>
    /// Gets the author's name and email.
    /// </summary>
    public string AuthorLine => Line(new GitPerson(Commit.Author, Commit.AuthorEmail));

    /// <summary>
    /// Gets a value indicating whether anyone else worked on the commit.
    /// </summary>
    public bool HasCoAuthors => Commit.CoAuthors.Count > 0;

    /// <summary>
    /// Gets the names and emails of who else worked on it, one to a line.
    /// </summary>
    public string CoAuthorLines => string.Join('\n', Commit.CoAuthors.Select(Line));

    /// <summary>
    /// Gets a value indicating whether the committer is known.
    /// </summary>
    public bool HasCommitter => Commit.Committer is not null;

    /// <summary>
    /// Gets the committer's name and email.
    /// </summary>
    public string CommitterLine => Commit.Committer is { } committer ? Line(committer) : string.Empty;

    /// <summary>
    /// Gets the day and time of the commit.
    /// </summary>
    public string Stamp => Commit.Date.LocalDateTime.ToString("MMM d, yyyy h:mm tt", CultureInfo.CurrentCulture);

    /// <summary>
    /// Gets the full hash, shown when hovering over the commit.
    /// </summary>
    public string FullHash => Commit.Hash;

    /// <summary>
    /// Gets a value indicating whether branches or tags point at the commit.
    /// </summary>
    public bool HasRefs => Refs.Count > 0;

    /// <summary>
    /// Gets or sets a value indicating whether the files of the commit are listed.
    /// </summary>
    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (Set(ref isExpanded, value) && value && !loaded)
            {
                _ = Load();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the files of the commit are being read.
    /// </summary>
    public bool IsLoading
    {
        get => isLoading;
        private set
        {
            Set(ref isLoading, value);
        }
    }

    /// <summary>
    /// Gets the command that opens or closes the commit.
    /// </summary>
    public AsyncCommand ToggleCommand { get; }

    /// <summary>
    /// Gets a value indicating whether the commit can be checked out, which a side session cannot do.
    /// </summary>
    public bool CanCheckout => git.CanChangeRefs;

    /// <summary>
    /// Gets the command that checks the commit out.
    /// </summary>
    public AsyncCommand CheckoutCommand { get; }

    private string Line(GitPerson person) => person.Email.Length > 0 ? $"{person.Name} <{person.Email}>" : person.Name;

    private string BranchOf(GitRef remote) => remote.Name.Contains('/') ? remote.Name[(remote.Name.IndexOf('/') + 1)..] : remote.Name;

    private bool IsShared(GitCommit commit, GitRef item) => item.Kind == GitRefKind.Remote && commit.Refs.Any(other => other.Kind == GitRefKind.Branch && other.Name == BranchOf(item));

    private IReadOnlyList<string> RemotesOf(GitCommit commit, GitRef item) => item.Kind == GitRefKind.Branch
        ? [.. commit.Refs.Where(other => other.Kind == GitRefKind.Remote && other.Name.Contains('/') && BranchOf(other) == item.Name).Select(other => other.Name[..other.Name.IndexOf('/')])]
        : [];

    private Task Toggle()
    {
        IsExpanded = !IsExpanded;
        return Task.CompletedTask;
    }

    private async Task Load()
    {
        IsLoading = true;
        IReadOnlyList<GitChange> changes = [];

        if (await Attempt(async () => changes = await connection.GetGitCommitChanges(workspaceId, Commit.Hash, CancellationToken.None)))
        {
            ChangeNode root = new();
            root.Fill(changes, Commit.Hash, opened);
            Changes.Clear();

            foreach (ChangeNode node in root.Children)
            {
                Changes.Add(node);
            }

            loaded = true;
        }

        IsLoading = false;
    }
}
