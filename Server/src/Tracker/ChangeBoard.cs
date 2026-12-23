namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The trackers of the workspaces tracked in managed mode: the changes, their discussions, the prompts being written for them and who reaches them without a key.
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
    /// Takes someone who comes through public access.
    /// </summary>
    /// <param name="workspaceId">The workspace whose tracker they open.</param>
    /// <param name="name">The name they typed.</param>
    /// <param name="visitor">The secret their client keeps, by which they are known again.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>What their connection opens.</returns>
    /// <exception cref="RequestException">The workspace is not open to the public, or the name or secret is not usable.</exception>
    Task<GuestGrant> Welcome(Guid workspaceId, string? name, string? visitor, CancellationToken cancellation);

    /// <summary>
    /// Counts a connection of public access, which is dropped when the access ends.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="address">Where it comes from.</param>
    /// <param name="drop">Closes the connection.</param>
    /// <returns>What to dispose once it ends, or <see langword="null" /> when no more connections are taken.</returns>
    IDisposable? Admit(Guid workspaceId, IPAddress? address, Action drop);

    /// <summary>
    /// Lets anyone with the link open the tracker of a workspace, or no longer.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="enabled">Whether they may.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task SetPublic(Guid workspaceId, bool enabled, CancellationToken cancellation);

    /// <summary>
    /// Tells whether anyone who has the link may open the tracker of a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns><see langword="true" /> while public access is on.</returns>
    bool IsPublic(Guid workspaceId);

    /// <summary>
    /// Ends the public access of a workspace that is no longer tracked in managed mode.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task Reconsider(Guid workspaceId, CancellationToken cancellation);

    /// <summary>
    /// Lists the changes of a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The tracker.</returns>
    Task<TrackerBoard> List(Guid workspaceId, CancellationToken cancellation);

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
    /// <param name="actor">Who reports it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The identifier of the change.</returns>
    Task<Guid> Create(Guid workspaceId, string title, string text, BoardActor actor, CancellationToken cancellation);

    /// <summary>
    /// Adds a comment to the discussion of a change.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="changeId">The change.</param>
    /// <param name="text">The comment.</param>
    /// <param name="actor">Who comments.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is added.</returns>
    Task Comment(Guid workspaceId, Guid changeId, string text, BoardActor actor, CancellationToken cancellation);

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
    /// <param name="guests">The guest keys, by which people are known.</param>
    /// <param name="events">Where changes are told.</param>
    /// <param name="time">The clock.</param>
    public ChangeBoard(IWorkspaceManager workspaces, IPromptService prompts, ISavedInputs savedInputs, IWorkspaceActivity activity, IAgendaService agenda, IGuestKeys guests, IEventHub events, TimeProvider time)
    {
        this.workspaces = workspaces;
        this.prompts = prompts;
        this.savedInputs = savedInputs;
        this.activity = activity;
        this.agenda = agenda;
        this.guests = guests;
        this.events = events;
        this.time = time;
        events.Subscribe(Heard);
    }

    private readonly IWorkspaceManager workspaces;

    private readonly IPromptService prompts;

    private readonly ISavedInputs savedInputs;

    private readonly IWorkspaceActivity activity;

    private readonly IAgendaService agenda;

    private readonly IGuestKeys guests;

    private readonly IEventHub events;

    private readonly TimeProvider time;

    private readonly Lock gate = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly Dictionary<Guid, StoredBoard> boards = [];

    private readonly HashSet<Guid> unwritten = [];

    // How many sessions are being made for first prompts, whose changes must not be listed a second time meanwhile.
    private readonly Dictionary<Guid, int> starting = [];

    private readonly Dictionary<Guid, List<(IPAddress? Address, Action Drop)>> visitors = [];

    private readonly Dictionary<string, Queue<DateTimeOffset>> recent = [];

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly TimeSpan saveDelay = TimeSpan.FromMilliseconds(500);

    private readonly int maxTitle = 200;

    private readonly int maxComment = 4000;

    private readonly int maxPrompt = 100_000;

    private readonly int maxReporterPrompt = 20_000;

    private readonly int maxName = 40;

    private readonly int maxChanges = 2000;

    private readonly int maxComments = 1000;

    private readonly int maxPrompts = 20;

    private readonly int maxRecent = 200;

    private readonly int maxWork = 1000;

    private readonly int maxVisitors = 100;

    private readonly int maxVisitorsPerAddress = 10;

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
    public async Task<GuestGrant> Welcome(Guid workspaceId, string? name, string? visitor, CancellationToken cancellation)
    {
        string refused = "This workspace is not open to the public.";

        if (!IsPublic(workspaceId))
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

        string trimmed = name?.Trim() ?? string.Empty;

        if (trimmed.Length == 0 || trimmed.Length > maxName || trimmed.Any(letter => letter is '<' or '>' || char.IsControl(letter)))
        {
            throw new RequestException($"Enter a name of up to {maxName} characters.");
        }

        if (visitor is null || visitor.Length is < 16 or > 200)
        {
            throw new RequestException(refused);
        }

        return new GuestGrant(Guid.Empty, workspaceId, trimmed, string.Empty, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(visitor))));
    }

    /// <inheritdoc />
    public IDisposable? Admit(Guid workspaceId, IPAddress? address, Action drop)
    {
        (IPAddress? Address, Action Drop) entry = (address, drop);

        lock (gate)
        {
            if (!boards.TryGetValue(workspaceId, out StoredBoard? board) || !board.IsPublic)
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
    public async Task SetPublic(Guid workspaceId, bool enabled, CancellationToken cancellation)
    {
        if (enabled)
        {
            await Main(workspaceId, cancellation);
        }

        List<Action> drops = [];

        lock (gate)
        {
            Board(workspaceId).IsPublic = enabled;

            if (!enabled && visitors.Remove(workspaceId, out List<(IPAddress? Address, Action Drop)>? connected))
            {
                drops.AddRange(connected.Select(entry => entry.Drop));
            }
        }

        Changed(workspaceId, null);
        Drop(drops);
    }

    /// <inheritdoc />
    public async Task Reconsider(Guid workspaceId, CancellationToken cancellation)
    {
        if (IsPublic(workspaceId) && (await workspaces.Get(workspaceId, cancellation)).Tracking != TrackingMode.Managed)
        {
            await SetPublic(workspaceId, false, cancellation);
        }
    }

    /// <inheritdoc />
    public async Task<TrackerBoard> List(Guid workspaceId, CancellationToken cancellation)
    {
        WorkspaceInfo main = await Main(workspaceId, cancellation);
        Sync(workspaceId);
        List<StoredChange> changes;
        bool isPublic;

        lock (gate)
        {
            StoredBoard board = Board(workspaceId);
            changes = [.. board.Changes.OrderByDescending(change => change.CreatedAt)];
            isPublic = board.IsPublic;
        }

        List<ChangeSummary> summaries = [];

        foreach (StoredChange change in changes)
        {
            summaries.Add(await Summarize(change, cancellation));
        }

        return new TrackerBoard { Name = main.Name, LinkName = main.LinkName, Changes = summaries, IsPublic = isPublic };
    }

    /// <inheritdoc />
    public async Task<ChangeDetail> Read(Guid workspaceId, Guid changeId, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        Sync(workspaceId);
        StoredChange change = Locked(workspaceId, changeId, found => found);
        ChangeSummary summary = await Summarize(change, cancellation);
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

            return new ChangeDetail
            {
                Summary = summary,
                SessionId = side is null ? null : change.SessionId,
                Error = error,
                IsLocked = change.IsLocked,
                Comments = [.. change.Comments.Select(comment => new ChangeComment { Id = comment.Id, Author = Present(comment.Author), Text = comment.Text, Time = comment.Time })],
                Work = work,
                Prompts = [.. change.Prompts.Where(prompt => !prompt.IsSending).Select(prompt => new PreparedPrompt
                {
                    Id = prompt.Id,
                    Text = prompt.Text,
                    Revision = prompt.Revision,
                    CanEdit = CanEdit(change, prompt, actor),
                    Editors = runs ? [.. collaborators.Where(someone => Grants(change, prompt, someone.Id)).Select(someone => someone.Id)] : []
                })],
                Collaborators = collaborators
            };
        }
    }

    /// <inheritdoc />
    public async Task<Guid> Create(Guid workspaceId, string title, string text, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        string trimmed = title.Trim();

        if (trimmed.Length == 0 || trimmed.Length > maxTitle || trimmed.Any(char.IsControl))
        {
            throw new RequestException($"Give the change a title of up to {maxTitle} characters.");
        }

        text = text.ReplaceLineEndings("\n");
        RequireLength(text, actor.Level >= GuestLevel.Developer ? maxPrompt : maxReporterPrompt, "prompt");
        Guid id = Guid.NewGuid();

        lock (gate)
        {
            StoredBoard board = Board(workspaceId);

            if (board.Changes.Count >= maxChanges)
            {
                throw new RequestException("The tracker is full. Delete changes to report more.");
            }

            Throttle(workspaceId, actor);
            StoredPerson reporter = new(actor.Identity, actor.Name);
            StoredChange change = new() { Id = id, Title = trimmed, Reporter = reporter, CreatedAt = time.GetUtcNow() };
            change.Prompts.Add(new StoredPrompt { Id = Guid.NewGuid(), IsFirst = true, Text = text, Contributors = [actor.Identity] });
            board.Changes.Add(change);
        }

        Changed(workspaceId, id);
        return id;
    }

    /// <inheritdoc />
    public async Task Comment(Guid workspaceId, Guid changeId, string text, BoardActor actor, CancellationToken cancellation)
    {
        await Main(workspaceId, cancellation);
        string trimmed = text.Trim();

        if (trimmed.Length == 0)
        {
            throw new RequestException("Write a comment.");
        }

        RequireLength(trimmed, maxComment, "comment");

        Locked(workspaceId, changeId, change =>
        {
            if (change.IsLocked && actor.Level == GuestLevel.Reporter)
            {
                throw new RequestException("Comments on this change are locked.");
            }

            if (change.Comments.Count >= maxComments)
            {
                throw new RequestException("This change takes no more comments.");
            }

            Throttle(workspaceId, actor);
            change.Comments.Add(new StoredComment(Guid.NewGuid(), new StoredPerson(actor.Identity, actor.Name), trimmed, time.GetUtcNow()));
            return change;
        });

        Changed(workspaceId, changeId);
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
            RequireUnmerged(change);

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
            RequireUnmerged(change);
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

            if (actor.Visitor is not null)
            {
                Count($"edit:{actor.Address}", editsPerAddress);
            }

            prompt.Text = edited;
            prompt.Revision++;
            prompt.Recent.Add(restated);

            if (prompt.Recent.Count > maxRecent)
            {
                prompt.Recent.RemoveAt(0);
            }

            prompt.Contributors.Add(actor.Identity);
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.PreparedPromptEdited, WorkspaceId = workspaceId, ChangeId = changeId, PromptId = promptId, Revision = prompt.Revision, Splice = restated, EditId = editId, Editor = actor.Name, EditorTag = Present(new StoredPerson(actor.Identity, actor.Name)).Tag });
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
            RequireUnmerged(change);
            ChangeCollaborator someone = Collaborators(change).FirstOrDefault(entry => entry.Id == collaborator) ?? throw new RequestException("Only the reporter and guest key holders who commented can be given access.");
            StoredPrompt? prompt = promptId is { } wanted ? Prompt(change, wanted) : null;
            bool reported = change.Reporter.Identity == collaborator;

            if (someone.IsPublic)
            {
                if (prompt is not { IsFirst: true })
                {
                    throw new RequestException("Someone who came through public access cannot be given more.");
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
            RequireUnmerged(change);
            StoredPrompt prompt = Prompt(change, promptId);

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
            taken = new PreparedSend(change.SessionId, change.Title, prompt.Text.Trim(), [.. prompt.Contributors.Select(Credit).OfType<Contributor>().Distinct()]);
            return change;
        });

        Changed(workspaceId, changeId);
        return taken!;
    }

    /// <inheritdoc />
    public void Sent(Guid workspaceId, Guid changeId, Guid promptId, Guid sessionId) => Finish(workspaceId, changeId, change =>
    {
        change.SessionId = sessionId;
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
            change.Prompts.Clear();
        }

        Changed(side.ParentId, change.Id);
    }

    /// <inheritdoc />
    public void Forget(Guid workspaceId)
    {
        List<Guid> changes;
        List<Action> drops = [];

        lock (gate)
        {
            changes = boards.Remove(workspaceId, out StoredBoard? board) ? [.. board.Changes.Select(change => change.Id)] : [];
            unwritten.Remove(workspaceId);

            if (visitors.Remove(workspaceId, out List<(IPAddress? Address, Action Drop)>? connected))
            {
                drops.AddRange(connected.Select(entry => entry.Drop));
            }
        }

        foreach (Guid change in changes)
        {
            Delete(WorkFile(change));
        }

        if (folder.Length > 0)
        {
            Delete(BoardFile(workspaceId));
        }

        Drop(drops);
    }

    /// <inheritdoc />
    public bool IsPublic(Guid workspaceId)
    {
        lock (gate)
        {
            return boards.TryGetValue(workspaceId, out StoredBoard? board) && board.IsPublic;
        }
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
            changed = board.Changes.RemoveAll(change => change.SessionId is { } session && change.MergedAt is null && !existing.Contains(session)) > 0;

            // The session of a first prompt that is on its way is already the change's.
            if (starting.GetValueOrDefault(workspaceId) == 0)
            {
                HashSet<Guid> known = [.. board.Changes.Select(change => change.SessionId).OfType<Guid>()];

                foreach ((Guid id, StoredSideSession side) in sessions.Where(entry => !known.Contains(entry.Id)))
                {
                    board.Changes.Add(new StoredChange { Id = Guid.NewGuid(), Title = side.Title!, Reporter = Starter(workspaceId, id), CreatedAt = time.GetUtcNow(), SessionId = id });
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

        GuestKeyInfo? key = guests.List(workspaceId).FirstOrDefault(entry => entry.Email == guest.Email);
        return new($"k:{key?.Id ?? Guid.Empty:N}", guest.Name);
    }

    private StoredSideSession? Side(StoredChange change) => change is { SessionId: { } session, MergedAt: null } ? workspaces.GetSide(session) : null;

    private async Task<ChangeSummary> Summarize(StoredChange change, CancellationToken cancellation)
    {
        StoredSideSession? side = Side(change);
        ChangeStatus status = change.MergedAt is not null ? ChangeStatus.Done : side is null ? change.IsStarting ? ChangeStatus.Working : ChangeStatus.Open : await Status(change.SessionId!.Value, side, cancellation);

        lock (gate)
        {
            return new ChangeSummary { Id = change.Id, SessionId = side is null ? null : change.SessionId, Title = side?.Title ?? change.Title, Status = status, Reporter = Present(change.Reporter), CreatedAt = change.CreatedAt, Comments = change.Comments.Count, IsComplete = side?.IsComplete == true };
        }
    }

    private async Task<ChangeStatus> Status(Guid sessionId, StoredSideSession side, CancellationToken cancellation)
    {
        if (side.IsMerging)
        {
            return ChangeStatus.Merging;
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

        if (activity.Get(sessionId) != WorkspaceState.Ready || prompts.IsBusy(sessionId))
        {
            return ChangeStatus.Working;
        }

        if (next.IsStopped && (next.Error is not null || next.Items.Count > 0))
        {
            return ChangeStatus.Paused;
        }

        if (next.Items.Any(item => item.Kind != AgendaKind.Loop))
        {
            return ChangeStatus.Working;
        }

        return side.IsComplete ? ChangeStatus.Complete : ChangeStatus.Ready;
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
            .Where(message => !(message.IsWork || message.IsThought || message.IsCommit || message.IsNotice || message.IsPause || message.IsResume || message.IsAutoPause || message.IsAutoResume || message.IsResponse))
            .Select(message => new ChangeEntry { Role = message.Role, Text = PromptPart.Split(message.Text).Body.Trim(), Time = message.Time, Sender = message.Role == MessageRole.User ? Named(message.Sender) : null })
            .Where(entry => entry.Text.Length > 0)];

        if (withQueued)
        {
            work.AddRange((await savedInputs.List(sessionId, cancellation))
                .Where(input => input is { IsQueued: true, IsLoop: false })
                .Select(input => new ChangeEntry { Role = MessageRole.User, Text = PromptPart.Split(input.Text).Body.Trim(), Time = input.Time, Sender = Named(input.Sender?.Name), IsQueued = true, InputId = input.Id }));
        }

        return work;
    }

    // The owner sends without a name where git knows none.
    private string Named(string? sender) => string.IsNullOrWhiteSpace(sender) ? "Owner" : sender;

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
            return new ChangePerson { Name = person.Name, Tag = person.Identity[2..Math.Min(person.Identity.Length, 6)].ToLowerInvariant() };
        }

        return new ChangePerson { Name = KeyOf(person.Identity) is { } key ? guests.Get(key)?.Label ?? person.Name : person.Name, IsVerified = true };
    }

    private Guid? KeyOf(string identity) => identity.StartsWith("k:", StringComparison.Ordinal) && Guid.TryParseExact(identity[2..], "N", out Guid key) ? key : null;

    private Contributor? Credit(string identity)
    {
        if (identity == "owner")
        {
            return new Contributor();
        }

        return KeyOf(identity) is { } key && guests.Person(key) is { } person ? new Contributor { Guest = person } : null;
    }

    private bool CanEdit(StoredChange change, StoredPrompt prompt, BoardActor actor) => change.MergedAt is null && (actor.Level >= GuestLevel.Developer || Grants(change, prompt, actor.Identity));

    private bool Grants(StoredChange change, StoredPrompt prompt, string identity)
        => prompt.Editors.Contains(identity) || change.AllEditors.Contains(identity) || prompt.IsFirst && change.Reporter.Identity == identity && !change.IsReporterRevoked;

    // Those below Developer who have a say in this change: its reporter, and holders of guest keys who commented.
    private IReadOnlyList<ChangeCollaborator> Collaborators(StoredChange change)
    {
        List<ChangeCollaborator> found = [];

        foreach (StoredPerson person in change.Comments.Select(comment => comment.Author).Prepend(change.Reporter).DistinctBy(person => person.Identity))
        {
            bool reported = person.Identity == change.Reporter.Identity;
            bool isPublic = person.Identity.StartsWith("v:", StringComparison.Ordinal);

            if (isPublic ? !reported : KeyOf(person.Identity) is not { } key || guests.Get(key) is not { Level: GuestLevel.Reporter })
            {
                continue;
            }

            found.Add(new ChangeCollaborator
            {
                Id = person.Identity,
                Person = Present(person),
                HasAll = change.AllEditors.Contains(person.Identity),
                IsPublic = isPublic,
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

    private void Throttle(Guid workspaceId, BoardActor actor)
    {
        if (actor.Visitor is null)
        {
            return;
        }

        Count($"write:{actor.Address}", writesPerAddress);
        Count($"public:{workspaceId:N}", writesPerWorkspace);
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

        bool matters = heard.Kind is RemoteEventKind.StateChanged or RemoteEventKind.SavedInputsChanged or RemoteEventKind.AgendaChanged or RemoteEventKind.WorkingChanged
            || heard is { Kind: RemoteEventKind.MessageAdded, Message: { IsWork: false, IsThought: false } };

        if (matters && workspaces.GetSide(heard.WorkspaceId) is { Title: not null } side)
        {
            Guid? changeId;

            lock (gate)
            {
                changeId = boards.GetValueOrDefault(side.ParentId)?.Changes.FirstOrDefault(change => change.SessionId == heard.WorkspaceId)?.Id;
            }

            events.Publish(new RemoteEvent { Kind = RemoteEventKind.TrackerChanged, WorkspaceId = side.ParentId, ChangeId = changeId });
        }
    }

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
