namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The trackers of the workspaces tracked in managed mode: the changes, their discussions, the prompts being written for them and who reaches them without an account.
/// </summary>
internal interface IChangeBoard
{
    /// <summary>
    /// Reads what was stored.
    /// </summary>
    /// <param name="dataFolder">The data folder of the server.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>A task that completes once the trackers are known.</returns>
    Task Open(string dataFolder, CancellationToken cancellation);

    /// <summary>
    /// Writes what was not yet written.
    /// </summary>
    /// <returns>A task that completes once it is on disk.</returns>
    Task Flush();

    /// <summary>
    /// Takes someone who comes without an account.
    /// </summary>
    /// <param name="workspaceId">The workspace whose tracker they open.</param>
    /// <param name="visitor">The secret their client keeps, by which they are known again.</param>
    /// <param name="from">Where they connect from.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>What their connection opens.</returns>
    /// <exception cref="RequestException">The workspace shows nothing without an account, or the secret is not usable.</exception>
    Task<GuestGrant> Welcome(Guid workspaceId, string? visitor, IPAddress? from, CancellationToken cancellation);

    /// <summary>
    /// Gets the symbol that tells someone without an account from others.
    /// </summary>
    /// <param name="visitor">What tells them apart, as <see cref="GuestGrant.Visitor" /> has it.</param>
    /// <returns>A number from which clients draw a color and a shape.</returns>
    int Look(string visitor);

    /// <summary>
    /// Counts a connection without an account, which is dropped when such access changes.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="address">Where it comes from.</param>
    /// <param name="drop">Closes the connection.</param>
    /// <returns>What to dispose once it ends, or <see langword="null" /> when no more connections are taken.</returns>
    IDisposable? Admit(Guid workspaceId, IPAddress? address, Action drop);

    /// <summary>
    /// Drops the connections without an account, which connect again with what they may do now.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    void DropAnonymous(Guid workspaceId);

