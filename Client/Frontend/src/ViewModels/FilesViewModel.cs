namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Browses and previews the files inside one workspace's folder as a tree of folders opened in place, following changes to the folders it shows as they happen.
/// </summary>
internal sealed class FilesViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FilesViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspaceId">The workspace whose folder is browsed.</param>
    /// <param name="git">The git state of the workspace, which colors the tree and supplies the diffs.</param>
    /// <param name="desktop">Whether this is the desktop layout: the tree always starts at the workspace folder, and keeps the open file selected with its folders open.</param>
    /// <param name="previewInterval">The shortest time between two readings of the open file after changes were reported, or <see langword="null" /> for three seconds.</param>
    /// <param name="preferences">Where the markdown files whose sections are numbered are kept, or <see langword="null" /> to keep none.</param>
    public FilesViewModel(IServerConnection connection, Guid workspaceId, GitViewModel git, bool desktop = false, TimeSpan? previewInterval = null, IViewPreferences? preferences = null)
    {
        this.preferences = preferences;
        Diagrams = new DiagramSource(connection);
        this.previewInterval = previewInterval ?? TimeSpan.FromSeconds(3);
        this.connection = connection;
        this.workspaceId = workspaceId;
        this.desktop = desktop;
        Git = git;
        git.Updated += ApplyGit;
        git.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GitViewModel.IsChangesMode))
            {
                Raise(nameof(ShowTree));
                Raise(nameof(ShowChangeTree));
            }
        };
        Search = new FileSearchViewModel(connection, workspaceId, () => showHidden);
        Search.Chosen += (result, text) => _ = OpenResult(result, text);
        Search.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(FileSearchViewModel.IsOpen))
            {
                Raise(nameof(ShowTree));
                Raise(nameof(ShowChangeTree));
            }
        };
        git.DiffRequested += (path, commit) => _ = OpenDiff(path, commit);
        CollapseAllCommand = new AsyncCommand(_ => CollapseAll());
        BackCommand = new AsyncCommand(_ => Go(-1), () => position > 0);
        ForwardCommand = new AsyncCommand(_ => Go(1), () => position < history.Count - 1);
        ClosePreviewCommand = new AsyncCommand(_ =>
        {
            previewRequest++;
            Preview = null;
            Diff = null;
            diffPath = null;
            history.Clear();
            position = -1;
            RefreshHistory();
            return Task.CompletedTask;
        });
    }

    private readonly IServerConnection connection;

    private readonly Guid workspaceId;

    private readonly bool desktop;

    private readonly List<Target> history = [];

    private int position = -1;

    private readonly TimeSpan previewInterval;

    // Set while a read of the previewed file is waited for or under way and the file changes, which that read may not hold.
    private bool previewAgain;

    private readonly int maxHistory = 100;

    private DateTimeOffset previewRead = DateTimeOffset.MinValue;

    private bool previewWaiting;

    private IReadOnlySet<string> running = new HashSet<string>();

    private WorkspaceFiles? files;

    private FileNode? selected;

    private FileContent? preview;

    private FileContent? sourceFile;

    private bool showImageSource;

    private readonly int maxSourceBytes = 256 * 1024;

    private GitDiff? diff;

    private string diffTitle = string.Empty;

    private string? diffPath;

    private string markdownText = string.Empty;

    private bool restartFind;

    private string? diffCommit;

    private bool subscribed;

    private bool wrapLines;

    private bool markdownCollapsed;

    private bool markdownNumbered;

    private readonly IViewPreferences? preferences;

    private HashSet<string> numberedFiles = [];

    private bool applyingNumbered;

    private IReadOnlyList<MarkdownHeading> markdownOutline = [];

    private IReadOnlyList<MarkdownHeading> markdownTrail = [];

    private bool showHidden;

    // Replies arrive in any order, so only the one to the latest thing asked for is shown.
    private int previewRequest;

    /// <summary>
    /// Raised with the path of a script or task file that was activated to run it.
    /// </summary>
    public event Action<string>? ScriptRequested;

    /// <summary>
    /// Gets or sets a value indicating whether script and task files can be run, which they cannot in a workspace that runs a delegated task; it is set before the tree is first read.
    /// </summary>
    public bool RunsScripts { get; set; } = true;

    /// <summary>
    /// Gets the git state of the workspace.
    /// </summary>
    public GitViewModel Git { get; }

    /// <summary>
    /// Gets the search of the workspace's files by name or content.
    /// </summary>
    public FileSearchViewModel Search { get; }

    /// <summary>
    /// Gets a value indicating whether the file tree shows: outside the changes mode and the file search.
    /// </summary>
    public bool ShowTree => !Git.IsChangesMode && !Search.IsOpen;

    /// <summary>
    /// Gets a value indicating whether the tree of changed files shows: in the changes mode outside the file search.
    /// </summary>
    public bool ShowChangeTree => Git.IsChangesMode && !Search.IsOpen;

    /// <summary>
    /// Gets the search of the previewed file's text.
    /// </summary>
    public FileFindViewModel Find { get; } = new();

    /// <summary>
    /// Gets the command that shows the file or diff opened before the one showing, as a browser's back button does; it is available while there is one.
    /// </summary>
    public AsyncCommand BackCommand { get; }

    /// <summary>
    /// Gets the command that shows the file or diff that was left with <see cref="BackCommand" />; it is available while there is one.
    /// </summary>
    public AsyncCommand ForwardCommand { get; }

    /// <summary>
    /// Gets the entries of the root folder.
    /// </summary>
    public ObservableCollection<FileNode> Nodes { get; } = [];

    /// <summary>
    /// Gets the file being previewed, or <see langword="null" />.
    /// </summary>
    public FileContent? Preview
    {
        get => preview;
        private set
        {
            string? before = preview?.Path;
            string? opened = OpenPath;

            if (Set(ref preview, value))
            {
                if (value is not null)
                {
                    Diff = null;
                }

                // A file that is opened shows its picture, and keeps showing its source while it is read again.
                if (before != value?.Path)
                {
                    showImageSource = false;
                    Raise(nameof(ShowImageSource));
                }

                sourceFile = Source(value);

                if (sourceFile is null)
                {
                    Find.IsOpen = false;
                }

                if (IsMarkdownPreview)
                {
                    restartFind = before != value?.Path;
                }
                else
                {
                    Find.Show(sourceFile?.Text ?? string.Empty, before != value?.Path);
                }

                Raise(nameof(IsPreviewing));
                Raise(nameof(IsMarkdownPreview));
                Raise(nameof(MarkdownSource));
                ApplyNumbered();
                Raise(nameof(IsSvgPreview));
                RaiseShownAs();
                _ = Reveal(OpenPath != opened);
            }
        }
    }

    /// <summary>
    /// Gets the previewed file's text as it is shown: of a text file the file itself, of an SVG whose source is asked for its text, and <see langword="null" /> while a picture shows.
    /// </summary>
    public FileContent? SourceFile => sourceFile;

    /// <summary>
    /// Gets the previewed image file while its picture is what shows, and <see langword="null" /> otherwise.
    /// </summary>
    public FileContent? ImageFile => IsImagePreview ? preview : null;

    /// <summary>
    /// Gets a value indicating whether the previewed file is shown as a picture.
    /// </summary>
    public bool IsImagePreview => preview?.Image is not null && !(IsSvgPreview && showImageSource);

    /// <summary>
    /// Gets a value indicating whether the previewed file is an SVG, which is both a picture and a text.
    /// </summary>
    public bool IsSvgPreview => preview?.Image?.MediaType == "image/svg+xml";

    /// <summary>
    /// Gets or sets a value indicating whether the previewed SVG shows its source instead of its picture; every file starts with its picture.
    /// </summary>
    public bool ShowImageSource
    {
        get => showImageSource;
        set
        {
            if (Set(ref showImageSource, value))
            {
                sourceFile = Source(preview);

                if (sourceFile is null)
                {
                    Find.IsOpen = false;
                }

                Find.Show(sourceFile?.Text ?? string.Empty, true);
                RaiseShownAs();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether what is previewed has lines that can wrap: a diff, or text that is not rendered markdown.
    /// </summary>
    public bool CanWrap => !IsMarkdownPreview && !IsImagePreview;

    /// <summary>
    /// Gets or sets a value indicating whether long lines of the previewed text wrap instead of scrolling sideways.
    /// </summary>
    public bool WrapLines
    {
        get => wrapLines;
        set => Set(ref wrapLines, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether every heading of the rendered markdown is collapsed, which the markdown view keeps up to date as headings are folded.
    /// </summary>
    public bool MarkdownCollapsed
    {
        get => markdownCollapsed;
        set
        {
            if (Set(ref markdownCollapsed, value))
            {
                Raise(nameof(CollapseTip));
            }
        }
    }

    /// <summary>
    /// Gets the tooltip of the button that collapses or expands every heading of the rendered markdown.
    /// </summary>
    public string CollapseTip => markdownCollapsed ? "Expand all" : "Collapse all";

    /// <summary>
    /// Gets the tag shown for the previewed content: "Diff" for a diff, empty for a plain file.
    /// </summary>
    public string PreviewKind => diff is not null ? "Diff" : string.Empty;

    /// <summary>
    /// Gets the diff being previewed, or <see langword="null" />.
    /// </summary>
    public GitDiff? Diff
    {
        get => diff;
        private set
        {
            string? opened = OpenPath;

            if (Set(ref diff, value))
            {
                Raise(nameof(IsDiffPreview));
                Raise(nameof(IsPreviewing));
                Raise(nameof(CanWrap));
                Raise(nameof(PreviewKind));
                Raise(nameof(PreviewTitle));
                _ = Reveal(OpenPath != opened);
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a diff is being previewed.
    /// </summary>
    public bool IsDiffPreview => diff is not null;

    /// <summary>
    /// Gets a value indicating whether a file or a diff is being previewed.
    /// </summary>
    public bool IsPreviewing => preview is not null || diff is not null;

    /// <summary>
    /// Gets a value indicating whether the previewed file is markdown and is shown rendered.
    /// </summary>
    public bool IsMarkdownPreview => preview is { Image: null } && (preview.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || preview.Path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gets the text the markdown view renders: the previewed file when it is markdown, and nothing otherwise, so a code file is never parsed as markdown behind the scenes.
    /// </summary>
    public string? MarkdownSource => IsMarkdownPreview ? preview!.Text : null;

    /// <summary>
    /// Gets where the pictures of the Mermaid diagrams of the rendered markdown come from, which is the server.
    /// </summary>
    internal IDiagramSource Diagrams { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the headings of the rendered markdown show their section numbers. It is off by default, and turning it on is remembered for the file in this workspace on the device; every file starts from what was remembered for it.
    /// </summary>
    public bool MarkdownNumbered
    {
        get => markdownNumbered;
        set
        {
            if (Set(ref markdownNumbered, value) && !applyingNumbered && IsMarkdownPreview)
            {
                _ = RememberNumbered(preview!.Path, value);
            }
        }
    }

    /// <summary>
    /// Gets or sets the headings of the rendered markdown, which the markdown view keeps up to date; they make up the outline.
    /// </summary>
    internal IReadOnlyList<MarkdownHeading> MarkdownOutline
    {
        get => markdownOutline;
        set
        {
            if (Set(ref markdownOutline, value))
            {
                Raise(nameof(HasMarkdownOutline));
                Raise(nameof(MarkdownLevelChoices));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the rendered markdown has any headings.
    /// </summary>
    public bool HasMarkdownOutline => markdownOutline.Count > 0;

    /// <summary>
    /// Gets the nesting levels the rendered markdown can be folded to, 1 up to how deep its headings are nested.
    /// </summary>
    public IReadOnlyList<int> MarkdownLevelChoices => [.. Enumerable.Range(1, markdownOutline.Count == 0 ? 0 : markdownOutline.Max(heading => heading.Depth) + 1)];

    /// <summary>
    /// Gets or sets the headings the top of the rendered markdown is under, outermost first, which the markdown view keeps up to date and the breadcrumb shows; empty while the view is at its top.
    /// </summary>
    internal IReadOnlyList<MarkdownHeading> MarkdownTrail
    {
        get => markdownTrail;
        set
        {
            if (Set(ref markdownTrail, value))
            {
                Raise(nameof(HasMarkdownTrail));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the breadcrumb of the rendered markdown has anything to show.
    /// </summary>
    public bool HasMarkdownTrail => markdownTrail.Count > 0;

    /// <summary>
    /// Gets a value indicating whether the previewed file can be searched with the find bar.
    /// </summary>
    public bool IsFindable => sourceFile is not null;

    /// <summary>
    /// Gets or sets the text of the rendered markdown preview as the view lays it out, which the find bar searches.
    /// </summary>
    public string MarkdownText
    {
        get => markdownText;
        set
        {
            markdownText = value;

            if (IsMarkdownPreview)
            {
                Find.Show(value, restartFind);
                restartFind = false;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the previewed file is shown as plain text.
    /// </summary>
    public bool IsTextPreview => sourceFile is not null && !IsMarkdownPreview;

    /// <summary>
    /// Gets the previewed file's path, with a note when it was cut short.
    /// </summary>
    public string PreviewTitle => diff is not null ? diffTitle : preview is null ? string.Empty : (sourceFile ?? preview).Truncated ? $"{preview.Path} (first part only)" : preview.Path;

    /// <summary>
    /// Gets a value indicating whether the tree has controls to move its root, which only the layout that is not desktop needs since the desktop tree always starts at the workspace folder.
    /// </summary>
    public bool ShowNavigation => !desktop;

    /// <summary>
    /// Gets or sets a value indicating whether the entries that a <c>.filehide</c> file hides show in the tree; changing it reloads the open folders.
    /// </summary>
    public bool ShowHidden
    {
        get => showHidden;
        set
        {
            if (Set(ref showHidden, value))
            {
                _ = Reload();
            }
        }
    }

    /// <summary>
    /// Gets or sets the selected node: the file being previewed with the desktop layout.
    /// </summary>
    public FileNode? Selected
    {
        get => selected;
        set => Set(ref selected, value);
    }

    /// <summary>
    /// Gets the command that closes every open folder.
    /// </summary>
    public AsyncCommand CollapseAllCommand { get; }

    /// <summary>
    /// Gets the command that closes the file preview.
    /// </summary>
    public AsyncCommand ClosePreviewCommand { get; }

    private string? OpenPath => preview?.Path ?? (diff is not null ? diffPath : null);

    /// <summary>
    /// Shows the root folder shown last, or the workspace folder at first, up to date, and asks the server to report its changes.
    /// </summary>
    /// <returns>A task that completes once the folder is shown.</returns>
    public async Task Start()
    {
        if (!subscribed)
        {
            subscribed = true;
            connection.EventReceived += Receive;
        }

        await LoadNumbered();
        await Open(files?.Path ?? string.Empty);
    }

    /// <summary>
    /// Makes a folder the root of the tree.
    /// </summary>
    /// <param name="node">The folder.</param>
    /// <returns>A task that completes once the folder is shown.</returns>
    public Task Enter(FileNode node) => node.IsFolder ? Open(node.Path) : Task.CompletedTask;

    /// <summary>
    /// Shows a failure the view hit while acting on the workspace, such as a folder that cannot be opened.
    /// </summary>
    /// <param name="message">The failure.</param>
    public void Fail(string message) => Error = message;

    /// <summary>
    /// Asks for a script or task file to be run, as double clicking it does on the desktop and long tapping it does on mobile; does nothing for any other node.
    /// </summary>
    /// <param name="node">The node.</param>
    public void Run(FileNode node)
    {
        if (node.IsRunnable)
        {
            ScriptRequested?.Invoke(node.Path);
        }
    }

    /// <summary>
    /// Marks the scripts and tasks that are running.
    /// </summary>
    /// <param name="paths">The paths of the running scripts and tasks.</param>
    public void ShowRunning(IReadOnlySet<string> paths)
    {
        running = paths;
        MarkRunning(Nodes);
    }

    /// <summary>
    /// Stops following changes.
    /// </summary>
    public void Dispose()
    {
        if (subscribed)
        {
            subscribed = false;
            connection.EventReceived -= Receive;
        }

        Git.Updated -= ApplyGit;
    }

    private async Task<bool> OpenDiff(string path, string? commit, bool remember = true, bool refresh = false)
    {
        GitDiff? result = null;
        int request = refresh ? previewRequest : ++previewRequest;

        bool sinceStart = commit == Git.SessionStartCommit;

        if (!await Attempt(async () => result = sinceStart ? await connection.GetSessionDiff(workspaceId, path, CancellationToken.None) : await connection.GetGitDiff(workspaceId, path, commit, CancellationToken.None)))
        {
            return false;
        }

        if (request != previewRequest || refresh && (diffPath != path || diffCommit != commit))
        {
            return false;
        }

        Preview = null;
        diffPath = path;
        diffCommit = commit;
        diffTitle = commit is null ? $"{path} (changes)" : sinceStart ? $"{path} (changes since session start)" : $"{path} ({commit[..Math.Min(7, commit.Length)]})";
        Diff = result;
        Raise(nameof(PreviewTitle));

        if (remember)
        {
            Remember(new Target(path, commit, true));
        }

        return true;
    }

    private async Task<bool> ShowFile(string path)
    {
        FileContent? content = null;
        int request = ++previewRequest;

        if (!await Attempt(async () => content = await connection.ReadFile(workspaceId, path, CancellationToken.None)) || request != previewRequest)
        {
            return false;
        }

        Preview = content;
        return true;
    }

    private FileContent? Source(FileContent? content)
    {
        if (content?.Image is not { } image)
        {
            return content;
        }

        if (!showImageSource || image.MediaType != "image/svg+xml" || image.Data is not { } data)
        {
            return null;
        }

        using StreamReader reader = new(new MemoryStream(data.Span[..Math.Min(data.Length, maxSourceBytes)].ToArray()), Encoding.UTF8);
        return new FileContent { Path = content.Path, Text = reader.ReadToEnd(), Truncated = data.Length > maxSourceBytes };
    }

    private void RaiseShownAs()
    {
        Raise(nameof(SourceFile));
        Raise(nameof(ImageFile));
        Raise(nameof(IsImagePreview));
        Raise(nameof(CanWrap));
        Raise(nameof(IsFindable));
        Raise(nameof(IsTextPreview));
        Raise(nameof(PreviewTitle));
    }

    private void Remember(Target target)
    {
        if (position >= 0 && history[position] == target)
        {
            return;
        }

        if (position < history.Count - 1)
        {
            history.RemoveRange(position + 1, history.Count - position - 1);
        }

        history.Add(target);

        if (history.Count > maxHistory)
        {
            history.RemoveAt(0);
        }

        position = history.Count - 1;
        RefreshHistory();
    }

    private async Task Go(int offset)
    {
        int next = position + offset;

        if (next < 0 || next >= history.Count)
        {
            return;
        }

        Target target = history[next];

        if (target.IsDiff ? await OpenDiff(target.Path, target.Commit, false) : await ShowFile(target.Path))
        {
            position = next;
            RefreshHistory();
        }
    }

    private void RefreshHistory()
    {
        BackCommand.Refresh();
        ForwardCommand.Refresh();
    }

    private void ApplyGit()
    {
        Apply(Nodes);

        // Both compare with the files as they are, which just changed.
        if (diffPath is not null && (diffCommit is null || diffCommit == Git.SessionStartCommit) && diff is not null)
        {
            _ = OpenDiff(diffPath, diffCommit, false, true);
        }
    }

    private void MarkRunning(IEnumerable<FileNode> nodes)
    {
        foreach (FileNode node in nodes.Where(node => !node.IsPlaceholder))
        {
            node.IsScriptRunning = running.Contains(node.Path);
            MarkRunning(node.Children);
        }
    }

    private bool CanRun(FileEntry entry) => RunsScripts && !entry.IsFolder && (entry.Name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || entry.Name.EndsWith(".task", StringComparison.OrdinalIgnoreCase));

    private void Apply(IEnumerable<FileNode> nodes)
    {
        foreach (FileNode node in nodes.Where(node => !node.IsPlaceholder))
        {
            node.GitStatus = Git.StatusOf(node.Path, node.IsFolder);
            Apply(node.Children);
        }
    }

    private async Task Reveal(bool expand)
    {
        if (!desktop)
        {
            return;
        }

        if (OpenPath is not { } path)
        {
            Selected = null;
            return;
        }

        string[] parts = path.Split('/');
        IList<FileNode> level = Nodes;
        string current = string.Empty;

        for (int i = 0; i < parts.Length - 1; i++)
        {
            current = current.Length == 0 ? parts[i] : $"{current}/{parts[i]}";

            if (level.FirstOrDefault(node => node.IsFolder && node.Path == current) is not { } folder)
            {
                return;
            }

            if (!expand)
            {
                if (!folder.IsExpanded || !folder.IsLoaded)
                {
                    Selected = null;
                    return;
                }

                level = folder.Children;
                continue;
            }

            if (!folder.IsLoaded)
            {
                await Load(folder);
            }

            if (!folder.IsExpanded)
            {
                folder.IsExpanded = true;
            }

            level = folder.Children;
        }

        if (OpenPath == path)
        {
            Selected = level.FirstOrDefault(node => node.IsFile && node.Path == path);
        }

    }

    /// <summary>
    /// Opens or closes a folder, or previews a file, as tapping its node does.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>A task that completes once the file is shown.</returns>
    public async Task Choose(FileNode node)
    {
        if (node.IsFolder)
        {
            node.IsExpanded = !node.IsExpanded;
        }
        else if (node.IsFile)
        {
            if (await ShowFile(node.Path))
            {
                Remember(new Target(node.Path, null, false));
            }
        }

        if (desktop)
        {
            await Reveal(false);
        }
        else
        {
            Selected = null;
        }
    }

    private async Task OpenResult(FileSearchResult result, string text)
    {
        FileContent? content = null;
        Search.IsOpen = false;

        if (await Attempt(async () => content = await connection.ReadFile(workspaceId, result.Path, CancellationToken.None)))
        {
            Preview = content;
            Remember(new Target(result.Path, null, false));

            if (result.Line > 0)
            {
                // A line that was found is in the source.
                if (IsSvgPreview)
                {
                    ShowImageSource = true;
                }

                Find.Query = text;
                Find.IsOpen = true;

                if (IsTextPreview)
                {
                    Find.Seek(result.Line);
                }
            }
        }
    }

    private async Task LoadNumbered()
    {
        if (preferences is null)
        {
            return;
        }

        try
        {
            numberedFiles = [.. await preferences.NumberedFiles(workspaceId, CancellationToken.None)];
            ApplyNumbered();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void ApplyNumbered()
    {
        applyingNumbered = true;
        MarkdownNumbered = IsMarkdownPreview && numberedFiles.Contains(preview!.Path);
        applyingNumbered = false;
    }

    private async Task RememberNumbered(string path, bool numbered)
    {
        if (numbered)
        {
            numberedFiles.Add(path);
        }
        else
        {
            numberedFiles.Remove(path);
        }

        if (preferences is null)
        {
            return;
        }

        try
        {
            await preferences.SetNumbered(workspaceId, path, numbered, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task CollapseAll()
    {
        foreach (ChangeNode node in Git.ChangeTree)
        {
            node.CollapseAll();
        }

        foreach (FileNode node in Nodes)
        {
            Collapse(node);
        }
    }

    private void Collapse(FileNode node)
    {
        foreach (FileNode child in node.Children)
        {
            Collapse(child);
        }

        node.IsExpanded = false;
    }

    private void Receive(RemoteEvent remoteEvent)
    {
        if (remoteEvent.Kind == RemoteEventKind.FilesChanged && remoteEvent.WorkspaceId == workspaceId && remoteEvent.Path is { } path)
        {
            _ = remoteEvent.Text == "all" ? ReloadAll() : Refresh(path);
        }
    }

    private FileNode? FindNode(IEnumerable<FileNode> nodes, string path)
    {
        foreach (FileNode node in nodes)
        {
            if (node.IsFolder && node.IsLoaded && node.IsExpanded)
            {
                if (node.Path == path)
                {
                    return node;
                }

                if (FindNode(node.Children, path) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private IEnumerable<string> Expanded(IEnumerable<FileNode> nodes) => nodes.Where(node => node.IsFolder && node.IsLoaded && node.IsExpanded).SelectMany(node => Expanded(node.Children).Prepend(node.Path));

    private async Task Reload()
    {
        await Open(files?.Path ?? string.Empty, false);

        foreach (FileNode node in Nodes.Where(node => node.IsFolder && node.IsExpanded).ToList())
        {
            await Load(node);
        }

        await Watch();
    }

    private async Task Refresh(string path)
    {
        if (path == files?.Path)
        {
            await Open(path, false);
        }
        else if (FindNode(Nodes, path) is { } node)
        {
            await Load(node);
        }

        if (preview is { } open && open.Path[..Math.Max(open.Path.LastIndexOf('/'), 0)] == path)
        {
            await ReloadPreview();
        }
    }

    private async Task ReloadAll()
    {
        await Reload();
        await ReloadPreview();
    }

    private async Task ReloadPreview()
    {
        if (previewWaiting)
        {
            previewAgain = true;
            return;
        }

        previewWaiting = true;

        try
        {
            do
            {
                TimeSpan wait = previewRead + previewInterval - DateTimeOffset.UtcNow;

                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait);
                }

                // What changed up to here is in what is read now.
                previewAgain = false;

                if (preview is not { } open)
                {
                    return;
                }

                FileContent? content = null;
                int request = previewRequest;
                bool read = await Attempt(async () => content = open.Image is { } shown ? await connection.ReadFileAgain(workspaceId, open.Path, shown.Version, CancellationToken.None) : await connection.ReadFile(workspaceId, open.Path, CancellationToken.None));
                previewRead = DateTimeOffset.UtcNow;

                if (request == previewRequest && ReferenceEquals(preview, open))
                {
                    if (!read)
                    {
                        Preview = null;
                    }
                    else if (content is not null && (content.Text != open.Text || content.Truncated != open.Truncated || content.Path != open.Path || content.Image?.Version != open.Image?.Version))
                    {
                        Preview = content;
                    }
                }
            }
            while (previewAgain);
        }
        finally
        {
            previewWaiting = false;
        }
    }

    private void Sync(ObservableCollection<FileNode> target, IReadOnlyList<FileEntry> entries)
    {
        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!entries.Any(entry => entry.Path == target[i].Path && entry.IsFolder == target[i].IsFolder))
            {
                target.RemoveAt(i);
            }
        }

        for (int i = 0; i < entries.Count; i++)
        {
            int at = target.ToList().FindIndex(node => node.Path == entries[i].Path);

            if (at < 0)
            {
                target.Insert(i, new FileNode(entries[i], Expand) { GitStatus = Git.StatusOf(entries[i].Path, entries[i].IsFolder), IsRunnable = CanRun(entries[i]), IsScriptRunning = running.Contains(entries[i].Path) });
            }
            else if (at != i)
            {
                target.Move(at, i);
            }
        }
    }

    private async void Expand(FileNode node)
    {
        if (!node.IsExpanded)
        {
            node.IsLoaded = false;
        }
        else if (!node.IsLoaded)
        {
            await Load(node);
        }
    }

    private async Task Load(FileNode node)
    {
        WorkspaceFiles? result = null;

        if (await Attempt(async () => result = await connection.ListFiles(workspaceId, node.Path, showHidden, CancellationToken.None)))
        {
            Sync(node.Children, result!.Entries);
            node.IsLoaded = true;

            foreach (FileNode child in node.Children.Where(child => child.IsFolder && child.IsExpanded).ToList())
            {
                await Load(child);
            }
        }
        else
        {
            node.IsExpanded = false;
        }
    }

    private Task Watch() => Attempt(() => connection.WatchWorkspace(workspaceId, CancellationToken.None));

    private async Task Open(string? path, bool newRoot = true)
    {
        WorkspaceFiles? result = null;

        if (path is not null && await Attempt(async () => result = await connection.ListFiles(workspaceId, path, showHidden, CancellationToken.None)))
        {
            files = result;

            if (newRoot)
            {
                Nodes.Clear();
            }

            Sync(Nodes, result!.Entries);

            if (newRoot)
            {
                await Watch();
            }

            _ = Reveal(newRoot);
        }
    }

    private sealed record Target(string Path, string? Commit, bool IsDiff);
}