    /// <summary>
    /// Lists the changes of a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="actor">Who reads, whose tracked changes come first.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The tracker.</returns>
    Task<TrackerBoard> List(Guid workspaceId, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Reads a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="actor">Who reads, which decides what they are told they may do.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The change.</returns>
    Task<ChangeDetail> Read(Guid workspaceId, Guid changeId, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Reports a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="title">The title.</param>
    /// <param name="text">The text of its first prepared prompt.</param>
    /// <param name="files">The files it is reported with, which go with that prompt.</param>
    /// <param name="actor">Who reports it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The identifier of the change.</returns>
    Task<Guid> Create(Guid workspaceId, string title, string text, IReadOnlyList<UploadedFile> files, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Adds a comment to the discussion of a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="text">The comment.</param>
    /// <param name="files">The files attached to it.</param>
    /// <param name="actor">Who comments.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is added.</returns>
    Task Comment(Guid workspaceId, Guid changeId, string text, IReadOnlyList<UploadedFile> files, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Removes a comment and its files.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="commentId">The comment.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is removed.</returns>
    Task DeleteComment(Guid workspaceId, Guid changeId, Guid commentId, CancellationToken cancellation);

    /// <summary>
    /// Tracks a change, or stops.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="tracked">Whether it is tracked.</param>
    /// <param name="actor">Who tracks it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task Track(Guid workspaceId, Guid changeId, bool tracked, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Notes that someone looked at a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="actor">Who looked.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is noted.</returns>
    Task See(Guid workspaceId, Guid changeId, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Closes a change without it being done.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="reason">Why, which a duplicate can go without.</param>
    /// <param name="duplicateOf">The change that already covers it, or <see langword="null" /> to decline it.</param>
    /// <param name="actor">Who closes it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The session whose waiting work has to be held, or <see langword="null" /> when none waits.</returns>
    /// <exception cref="RequestException">The change is merged or being worked on, or the reason is missing.</exception>
    Task<Guid?> Close(Guid workspaceId, Guid changeId, string? reason, Guid? duplicateOf, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Opens a closed change again.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="actor">Who reopens it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is open.</returns>
    Task Reopen(Guid workspaceId, Guid changeId, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Sends a file of a change with one of its prepared prompts, or not.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="promptId">The prompt.</param>
    /// <param name="fileId">The file.</param>
    /// <param name="enabled">Whether it goes with the prompt.</param>
    /// <param name="actor">Who chooses, who has to be able to edit the prompt.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task SetPromptFile(Guid workspaceId, Guid changeId, Guid promptId, Guid fileId, bool enabled, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Reads a file of a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="fileId">The file.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>Its name and content.</returns>
    Task<UploadedFile> ReadFile(Guid workspaceId, Guid changeId, Guid fileId, CancellationToken cancellation);

    /// <summary>
    /// Finds the changes that hold a text in their title, report, comments, prepared prompts, closing reason, file names or the names of those who wrote.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="text">The text, without regard to case.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The changes.</returns>
    Task<IReadOnlyList<Guid>> Search(Guid workspaceId, string text, CancellationToken cancellation);

    /// <summary>
    /// Stops someone without an account writing: whoever wrote a comment, or else reported the change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="commentId">The comment, or <see langword="null" /> for the reporter.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>Who was blocked.</returns>
    /// <exception cref="RequestException">They have an account, or are blocked already.</exception>
    Task<ChangePerson> Block(Guid workspaceId, Guid changeId, Guid? commentId, CancellationToken cancellation);

    /// <summary>
    /// Lifts a block.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="blockId">The block.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>Who was unblocked.</returns>
    Task<ChangePerson> Unblock(Guid workspaceId, Guid blockId, CancellationToken cancellation);

    /// <summary>
    /// Lists those without an account who are blocked.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>Them, the latest first.</returns>
    IReadOnlyList<BlockedVisitor> Blocked(Guid workspaceId);

    /// <summary>
    /// Stops Reporters commenting on a change, or lets them again.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="locked">Whether they are stopped.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task SetLocked(Guid workspaceId, Guid changeId, bool locked, CancellationToken cancellation);

    /// <summary>
    /// Adds an empty prepared prompt.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is added.</returns>
    Task AddPrompt(Guid workspaceId, Guid changeId, CancellationToken cancellation);

    /// <summary>
    /// Edits a prepared prompt.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="promptId">The prompt.</param>
    /// <param name="revision">The revision the edit was made on.</param>
    /// <param name="splice">The edit.</param>
    /// <param name="editId">What the client calls the edit.</param>
    /// <param name="actor">Who edits.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is made.</returns>
    Task Edit(Guid workspaceId, Guid changeId, Guid promptId, int revision, TextSplice splice, string? editId, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Removes a prepared prompt.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="promptId">The prompt.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is removed.</returns>
    Task RemovePrompt(Guid workspaceId, Guid changeId, Guid promptId, CancellationToken cancellation);

    /// <summary>
    /// Lets a collaborator edit prepared prompts, or stops them.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="promptId">The prompt, or <see langword="null" /> for every prompt of the change.</param>
    /// <param name="collaborator">The collaborator.</param>
    /// <param name="enabled">Whether they may edit.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task SetAccess(Guid workspaceId, Guid changeId, Guid? promptId, string collaborator, bool enabled, CancellationToken cancellation);

    /// <summary>
    /// Takes a prepared prompt to give it to the AI, which <see cref="Sent" /> or <see cref="Release" /> finishes.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="promptId">The prompt.</param>
    /// <param name="revision">The revision the sender saw.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The prompt.</returns>
    /// <exception cref="RequestException">The prompt changed, is empty or is being sent.</exception>
    Task<PreparedSend> Take(Guid workspaceId, Guid changeId, Guid promptId, int revision, CancellationToken cancellation);

    /// <summary>
    /// Removes a prompt that was given to the AI.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="promptId">The prompt.</param>
    /// <param name="sessionId">The session that was given it.</param>
    void Sent(Guid workspaceId, Guid changeId, Guid promptId, Guid sessionId);

    /// <summary>
    /// Puts back a prompt that could not be given to the AI.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="promptId">The prompt.</param>
    void Release(Guid workspaceId, Guid changeId, Guid promptId);

    /// <summary>
    /// Keeps what a change whose session is yet to be made is to be marked with.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="autoComplete">Whether it is marked complete once its work is done, or <see langword="null" /> to leave that.</param>
    /// <param name="autoMerge">Whether it is merged once it is marked complete, or <see langword="null" /> to leave that.</param>
    /// <param name="byOwner">Whether the owner of the server asks.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The session of the change, which holds the marks and is left to the caller, or <see langword="null" /> once they are kept here.</returns>
    /// <exception cref="RequestException">The change no longer exists or is merged or closed.</exception>
    Task<Guid?> SetMarks(Guid workspaceId, Guid changeId, bool? autoComplete, bool? autoMerge, bool byOwner, CancellationToken cancellation);

    /// <summary>
    /// Gets the session that has to be removed along with a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The session, or <see langword="null" /> when there is none.</returns>
    /// <exception cref="RequestException">The change is being sent its first prompt.</exception>
    Task<Guid?> SessionOf(Guid workspaceId, Guid changeId, CancellationToken cancellation);

    /// <summary>
    /// Removes a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <returns>A task that completes once it is removed.</returns>
    Task Remove(Guid workspaceId, Guid changeId);

    /// <summary>
    /// Keeps the work of a change whose session is about to be removed because it was merged.
    /// </summary>
    /// <param name="sessionId">The session.</param>
    /// <returns>A task that completes once the work is kept.</returns>
    Task Merged(Guid sessionId);

    /// <summary>
    /// Removes the tracker of a deleted workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    void Forget(Guid workspaceId);
}

/// <inheritdoc />
internal sealed class ChangeBoard : IChangeBoard
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ChangeBoard" /> class.
    /// </summary>
    /// <param name="workspaces">The workspaces.</param>
    /// <param name="prompts">The chats, where the work of a change is read.</param>
    /// <param name="savedInputs">The queues, where prompts wait.</param>
    /// <param name="activity">What each workspace is doing.</param>
    /// <param name="agenda">Why work waits.</param>
    /// <param name="accounts">The accounts, by which people are known.</param>
    /// <param name="events">Where changes are told.</param>
    /// <param name="time">The clock.</param>
    /// <param name="loops">The loops of the sessions.</param>
    public ChangeBoard(IWorkspaceManager workspaces, IPromptService prompts, ISavedInputs savedInputs, IWorkspaceActivity activity, IAgendaService agenda, IAccounts accounts, IEventHub events, TimeProvider time, IWorkspaceLoops loops)
    {
        this.workspaces = workspaces;
        this.prompts = prompts;
        this.savedInputs = savedInputs;
        this.activity = activity;
        this.agenda = agenda;
        this.accounts = accounts;
        this.events = events;
        this.time = time;
        this.loops = loops;
        events.Subscribe(Heard);
    }

    private readonly IWorkspaceManager workspaces;

    private readonly IPromptService prompts;

    private readonly ISavedInputs savedInputs;

    private readonly IWorkspaceActivity activity;

    private readonly IAgendaService agenda;

    private readonly IAccounts accounts;

    private readonly IEventHub events;

    private readonly TimeProvider time;

    private readonly IWorkspaceLoops loops;

    private readonly Lock gate = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly Dictionary<Guid, StoredBoard> boards = [];

    private readonly HashSet<Guid> unwritten = [];

    // How many sessions are being made for first prompts, whose changes must not be listed a second time meanwhile.
    private readonly Dictionary<Guid, int> starting = [];

    private readonly Dictionary<Guid, List<(IPAddress? Address, Action Drop)>> visitors = [];

    private readonly Dictionary<string, Queue<DateTimeOffset>> recent = [];

    private readonly Dictionary<string, Queue<(DateTimeOffset Time, long Bytes)>> uploads = [];

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly TimeSpan saveDelay = TimeSpan.FromMilliseconds(500);

    private readonly int maxTitle = 200;

    private readonly int maxComment = 4000;

    private readonly int maxPrompt = 100_000;

    private readonly int maxReporterPrompt = 20_000;

    private readonly string anonymous = "Anonymous";

    // How many symbols tell apart those without an account.
    private readonly uint looks = 120;

    private readonly int maxChanges = 2000;

    private readonly int maxComments = 1000;

    private readonly int maxPrompts = 20;

    private readonly int maxRecent = 200;

    private readonly int maxWork = 1000;

    private readonly int maxVisitors = 100;

    private readonly int maxVisitorsPerAddress = 10;

    // What one post may carry, and what Reporters may upload in an hour, since anyone may be able to make an account.
    private readonly int maxFilesPerPost = 10;

    private readonly long maxPostBytes = 20 * 1024 * 1024;

    private readonly long uploadBytesPerAccount = 100 * 1024 * 1024;

    private readonly long uploadBytesPerWorkspace = 500 * 1024 * 1024;

    private readonly int maxFileName = 100;

    private readonly int writesPerAddress = 10;

    private readonly int writesPerWorkspace = 60;

    private readonly int editsPerAddress = 900;

    private string folder = string.Empty;

    /// <inheritdoc />
    public async Task Open(string dataFolder, CancellationToken cancellation)
    {
        folder = Path.Combine(dataFolder, "changes");

        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(folder, "*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out Guid id))
            {
                continue;
            }

            try
            {
                if (JsonSerializer.Deserialize<StoredBoard>(await File.ReadAllTextAsync(file, cancellation), options) is { } board)
                {
                    lock (gate)
                    {
                        boards[id] = board;
                    }
                }
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"The file '{file}' is not valid JSON: {exception.Message}", exception);
            }
        }
    }

    /// <inheritdoc />
    public async Task Flush()
    {
        List<Guid> due;

        lock (gate)
        {
            due = [.. unwritten];
        }

        foreach (Guid id in due)
        {
            await Write(id);
        }
    }

    /// <inheritdoc />
    public async Task<GuestGrant> Welcome(Guid workspaceId, string? visitor, IPAddress? from, CancellationToken cancellation)
    {
        string refused = "This workspace needs an account.";
        AnonymousAccess access = accounts.Settings(workspaceId).Anonymous;

        if (access == AnonymousAccess.Disallowed || visitor is null || visitor.Length is < 16 or > 200)
        {
            throw new RequestException(refused);
        }

        try
        {
            await Main(workspaceId, cancellation);
        }
        catch (RequestException)
        {
            throw new RequestException(refused);
        }

        // Told apart per workspace, so that nobody is followed from one to another.
        string known = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{workspaceId:N} {visitor}")));
        bool blocked;

        lock (gate)
        {
            blocked = IsBlocked(workspaceId, $"v:{known}", from);
        }

        return new GuestGrant(Guid.Empty, workspaceId, anonymous, string.Empty, known) { CanWrite = access == AnonymousAccess.Create && !blocked };
    }

    /// <inheritdoc />
    public int Look(string visitor) => (int)(Convert.ToUInt32(visitor[..Math.Min(visitor.Length, 6)], 16) % looks);

    /// <inheritdoc />
    public IDisposable? Admit(Guid workspaceId, IPAddress? address, Action drop)
    {
        (IPAddress? Address, Action Drop) entry = (address, drop);

        lock (gate)
        {
            if (accounts.Settings(workspaceId).Anonymous == AnonymousAccess.Disallowed)
            {
                return null;
            }

            if (!visitors.TryGetValue(workspaceId, out List<(IPAddress? Address, Action Drop)>? connected))
            {
                visitors[workspaceId] = connected = [];
            }

            if (connected.Count >= maxVisitors || connected.Count(other => Equals(other.Address, address)) >= maxVisitorsPerAddress)
            {
                return null;
            }

            connected.Add(entry);
        }

        return new Watch(() =>
        {
            lock (gate)
            {
                if (visitors.TryGetValue(workspaceId, out List<(IPAddress? Address, Action Drop)>? connected))
                {
                    connected.Remove(entry);
                }
            }
        });
    }

    /// <inheritdoc />
    public void DropAnonymous(Guid workspaceId)
    {
        List<Action> drops = [];

        lock (gate)
        {
            if (visitors.Remove(workspaceId, out List<(IPAddress? Address, Action Drop)>? connected))
            {
                drops.AddRange(connected.Select(entry => entry.Drop));
            }
        }

        Drop(drops);
    }

    /// <inheritdoc />
    public async Task<TrackerBoard> List(Guid workspaceId, BoardActor actor, CancellationToken cancellation)
    {
        WorkspaceInfo main = await Main(workspaceId, cancellation);
        Sync(workspaceId);
        List<StoredChange> changes;

        lock (gate)
        {
            changes = [.. Board(workspaceId).Changes];
        }

        List<ChangeSummary> summaries = [];

        foreach (StoredChange change in changes)
        {
            summaries.Add(await Summarize(change, actor, cancellation));
        }

        return new TrackerBoard { Name = main.Name, LinkName = main.LinkName, Changes = [.. summaries.OrderByDescending(summary => summary.IsTracked).ThenByDescending(summary => summary.LastActivityAt).ThenByDescending(summary => summary.CreatedAt)] };
    }

    /// <inheritdoc />
    public async Task<ChangeDetail> Read(Guid workspaceId, Guid changeId, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);
        StoredChange change = Locked(workspaceId, changeId, found => found);
        ChangeSummary summary = await Summarize(change, actor, cancellation);
        StoredSideSession? side = Side(change);
        string? error = side?.Error;

        if (side is not null && error is null)
        {
            error = (await agenda.Get(change.SessionId!.Value, cancellation)).Error;
        }

        IReadOnlyList<ChangeEntry> work = change.MergedAt is not null ? await Kept(change.Id, cancellation) : side is not null ? await Work(change.SessionId!.Value, true, cancellation) : [];

        lock (gate)
        {
            bool runs = actor.Level >= GuestLevel.Developer;
            IReadOnlyList<ChangeCollaborator> collaborators = runs && change.MergedAt is null ? Collaborators(change) : [];
            StoredChange? covering = change.DuplicateOf is { } other ? Board(workspaceId).Changes.FirstOrDefault(entry => entry.Id == other) : null;

            return new ChangeDetail
            {
                Summary = summary,
                SessionId = side is null ? null : change.SessionId,
                Error = error,
                Loop = side is null ? null : loops.Get(change.SessionId!.Value),
                AutoComplete = side?.AutoComplete ?? change.AutoComplete,
                AutoMerge = side?.AutoMerge ?? change.AutoMerge,
                IsLocked = change.IsLocked,
                Comments = [.. change.Comments.Select(comment => new ChangeComment { Id = comment.Id, Author = Present(comment.Author), Text = comment.Text, Time = comment.Time, Files = Present(comment.Files) })],
                Files = Present(change.Files),
                ClosedBy = change.ClosedBy is { } closer ? Present(closer) : null,
                CloseReason = change.CloseReason,
                DuplicateOf = change.DuplicateOf,
                DuplicateTitle = covering is null ? null : Side(covering)?.Title ?? covering.Title,
                Work = [.. work.Select(entry => entry.Role == MessageRole.User ? entry with { Sender = Sender(workspaceId, entry.Sender) } : entry)],
                Prompts = [.. change.Prompts.Where(prompt => !prompt.IsSending).Select(prompt => new PreparedPrompt
                {
                    Id = prompt.Id,
                    Text = prompt.Text,
                    Revision = prompt.Revision,
                    CanEdit = CanEdit(change, prompt, actor) && !IsBlocked(workspaceId, actor),
                    Files = [.. prompt.Files],
                    Editors = runs ? [.. collaborators.Where(someone => Grants(change, prompt, someone.Id)).Select(someone => someone.Id)] : []
                })],
                Collaborators = collaborators
            };
        }
    }

    /// <inheritdoc />
    public async Task<Guid> Create(Guid workspaceId, string title, string text, IReadOnlyList<UploadedFile> files, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        string trimmed = title.Trim();

        if (trimmed.Length == 0 || trimmed.Length > maxTitle || trimmed.Any(char.IsControl))
        {
            throw new RequestException($"Give the change a title of up to {maxTitle} characters.");
        }

        text = text.ReplaceLineEndings("\n");
        RequireLength(text, actor.Level >= GuestLevel.Developer ? maxPrompt : maxReporterPrompt, "prompt");
        List<(StoredChangeFile File, byte[] Data)> attached = Decode(files, actor);
        Guid id = Guid.NewGuid();

        lock (gate)
        {
            RequireUnblocked(workspaceId, actor);

            if (Board(workspaceId).Changes.Count >= maxChanges)
            {
                throw new RequestException("The tracker is full. Delete changes to report more.");
            }

            Throttle(workspaceId, actor, attached.Sum(entry => entry.File.Size));
        }

        await Keep(id, attached, cancellation);

        lock (gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            StoredPerson reporter = Person(actor);
            StoredChange change = new() { Id = id, Title = trimmed, Reporter = reporter, CreatedAt = now, ActivityAt = now, Report = text, Files = [.. attached.Select(entry => entry.File)] };
            change.Seen[actor.Identity] = now;
            change.Prompts.Add(new StoredPrompt { Id = Guid.NewGuid(), IsFirst = true, Text = text, Contributors = [actor.Identity], Files = [.. change.Files.Select(file => file.Id)] });
            Board(workspaceId).Changes.Add(change);
        }

        Changed(workspaceId, id);
        return id;
    }

    /// <inheritdoc />
    public async Task Comment(Guid workspaceId, Guid changeId, string text, IReadOnlyList<UploadedFile> files, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        string trimmed = text.Trim();
        List<(StoredChangeFile File, byte[] Data)> attached = Decode(files, actor);

        if (trimmed.Length == 0 && attached.Count == 0)
        {
            throw new RequestException("Write a comment.");
        }

        RequireLength(trimmed, maxComment, "comment");

        Locked(workspaceId, changeId, change =>
        {
            RequireUnblocked(workspaceId, actor);

            if (change.IsLocked && actor.Level == GuestLevel.Reporter)
            {
                throw new RequestException("Comments on this change are locked.");
            }

            if (change.Comments.Count >= maxComments)
            {
                throw new RequestException("This change takes no more comments.");
            }

            Throttle(workspaceId, actor, attached.Sum(entry => entry.File.Size));
            return change;
        });

        await Keep(changeId, attached, cancellation);

        try
        {
            Locked(workspaceId, changeId, change =>
            {
                DateTimeOffset now = time.GetUtcNow();
                change.Comments.Add(new StoredComment(Guid.NewGuid(), Person(actor), trimmed, now) { Files = [.. attached.Select(entry => entry.File)] });
                change.ActivityAt = now;
                change.NewsAt = now;
                change.Seen[actor.Identity] = now;
                return change;
            });
        }
        catch (RequestException)
        {
            attached.ForEach(entry => Delete(FilePath(changeId, entry.File.Id)));
            throw;
        }

        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task DeleteComment(Guid workspaceId, Guid changeId, Guid commentId, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        List<StoredChangeFile> gone = [];
        Locked(workspaceId, changeId, change =>
        {
            StoredComment comment = CommentOf(change, commentId);
            change.Comments.Remove(comment);
            gone = comment.Files;
            change.Prompts.ForEach(prompt => prompt.Files.ExceptWith(gone.Select(file => file.Id)));
            return change;
        });
        gone.ForEach(file => Delete(FilePath(changeId, file.Id)));
        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task Track(Guid workspaceId, Guid changeId, bool tracked, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        bool changed = false;
        Locked(workspaceId, changeId, change =>
        {
            if (tracked)
            {
                changed = change.Trackers.Add(actor.Identity);

                // What happened before it was tracked is not news.
                change.Seen[actor.Identity] = time.GetUtcNow();
            }
            else
            {
                changed = change.Trackers.Remove(actor.Identity);
            }

            return change;
        });

        if (changed)
        {
            Changed(workspaceId, changeId);
        }
    }

    /// <inheritdoc />
    public async Task See(Guid workspaceId, Guid changeId, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        bool noted = Locked(workspaceId, changeId, change =>
        {
            // Only those who follow it are kept, so that looking around leaves nothing behind.
            if (!IsMine(change, actor.Identity) && !change.Trackers.Contains(actor.Identity))
            {
                return false;
            }

            change.Seen[actor.Identity] = time.GetUtcNow();
            return true;
        });

        if (noted)
        {
            Schedule(workspaceId);
        }
    }

    /// <inheritdoc />
    public async Task<Guid?> Close(Guid workspaceId, Guid changeId, string? reason, Guid? duplicateOf, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);
        string? why = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        if (why is null && duplicateOf is null)
        {
            throw new RequestException("Say why the change is declined.");
        }

        RequireLength(why ?? string.Empty, maxComment, "reason");

        StoredChange change = Locked(workspaceId, changeId, found =>
        {
            RequireUnmerged(found);
            RequireNotSending(found);

            if (duplicateOf is { } other && (other == changeId || Board(workspaceId).Changes.All(entry => entry.Id != other)))
            {
                throw new RequestException("Choose the change that already covers this one.");
            }

            return found;
        });
        Guid? held = null;

        if (Side(change) is { } side)
        {
            Guid session = change.SessionId!.Value;
            if (side.IsMerging)
            {
                throw new RequestException("The change is being merged.");
            }

            if (side.State != SideSessionState.Ready || activity.Get(session) != WorkspaceState.Ready || prompts.IsBusy(session))
            {
                throw new RequestException("The change is being worked on. Stop it first.");
            }

            // A loop or a queued prompt would otherwise go on with a change nobody wants.
            Agenda next = await agenda.Get(session, cancellation);

            if (next.IsPaused || next.IsStopped || next.Items.Count > 0)
            {
                held = session;
            }

            await workspaces.UpdateSide(session, current => current with { IsClosed = true, IsComplete = false });
        }

        lock (gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            change.ClosedAs = duplicateOf is null ? ChangeStatus.Declined : ChangeStatus.Duplicate;
            change.ClosedBy = Person(actor);
            change.CloseReason = why;
            change.DuplicateOf = duplicateOf;
            change.ActivityAt = now;
            change.NewsAt = now;
            change.Seen[actor.Identity] = now;
        }

        Changed(workspaceId, changeId);
        return held;
    }

    /// <inheritdoc />
    public async Task Reopen(Guid workspaceId, Guid changeId, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);
        StoredChange reopened = Locked(workspaceId, changeId, found => found.ClosedAs is null ? throw new RequestException("The change is not closed.") : found);

        if (Side(reopened) is not null)
        {
            await workspaces.UpdateSide(reopened.SessionId!.Value, current => current with { IsClosed = false });
        }

        Locked(workspaceId, changeId, change =>
        {

            DateTimeOffset now = time.GetUtcNow();
            Unclose(change);
            change.ActivityAt = now;
            change.NewsAt = now;
            change.Seen[actor.Identity] = now;
            return change;
        });
        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task SetPromptFile(Guid workspaceId, Guid changeId, Guid promptId, Guid fileId, bool enabled, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Locked(workspaceId, changeId, change =>
        {
            RequireOpen(change);
            StoredPrompt prompt = Prompt(change, promptId);

            if (!CanEdit(change, prompt, actor))
            {
                throw new RequestException("You may not edit this prompt.");
            }

            if (prompt.IsSending)
            {
                throw new RequestException("The prompt is being sent.");
            }

            if (enabled)
            {
                prompt.Files.Add(FileOf(change, fileId).Id);
            }
            else
            {
                prompt.Files.Remove(fileId);
            }

            return change;
        });
        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task<UploadedFile> ReadFile(Guid workspaceId, Guid changeId, Guid fileId, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        StoredChangeFile found = Locked(workspaceId, changeId, change => FileOf(change, fileId));

        try
        {
            return new UploadedFile { Name = found.Name, Data = Convert.ToBase64String(await File.ReadAllBytesAsync(FilePath(changeId, fileId), cancellation)) };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new RequestException("The file is no longer on the server.");
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> Search(Guid workspaceId, string text, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);
        string wanted = text.Trim();

        bool Holds(string? value) => value?.Contains(wanted, StringComparison.OrdinalIgnoreCase) == true;

        lock (gate)
        {
            return [.. Board(workspaceId).Changes.Where(change =>
                Holds(Side(change)?.Title ?? change.Title) || Holds(change.Report) || Holds(change.CloseReason) || Holds(Present(change.Reporter).Name)
                || change.Prompts.Any(prompt => Holds(prompt.Text))
                || change.Comments.Any(comment => Holds(comment.Text) || Holds(Present(comment.Author).Name))
                || Files(change).Any(file => Holds(file.Name))).Select(change => change.Id)];
        }
    }

    /// <inheritdoc />
    public async Task<ChangePerson> Block(Guid workspaceId, Guid changeId, Guid? commentId, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        ChangePerson? blocked = null;
        Locked(workspaceId, changeId, change =>
        {
            StoredPerson person = commentId is { } id ? CommentOf(change, id).Author : change.Reporter;

            if (!person.Identity.StartsWith("v:", StringComparison.Ordinal))
            {
                throw new RequestException("Only someone without an account can be blocked. Deactivate an account in Members.");
            }

            List<StoredBlock> blocks = Board(workspaceId).Blocked;

            if (blocks.Any(block => block.Identity == person.Identity))
            {
                throw new RequestException("They are blocked already.");
            }

            blocks.Add(new StoredBlock(Guid.NewGuid(), person.Identity, person.Address, time.GetUtcNow()));
            blocked = Present(person);
            return change;
        });
        Schedule(workspaceId);

        // They connect again with what they may still do.
        DropAnonymous(workspaceId);
        return blocked!;
    }

    /// <inheritdoc />
    public async Task<ChangePerson> Unblock(Guid workspaceId, Guid blockId, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        StoredBlock found;

        lock (gate)
        {
            List<StoredBlock> blocks = Board(workspaceId).Blocked;
            found = blocks.FirstOrDefault(block => block.Id == blockId) ?? throw new RequestException("The block was lifted already.");
            blocks.Remove(found);
        }

        Schedule(workspaceId);
        DropAnonymous(workspaceId);
        return Present(new StoredPerson(found.Identity, anonymous));
    }

    /// <inheritdoc />
    public IReadOnlyList<BlockedVisitor> Blocked(Guid workspaceId)
    {
        lock (gate)
        {
            return [.. (boards.GetValueOrDefault(workspaceId)?.Blocked ?? []).OrderByDescending(block => block.Time).Select(block => new BlockedVisitor { Id = block.Id, Look = Look(block.Identity[2..]), BlockedAt = block.Time })];
        }
    }

    /// <inheritdoc />
    public async Task SetLocked(Guid workspaceId, Guid changeId, bool locked, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Locked(workspaceId, changeId, change =>
        {
            change.IsLocked = locked;
            return change;
        });
        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task AddPrompt(Guid workspaceId, Guid changeId, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Locked(workspaceId, changeId, change =>
        {
            RequireOpen(change);

            if (change.Prompts.Count >= maxPrompts)
            {
                throw new RequestException($"A change holds up to {maxPrompts} prepared prompts.");
            }

            change.Prompts.Add(new StoredPrompt { Id = Guid.NewGuid() });
            return change;
        });
        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task Edit(Guid workspaceId, Guid changeId, Guid promptId, int revision, TextSplice splice, string? editId, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        splice = splice with { Text = splice.Text.ReplaceLineEndings("\n") };

        // Told inside the lock, so that every client hears the edits of a prompt in the order they were made.
        Locked(workspaceId, changeId, change =>
        {
            RequireOpen(change);
            RequireUnblocked(workspaceId, actor);
            StoredPrompt prompt = Prompt(change, promptId);

            if (!CanEdit(change, prompt, actor))
            {
                throw new RequestException("You may not edit this prompt.");
            }

            if (prompt.IsSending)
            {
                throw new RequestException("The prompt is being sent.");
            }

            int missed = prompt.Revision - revision;

            if (missed < 0 || missed > prompt.Recent.Count)
            {
                throw new RequestException("The prompt moved on. Read it again.");
            }

            TextSplice restated = prompt.Recent.TakeLast(missed).Aggregate(splice, (edit, first) => edit.After(first));

            if (!restated.Fits(prompt.Text) || splice.Text.Length > maxPrompt)
            {
                throw new RequestException("The edit does not fit the prompt.");
            }

            string edited = restated.Apply(prompt.Text);
            int most = actor.Level >= GuestLevel.Developer ? maxPrompt : maxReporterPrompt;

            if (edited.Length > most && edited.Length > prompt.Text.Length)
            {
                throw new RequestException($"The prompt can be at most {most} characters.");
            }

            if (actor.Level < GuestLevel.Developer)
            {
                Count($"edit:{Source(actor)}", editsPerAddress);
            }

            prompt.Text = edited;
            prompt.Revision++;
            prompt.Recent.Add(restated);

            if (prompt.Recent.Count > maxRecent)
            {
                prompt.Recent.RemoveAt(0);
            }

            prompt.Contributors.Add(actor.Identity);
            change.ActivityAt = time.GetUtcNow();
            ChangePerson editor = Present(new StoredPerson(actor.Identity, actor.Name));
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.PreparedPromptEdited, WorkspaceId = workspaceId, ChangeId = changeId, PromptId = promptId, Revision = prompt.Revision, Splice = restated, EditId = editId, Editor = Marked(editor), EditorLook = editor.Look });
            return change;
        });

        Schedule(workspaceId);
    }

    /// <inheritdoc />
    public async Task RemovePrompt(Guid workspaceId, Guid changeId, Guid promptId, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Locked(workspaceId, changeId, change =>
        {
            StoredPrompt prompt = Prompt(change, promptId);

            if (prompt.IsSending)
            {
                throw new RequestException("The prompt is being sent.");
            }

            change.Prompts.Remove(prompt);
            return change;
        });
        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task SetAccess(Guid workspaceId, Guid changeId, Guid? promptId, string collaborator, bool enabled, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Locked(workspaceId, changeId, change =>
        {
            RequireOpen(change);
            ChangeCollaborator someone = Collaborators(change).FirstOrDefault(entry => entry.Id == collaborator) ?? throw new RequestException("Only the reporter and accounts that commented can be given access.");
            StoredPrompt? prompt = promptId is { } wanted ? Prompt(change, wanted) : null;
            bool reported = change.Reporter.Identity == collaborator;

            if (someone.IsAnonymous)
            {
                if (prompt is not { IsFirst: true })
                {
                    throw new RequestException("Someone without an account cannot be given more.");
                }

                change.IsReporterRevoked = !enabled;
            }
            else if (prompt is null)
            {
                if (enabled)
                {
                    change.AllEditors.Add(collaborator);
                }
                else
                {
                    change.AllEditors.Remove(collaborator);
                    change.Prompts.ForEach(entry => entry.Editors.Remove(collaborator));
                }

                if (reported)
                {
                    change.IsReporterRevoked = !enabled;
                }
            }
            else
            {
                if (enabled)
                {
                    prompt.Editors.Add(collaborator);
                }
                else
                {
                    // Access to all becomes access to each of the others, so this one can be taken away.
                    if (change.AllEditors.Remove(collaborator))
                    {
                        change.Prompts.ForEach(entry => entry.Editors.Add(collaborator));
                    }

                    prompt.Editors.Remove(collaborator);
                }

                if (reported && prompt.IsFirst)
                {
                    change.IsReporterRevoked = !enabled;
                }
            }

            return change;
        });
        Changed(workspaceId, changeId);
    }

    /// <inheritdoc />
    public async Task<PreparedSend> Take(Guid workspaceId, Guid changeId, Guid promptId, int revision, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);
        PreparedSend? taken = null;

        Locked(workspaceId, changeId, change =>
        {
            RequireOpen(change);
            StoredPrompt prompt = Prompt(change, promptId);

            if (Side(change)?.WorkRefusal is { } refusal)
            {
                throw new RequestException(refusal);
            }

            if (prompt.Revision != revision)
            {
                throw new RequestException("This prompt changed since you saw it. Read it before sending.");
            }

            if (prompt.IsSending)
            {
                throw new RequestException("The prompt is being sent.");
            }

            if (string.IsNullOrWhiteSpace(prompt.Text))
            {
                throw new RequestException("The prompt is empty.");
            }

            if (change.SessionId is null)
            {
                if (change.IsStarting)
                {
                    throw new RequestException("The change is being started. Send this once it has.");
                }

                change.IsStarting = true;
                starting[workspaceId] = starting.GetValueOrDefault(workspaceId) + 1;
            }

            prompt.IsSending = true;
            PromptFile[] files = [.. Files(change).Where(file => prompt.Files.Contains(file.Id)).Select(file => new PromptFile(file.Name, FilePath(changeId, file.Id)))];
            taken = new PreparedSend(change.SessionId, change.Title, prompt.Text.Trim(), [.. prompt.Contributors.Select(Credit).OfType<Contributor>().Distinct()], files, change.SessionId is null ? new ChangeMarks { AutoComplete = change.AutoComplete, AutoCompleteByOwner = change.AutoCompleteByOwner, AutoMerge = change.AutoMerge } : null);
            return change;
        });

        Changed(workspaceId, changeId);
        return taken!;
    }

    /// <inheritdoc />
    public void Sent(Guid workspaceId, Guid changeId, Guid promptId, Guid sessionId) => Finish(workspaceId, changeId, change =>
    {
        change.SessionId = sessionId;
        change.ActivityAt = time.GetUtcNow();
        change.Prompts.RemoveAll(prompt => prompt.Id == promptId);
    });

    /// <inheritdoc />
    public void Release(Guid workspaceId, Guid changeId, Guid promptId) => Finish(workspaceId, changeId, change =>
    {
        foreach (StoredPrompt prompt in change.Prompts.Where(prompt => prompt.Id == promptId))
        {
            prompt.IsSending = false;
        }
    });

    /// <inheritdoc />
    public async Task<Guid?> SetMarks(Guid workspaceId, Guid changeId, bool? autoComplete, bool? autoMerge, bool byOwner, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);

        Guid? session = Locked(workspaceId, changeId, change =>
        {
            RequireOpen(change);

            if (change.SessionId is { } existing)
            {
                return existing;
            }

            if (change.IsStarting)
            {
                throw new RequestException("The change is being started. Mark it once it has.");
            }

            if (autoComplete is { } completes)
            {
                change.AutoComplete = completes;
                change.AutoCompleteByOwner = byOwner;
            }

            change.AutoMerge = autoMerge ?? change.AutoMerge;
            return (Guid?)null;
        });

        if (session is null)
        {
            Changed(workspaceId, changeId);
        }

        return session;
    }

    /// <inheritdoc />
    public async Task<Guid?> SessionOf(Guid workspaceId, Guid changeId, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);
        return Locked(workspaceId, changeId, change => change.IsStarting || change.Prompts.Any(prompt => prompt.IsSending) ? throw new RequestException("A prompt of this change is being sent.") : Side(change) is null ? null : change.SessionId);
    }

    /// <inheritdoc />
    public Task Remove(Guid workspaceId, Guid changeId)
    {
        lock (gate)
        {
            Board(workspaceId).Changes.RemoveAll(change => change.Id == changeId);
        }

        Delete(WorkFile(changeId));
        DeleteFiles(changeId);
        Changed(workspaceId, changeId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task Merged(Guid sessionId)
    {
        if (workspaces.GetSide(sessionId) is not { Title: { } title } side)
        {
            return;
        }

        // A change nobody looked at in the tracker is kept there all the same.
        Sync(side.ParentId);
        StoredChange? change;

        lock (gate)
        {
            change = Board(side.ParentId).Changes.FirstOrDefault(entry => entry.SessionId == sessionId);
        }

        if (change is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<ChangeEntry> work = await Work(sessionId, false, CancellationToken.None);

            if (folder.Length > 0)
            {
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(WorkFile(change.Id), JsonSerializer.Serialize(work, options), CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
            // The change is merged whatever becomes of the record of its conversation.
        }

        lock (gate)
        {
            change.Title = title;
            change.MergedAt = time.GetUtcNow();
            change.ActivityAt = change.MergedAt;
            change.NewsAt = change.MergedAt;
            change.Prompts.Clear();
            Unclose(change);
        }

        Changed(side.ParentId, change.Id);
    }

    /// <inheritdoc />
    public void Forget(Guid workspaceId)
    {
        List<Guid> changes;

        lock (gate)
        {
            changes = boards.Remove(workspaceId, out StoredBoard? board) ? [.. board.Changes.Select(change => change.Id)] : [];
            unwritten.Remove(workspaceId);
        }

        foreach (Guid change in changes)
        {
            Delete(WorkFile(change));
            DeleteFiles(change);
        }

        if (folder.Length > 0)
        {
            Delete(BoardFile(workspaceId));
        }

        DropAnonymous(workspaceId);
    }

    private async Task<WorkspaceInfo> Main(Guid workspaceId, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(workspaceId, cancellation);
        return workspace.Side is null && workspace.Tracking == TrackingMode.Managed ? workspace : throw new RequestException("The tracker is for a workspace that is tracked in managed mode.");
    }

    private StoredBoard Board(Guid workspaceId)
    {
        if (!boards.TryGetValue(workspaceId, out StoredBoard? board))
        {
            boards[workspaceId] = board = new();
        }

        return board;
    }

    private T Locked<T>(Guid workspaceId, Guid changeId, Func<StoredChange, T> action)
    {
        lock (gate)
        {
            return action(Board(workspaceId).Changes.FirstOrDefault(change => change.Id == changeId) ?? throw new RequestException("The change no longer exists."));
        }
    }

    private StoredPrompt Prompt(StoredChange change, Guid promptId) => change.Prompts.FirstOrDefault(prompt => prompt.Id == promptId) ?? throw new RequestException("The prompt no longer exists.");

    private void RequireUnmerged(StoredChange change)
    {
        if (change.MergedAt is not null)
        {
            throw new RequestException("The change is merged.");
        }
    }

    private void RequireOpen(StoredChange change)
    {
        RequireUnmerged(change);

        if (change.ClosedAs is not null)
        {
            throw new RequestException("The change is closed. Reopen it first.");
        }
    }

    private void RequireNotSending(StoredChange change)
    {
        if (change.IsStarting || change.Prompts.Any(prompt => prompt.IsSending))
        {
            throw new RequestException("A prompt of this change is being sent.");
        }
    }

    private void Unclose(StoredChange change)
    {
        change.ClosedAs = null;
        change.ClosedBy = null;
        change.CloseReason = null;
        change.DuplicateOf = null;
    }

    private StoredComment CommentOf(StoredChange change, Guid commentId) => change.Comments.FirstOrDefault(comment => comment.Id == commentId) ?? throw new RequestException("The comment no longer exists.");

    private IEnumerable<StoredChangeFile> Files(StoredChange change) => change.Files.Concat(change.Comments.SelectMany(comment => comment.Files));

    private StoredChangeFile FileOf(StoredChange change, Guid fileId) => Files(change).FirstOrDefault(file => file.Id == fileId) ?? throw new RequestException("The file no longer exists.");

    private IReadOnlyList<TrackerFile> Present(IEnumerable<StoredChangeFile> files) => [.. files.Select(file => new TrackerFile { Id = file.Id, Name = file.Name, Size = file.Size })];

    private StoredPerson Person(BoardActor actor) => new(actor.Identity, actor.Name) { Address = actor.Visitor is null ? null : actor.Address?.ToString() };

    // Both the browser and the address it wrote from are blocked, since the browser's secret is easily thrown away.
    private bool IsBlocked(Guid workspaceId, string identity, IPAddress? from)
        => boards.GetValueOrDefault(workspaceId)?.Blocked.Any(block => block.Identity == identity || from is not null && block.Address == from.ToString()) == true;

    private bool IsBlocked(Guid workspaceId, BoardActor actor) => actor.Visitor is not null && IsBlocked(workspaceId, actor.Identity, actor.Address);

    private void RequireUnblocked(Guid workspaceId, BoardActor actor)
    {
        if (IsBlocked(workspaceId, actor))
        {
            throw new RequestException("You can no longer post here.");
        }
    }

    private List<(StoredChangeFile File, byte[] Data)> Decode(IReadOnlyList<UploadedFile> files, BoardActor actor)
    {
        if (files.Count == 0)
        {
            return [];
        }

        if (actor.Visitor is not null)
        {
            throw new RequestException("Sign in to attach files.");
        }

        if (folder.Length == 0)
        {
            throw new RequestException("This server keeps no files.");
        }

        string tooLarge = $"Attached files can be up to {maxPostBytes / 1024 / 1024} MB together.";

        if (files.Count > maxFilesPerPost)
        {
            throw new RequestException($"Attach up to {maxFilesPerPost} files at a time.");
        }

        // Checked before anything is decoded, with room for the padding of each.
        if (files.Sum(file => (long)file.Data.Length) > maxPostBytes / 3 * 4 + 4 * maxFilesPerPost)
        {
            throw new RequestException(tooLarge);
        }

        List<(StoredChangeFile File, byte[] Data)> decoded = [];

        foreach (UploadedFile file in files)
        {
            byte[] bytes = new byte[file.Data.Length / 4 * 3 + 3];

            if (!Convert.TryFromBase64String(file.Data, bytes, out int length) || length == 0)
            {
                throw new RequestException("An attached file is empty or not valid base64.");
            }

            decoded.Add((new StoredChangeFile(Guid.NewGuid(), CleanName(file.Name), length), bytes[..length]));
        }

        return decoded.Sum(entry => entry.File.Size) <= maxPostBytes ? decoded : throw new RequestException(tooLarge);
    }

    private string CleanName(string name)
    {
        string clean = string.Concat(name.Split(['/', '\\']).Last().Where(character => !char.IsControl(character) && !Path.GetInvalidFileNameChars().Contains(character))).Trim();

        if (clean.Length > maxFileName)
        {
            // The end holds the extension, which tells what the file is.
            clean = clean[^maxFileName..];
        }

        return clean.Length == 0 ? "file" : clean;
    }

    private async Task Keep(Guid changeId, List<(StoredChangeFile File, byte[] Data)> files, CancellationToken cancellation)
    {
        if (files.Count == 0)
        {
            return;
        }

        Directory.CreateDirectory(FilesFolder(changeId));

        foreach ((StoredChangeFile file, byte[] data) in files)
        {
            await File.WriteAllBytesAsync(FilePath(changeId, file.Id), data, cancellation);
        }
    }

    private void DeleteFiles(Guid changeId)
    {
        try
        {
            if (folder.Length > 0 && Directory.Exists(FilesFolder(changeId)))
            {
                Directory.Delete(FilesFolder(changeId), true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string FilesFolder(Guid changeId) => Path.Combine(folder, "files", $"{changeId:N}");

    private string FilePath(Guid changeId, Guid fileId) => Path.Combine(FilesFolder(changeId), $"{fileId:N}");

    private void RequireLength(string text, int most, string what)
    {
        if (text.Length > most)
        {
            throw new RequestException($"The {what} can be at most {most} characters.");
        }
    }

    // Takes up the changes made elsewhere, such as by a message in the normal view, and drops those deleted there.
    private void Sync(Guid workspaceId)
    {
        IReadOnlyList<(Guid Id, StoredSideSession Side)> sessions = [.. workspaces.Sides(workspaceId).Where(entry => entry.Side.Title is not null)];
        bool changed = false;

        lock (gate)
        {
            StoredBoard board = Board(workspaceId);
            HashSet<Guid> existing = [.. sessions.Select(entry => entry.Id)];
            // A closed change stays as a record of why, also once its copy is deleted.
            foreach (StoredChange change in board.Changes.Where(change => change.ClosedAs is not null && change.SessionId is { } session && !existing.Contains(session)))
            {
                change.SessionId = null;
                changed = true;
            }

            changed |= board.Changes.RemoveAll(change => change.SessionId is { } session && change.MergedAt is null && !existing.Contains(session)) > 0;

            // The session of a first prompt that is on its way is already the change's.
            if (starting.GetValueOrDefault(workspaceId) == 0)
            {
                HashSet<Guid> known = [.. board.Changes.Select(change => change.SessionId).OfType<Guid>()];

                foreach ((Guid id, StoredSideSession side) in sessions.Where(entry => !known.Contains(entry.Id)))
                {
                    board.Changes.Add(new StoredChange { Id = Guid.NewGuid(), Title = side.Title!, Reporter = Starter(workspaceId, id), CreatedAt = time.GetUtcNow(), ActivityAt = time.GetUtcNow(), SessionId = id });
                    changed = true;
                }
            }
        }

        if (changed)
        {
            Schedule(workspaceId);
        }
    }

    private StoredPerson Starter(Guid workspaceId, Guid sessionId)
    {
        if (workspaces.GetCredit(sessionId)?.Asker?.Guest is not { } guest)
        {
            return new("owner", workspaces.GetOwner(workspaceId)?.Name ?? "Owner");
        }

        return new($"a:{guest.Account ?? Guid.Empty:N}", guest.Name);
    }

    private StoredSideSession? Side(StoredChange change) => change is { SessionId: { } session, MergedAt: null } ? workspaces.GetSide(session) : null;

    private async Task<ChangeSummary> Summarize(StoredChange change, BoardActor actor, CancellationToken cancellation)
    {
        StoredSideSession? side = Side(change);
        ChangeStatus status = change.MergedAt is not null ? ChangeStatus.Done : side is null ? change.IsStarting ? ChangeStatus.Working : ChangeStatus.Open : await Status(change.SessionId!.Value, side, cancellation);

        lock (gate)
        {
            string me = actor.Identity;
            bool mine = IsMine(change, me);
            bool tracked = change.Trackers.Contains(me);

            return new ChangeSummary
            {
                Id = change.Id,
                SessionId = side is null ? null : change.SessionId,
                Title = side?.Title ?? change.Title,
                Status = status == ChangeStatus.Merging ? status : change.ClosedAs ?? status,
                Reporter = Present(change.Reporter),
                CreatedAt = change.CreatedAt,
                Comments = change.Comments.Count,
                IsComplete = side?.IsComplete == true,
                LastActivityAt = change.ActivityAt ?? change.Comments.Select(comment => comment.Time).Append(change.MergedAt ?? change.CreatedAt).Append(change.CreatedAt).Max(),
                LastNewsAt = change.NewsAt,
                IsMine = mine,
                IsTracked = tracked,
                IsUnread = (mine || tracked) && change.NewsAt is { } news && news > change.Seen.GetValueOrDefault(me)
            };
        }
    }

    private bool IsMine(StoredChange change, string identity) => change.Reporter.Identity == identity || change.Comments.Any(comment => comment.Author.Identity == identity);

    private async Task<ChangeStatus> Status(Guid sessionId, StoredSideSession side, CancellationToken cancellation)
    {
        if (side.IsMerging)
        {
            return ChangeStatus.Merging;
        }

        // Nothing of a complete change is under way, since it is only marked so then and takes no work after.
        if (side.IsComplete)
        {
            return ChangeStatus.Complete;
        }

        if (side.State != SideSessionState.Ready)
        {
            return ChangeStatus.Working;
        }

        Agenda next = await agenda.Get(sessionId, cancellation);

        // A pause shows as soon as it is asked for, while what was under way is still winding down.
        if (next.IsPaused)
        {
            return ChangeStatus.Paused;
        }

        bool busy = activity.Get(sessionId) != WorkspaceState.Ready || prompts.IsBusy(sessionId);

        if (!busy && next.IsStopped && (next.Error is not null || next.Items.Count > 0))
        {
            return ChangeStatus.Paused;
        }

        // A change with a loop is looping, whether a run is under way or the next one is waited for.
        if (next.Items.Any(item => item.Kind == AgendaKind.Loop))
        {
            return ChangeStatus.Looping;
        }

        return busy || next.Items.Count > 0 ? ChangeStatus.Working : ChangeStatus.Ready;
    }

    private async Task<IReadOnlyList<ChangeEntry>> Work(Guid sessionId, bool withQueued, CancellationToken cancellation)
    {
        List<ChatMessage> messages = [];
        string? before = null;

        do
        {
            ChatHistory page = await prompts.History(sessionId, before, int.MaxValue, int.MaxValue, cancellation);
            messages.InsertRange(0, page.Messages);
            before = page.Older;
        }
        while (before is not null && messages.Count < maxWork);

        List<ChangeEntry> work = [.. messages
            .Where(IsSaid)
            .Select(message => new ChangeEntry { Role = message.Role, Text = PromptPart.Split(message.Text).Body.Trim(), Time = message.Time, Sender = message.Role == MessageRole.User ? message.Sender : null })
            .Where(entry => entry.Text.Length > 0)];

        if (withQueued)
        {
            work.AddRange((await savedInputs.List(sessionId, cancellation))
                .Where(input => input is { IsQueued: true, IsLoop: false })
                .Select(input => new ChangeEntry { Role = MessageRole.User, Text = PromptPart.Split(input.Text).Body.Trim(), Time = input.Time, Sender = new[] { new Contributor { Guest = input.Sender } }.Label, IsQueued = true, InputId = input.Id }));
        }

        return work;
    }

    private async Task<IReadOnlyList<ChangeEntry>> Kept(Guid changeId, CancellationToken cancellation)
    {
        string file = WorkFile(changeId);

        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<List<ChangeEntry>>(await File.ReadAllTextAsync(file, cancellation), options) ?? [] : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private ChangePerson Present(StoredPerson person)
    {
        if (person.Identity.StartsWith("v:", StringComparison.Ordinal))
        {
            return new ChangePerson { Name = anonymous, Look = Look(person.Identity[2..]) };
        }

        if (AccountOf(person.Identity) is { } id)
        {
            Account? account = accounts.Get(id);
            return new ChangePerson { Name = account?.Name ?? person.Name, IsVerified = account?.IsVerified == true };
        }

        return new ChangePerson { Name = person.Name, IsVerified = person.Identity == "owner" };
    }

    private string Marked(ChangePerson person) => person.IsVerified ? $"{person.Name} {SenderLabel.Checkmark}" : person.Name;

    // Who sent the AI something, with a checkmark as it stands now.
    private string Sender(Guid workspaceId, string? label)
        // The owner sends without a name where git knows none.
        => label is null ? Marked(new ChangePerson { Name = workspaces.GetOwner(workspaceId)?.Name ?? "Owner", IsVerified = true }) : SenderLabel.Show(label, accounts.Get, workspaces.GetOwner(workspaceId)?.Name ?? "Owner", true);

    private Guid? AccountOf(string identity) => identity.StartsWith("a:", StringComparison.Ordinal) && Guid.TryParseExact(identity[2..], "N", out Guid id) ? id : null;

    // Someone without an account is told apart by address when it comes to how much they write, and an account by itself.
    private string Source(BoardActor actor) => actor.Address?.ToString() ?? actor.Identity;

    private Contributor? Credit(string identity)
    {
        if (identity == "owner")
        {
            return new Contributor();
        }

        // Whether the account is verified is looked at when a commit is made.
        return AccountOf(identity) is { } id && accounts.Get(id) is { } account ? new Contributor { Guest = new GitPerson(account.Name, account.Email) { Account = id } } : null;
    }

    private bool CanEdit(StoredChange change, StoredPrompt prompt, BoardActor actor) => change is { MergedAt: null, ClosedAs: null } && (actor.Level >= GuestLevel.Developer || Grants(change, prompt, actor.Identity));

    private bool Grants(StoredChange change, StoredPrompt prompt, string identity)
        => prompt.Editors.Contains(identity) || change.AllEditors.Contains(identity) || prompt.IsFirst && change.Reporter.Identity == identity && !change.IsReporterRevoked;

    // Those below Developer who have a say in this change: its reporter, and accounts that commented.
    private IReadOnlyList<ChangeCollaborator> Collaborators(StoredChange change)
    {
        List<ChangeCollaborator> found = [];

        foreach (StoredPerson person in change.Comments.Select(comment => comment.Author).Prepend(change.Reporter).DistinctBy(person => person.Identity))
        {
            bool reported = person.Identity == change.Reporter.Identity;
            bool isAnonymous = person.Identity.StartsWith("v:", StringComparison.Ordinal);

            if (isAnonymous ? !reported : AccountOf(person.Identity) is not { } id || accounts.Get(id) is not { Level: GuestLevel.Reporter, IsPending: false, IsDeactivated: false })
            {
                continue;
            }

            found.Add(new ChangeCollaborator
            {
                Id = person.Identity,
                Person = Present(person),
                HasAll = change.AllEditors.Contains(person.Identity),
                IsAnonymous = isAnonymous,
                OwnPromptId = reported ? change.Prompts.FirstOrDefault(prompt => prompt.IsFirst)?.Id : null
            });
        }

        return found;
    }

    private void Finish(Guid workspaceId, Guid changeId, Action<StoredChange> action)
    {
        lock (gate)
        {
            if (Board(workspaceId).Changes.FirstOrDefault(change => change.Id == changeId) is not { } found)
            {
                return;
            }

            if (found.IsStarting)
            {
                found.IsStarting = false;
                starting[workspaceId] = Math.Max(starting.GetValueOrDefault(workspaceId) - 1, 0);
            }

            action(found);
        }

        Changed(workspaceId, changeId);
    }

    // Anyone may make an account, so Reporters are held to the same pace as those without one.
    private void Throttle(Guid workspaceId, BoardActor actor, long bytes)
    {
        if (actor.Level >= GuestLevel.Developer)
        {
            return;
        }

        if (bytes > 0)
        {
            RequireRoom($"{Source(actor)}", bytes, uploadBytesPerAccount);
            RequireRoom($"{workspaceId:N}", bytes, uploadBytesPerWorkspace);
        }

        Count($"write:{Source(actor)}", writesPerAddress);
        Count($"reporting:{workspaceId:N}", writesPerWorkspace);

        if (bytes > 0)
        {
            uploads[$"{Source(actor)}"].Enqueue((time.GetUtcNow(), bytes));
            uploads[$"{workspaceId:N}"].Enqueue((time.GetUtcNow(), bytes));
        }
    }

    private void RequireRoom(string bucket, long bytes, long most)
    {
        DateTimeOffset now = time.GetUtcNow();

        if (!uploads.TryGetValue(bucket, out Queue<(DateTimeOffset Time, long Bytes)>? sent))
        {
            uploads[bucket] = sent = new();
        }

        while (sent.TryPeek(out (DateTimeOffset Time, long Bytes) oldest) && now - oldest.Time >= TimeSpan.FromHours(1))
        {
            sent.Dequeue();
        }

        if (sent.Sum(entry => entry.Bytes) + bytes > most)
        {
            throw new RequestException("Too many files at once. Try again in an hour.");
        }
    }

    private void Count(string bucket, int most)
    {
        DateTimeOffset now = time.GetUtcNow();

        if (!recent.TryGetValue(bucket, out Queue<DateTimeOffset>? times))
        {
            recent[bucket] = times = new();
        }

        while (times.TryPeek(out DateTimeOffset oldest) && now - oldest >= TimeSpan.FromMinutes(1))
        {
            times.Dequeue();
        }

        if (times.Count >= most)
        {
            throw new RequestException("Too much at once. Try again in a minute.");
        }

        times.Enqueue(now);

        if (recent.Count > 1000)
        {
            foreach (string stale in recent.Where(pair => pair.Value.Count == 0 || now - pair.Value.Last() >= TimeSpan.FromMinutes(1)).Select(pair => pair.Key).ToList())
            {
                recent.Remove(stale);
            }
        }
    }

    private void Heard(RemoteEvent heard)
    {
        // Names and checkmarks show in the tracker.
        if (heard.Kind == RemoteEventKind.MembersChanged)
        {
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.TrackerChanged, WorkspaceId = heard.WorkspaceId });
            return;
        }

        if (heard.Kind == RemoteEventKind.WorkspacesChanged)
        {
            List<Guid> tracked;

            lock (gate)
            {
                tracked = [.. boards.Keys];
            }

            foreach (Guid id in tracked)
            {
                events.Publish(new RemoteEvent { Kind = RemoteEventKind.TrackerChanged, WorkspaceId = id });
            }

            return;
        }

        bool matters = heard.Kind is RemoteEventKind.StateChanged or RemoteEventKind.SavedInputsChanged or RemoteEventKind.AgendaChanged or RemoteEventKind.WorkingChanged or RemoteEventKind.LoopChanged
            || heard is { Kind: RemoteEventKind.MessageAdded, Message: { IsWork: false, IsThought: false } };

        if (matters && workspaces.GetSide(heard.WorkspaceId) is { Title: not null } side)
        {
            Guid? changeId;
            bool active = false;

            lock (gate)
            {
                StoredChange? heardOf = boards.GetValueOrDefault(side.ParentId)?.Changes.FirstOrDefault(change => change.SessionId == heard.WorkspaceId);
                changeId = heardOf?.Id;

                if (heardOf is not null && heard is { Kind: RemoteEventKind.MessageAdded, Message: { } message } && IsSaid(message))
                {
                    heardOf.ActivityAt = time.GetUtcNow();
                    heardOf.NewsAt = message.Role == MessageRole.Assistant ? heardOf.ActivityAt : heardOf.NewsAt;
                    active = true;
                }
            }

            if (active)
            {
                Schedule(side.ParentId);
            }

            events.Publish(new RemoteEvent { Kind = RemoteEventKind.TrackerChanged, WorkspaceId = side.ParentId, ChangeId = changeId });
        }
    }

    // What a prompt or a reply is, as opposed to the work on the way and what is told about it.
    private bool IsSaid(ChatMessage message) => !(message.IsWork || message.IsThought || message.IsCommit || message.IsNotice || message.IsPause || message.IsResume || message.IsAutoPause || message.IsAutoResume || message.IsResponse);

    private void Changed(Guid workspaceId, Guid? changeId)
    {
        Schedule(workspaceId);
        events.Publish(new RemoteEvent { Kind = RemoteEventKind.TrackerChanged, WorkspaceId = workspaceId, ChangeId = changeId });
    }

    private void Schedule(Guid workspaceId)
    {
        lock (gate)
        {
            if (!unwritten.Add(workspaceId))
            {
                return;
            }
        }

        _ = Later(workspaceId);
    }

    private async Task Later(Guid workspaceId)
    {
        await Task.Delay(saveDelay);
        await Write(workspaceId);
    }

    private async Task Write(Guid workspaceId)
    {
        await writing.WaitAsync();

        try
        {
            string text;

            lock (gate)
            {
                if (!unwritten.Remove(workspaceId) || folder.Length == 0 || !boards.TryGetValue(workspaceId, out StoredBoard? board))
                {
                    return;
                }

                text = JsonSerializer.Serialize(board, options);
            }

            Directory.CreateDirectory(folder);
            string path = BoardFile(workspaceId);
            string temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, text);
            File.Move(temporary, path, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            writing.Release();
        }
    }

    private string BoardFile(Guid workspaceId) => Path.Combine(folder, $"{workspaceId:N}.json");

    private string WorkFile(Guid changeId) => Path.Combine(folder, $"{changeId:N}.work");

    private void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Drop(IEnumerable<Action> drops)
    {
        foreach (Action drop in drops)
        {
            try
            {
                drop();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or SocketException)
            {
            }
        }
    }

    private sealed class Watch(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
