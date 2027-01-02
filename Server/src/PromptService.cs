namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps a live AI session per workspace, gives it the prompts and publishes what is said in it. The conversation itself is stored by the AI service and read back through Live AI.
/// </summary>
internal interface IPromptService
{
    /// <summary>
    /// Supplies what ends every session when the server stops.
    /// </summary>
    /// <param name="cancellation">Ends every session when cancelled.</param>
    void Configure(CancellationToken cancellation);

    /// <summary>
    /// Gets the place of a workspace's work in the line for the local AI.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>The place, or <see langword="null" /> when its work does not wait.</returns>
    QueueStatus? Waiting(Guid id);

    /// <summary>
    /// Checks whether any prompt that was given to an AI that is still at work names something.
    /// </summary>
    /// <param name="name">What may be named.</param>
    /// <returns><see langword="true" /> if one does.</returns>
    bool Names(string name);

    /// <summary>
    /// Checks whether the AI is currently working in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if the AI is working.</returns>
    bool IsBusy(Guid id);

    /// <summary>
    /// Reads a chunk of a workspace's chat, which Auto Remote keeps itself: what was sent to the AI and what it wrote, nothing the AI service keeps for its own use. A workspace that has no chat yet takes over its conversation from the AI service's stored session once.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="before">The cursor of <see cref="ChatHistory.Older" /> to read before, or <see langword="null" /> for the newest messages.</param>
    /// <param name="limit">The most messages to read, or <see langword="null" /> for the default.</param>
    /// <param name="characters">The most characters of text to read (at least one message is always read), or <see langword="null" /> for the default.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The chunk in order and whether the AI is working.</returns>
    /// <exception cref="RequestException">No such workspace exists, or the cursor is not valid.</exception>
    Task<ChatHistory> History(Guid id, string? before, int? limit, int? characters, CancellationToken cancellation);

    /// <summary>
    /// Adds the note of an Auto Commit to the chat of a workspace and tells the clients of it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="message">The commit message.</param>
    void NoteCommit(Guid id, string message);

    /// <summary>
    /// Adds a note of the server about what it did by itself, such as that it stopped a loop, to the chat of a workspace and tells the clients of it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The note.</param>
    void NoteNotice(Guid id, string text);

    /// <summary>
    /// Tells which model the AI of a workspace runs.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="next"><see langword="true" /> for the model a message that chooses none would run on, <see langword="false" /> for the one the work under way runs on.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The model, or <see langword="null" /> when it cannot be told.</returns>
    Task<string?> Model(Guid id, bool next, CancellationToken cancellation);

    /// <summary>
    /// Adds the answer to a question asked with Speculate to the chat of a workspace and tells the clients of it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="question">What was asked.</param>
    /// <param name="text">The answer.</param>
    void NoteResponse(Guid id, string question, string text);

    /// <summary>
    /// Reads the last thing the AI of a workspace said, once everything said before is stored.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The text, or <see langword="null" /> when the AI said nothing.</returns>
    Task<string?> LastReply(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Adds the note of an automatic pause or resume to the chat of a workspace and tells the clients of it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="resumed">Whether it went on rather than paused.</param>
    /// <param name="text">What happened.</param>
    void NoteAuto(Guid id, bool resumed, string text);

    /// <summary>
    /// Adds the note that the user paused or resumed a workspace to the chat and tells the clients of it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="resumed">Whether it went on rather than paused.</param>
    /// <param name="text">What happened.</param>
    void NoteUser(Guid id, bool resumed, string text);

    /// <summary>
    /// Says that the next prompt of a workspace with the given text is the server's own doing, so the chat shows what <paramref name="shown" /> adds to it instead of the text as input of the user.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="shown">Called in place of showing the prompt, once it is on its way to the AI.</param>
    void ShowAs(Guid id, string text, Action shown);

    /// <summary>
    /// Takes back <see cref="ShowAs" /> for a prompt that is not sent after all.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    void Forget(Guid id, string text);

    /// <summary>
    /// Says that the next prompt of a workspace with the given text goes on with the work before it, such as a pause or a resume, so it runs with the model, version and effort that work was given rather than the workspace's.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    void KeepRun(Guid id, string text);

    /// <summary>
    /// Lists the saved prompts a workspace offers, which needs no AI session.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>Those of the environment the workspace has not turned off, then its own.</returns>
    /// <exception cref="RequestException">The workspace no longer exists.</exception>
    Task<IReadOnlyList<SavedPrompt>> OfferedPrompts(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads every saved prompt there is for a workspace: all of the environment's, those it turned off too, then its own.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The saved prompts.</returns>
    /// <exception cref="RequestException">The workspace is unknown.</exception>
    Task<IReadOnlyList<SavedPrompt>> KeptPrompts(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads how the AI of a workspace is run, as its session stores it, making the session when the workspace has none yet.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="RequestException">No such workspace exists, or the AI could not be set up.</exception>
    Task<WorkspaceSettings> GetSettings(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Changes how the AI of a workspace is run, from its next prompt on; the session stores the change. The provider cannot be changed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="settings">The new settings; the provider and the descriptors in them are ignored.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The settings as they now are.</returns>
    /// <exception cref="RequestException">No such workspace exists, or a setting is not allowed.</exception>
    Task<WorkspaceSettings> SetSettings(Guid id, WorkspaceSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Sends a prompt to the AI in a workspace. A prompt sent while the AI is working joins the work, or is worked on right after it when the AI did not take it in any more; the workspace stays working until all of them are done. The model, version and effort a prompt chooses are for the work it starts alone. The prompt and the replies, and the state of the work, are published as events.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="cancellation">Cancels the send.</param>
    /// <exception cref="RequestException">The workspace is unknown, the prompt is empty, or the AI could not take it.</exception>
    Task Prompt(Guid id, string text, CancellationToken cancellation);

    /// <summary>
    /// Sends a prompt to the AI in a workspace like <see cref="Prompt(Guid, string, CancellationToken)" />, but only when the AI is not working at that moment, so the prompt never joins work it did not start.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="onlyWhenIdle">Whether to refuse the prompt while the AI is working.</param>
    /// <param name="cancellation">Cancels the send.</param>
    /// <exception cref="RequestException">The workspace is unknown, the prompt is empty, the AI could not take it, or the AI is working and <paramref name="onlyWhenIdle" /> is set.</exception>
    Task Prompt(Guid id, string text, bool onlyWhenIdle, CancellationToken cancellation);

    /// <summary>
    /// Sends a prompt only when the AI is not working, like <see cref="Prompt(Guid, string, bool, CancellationToken)" />, and says when the prompt has the workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="taken">Called once the workspace is the prompt's, before its work can end. The send can still fail after it.</param>
    /// <param name="cancellation">Cancels the send.</param>
    /// <exception cref="RequestException">The workspace is unknown, the prompt is empty, the AI could not take it, or the AI is working.</exception>
    Task PromptWhenIdle(Guid id, string text, Action taken, CancellationToken cancellation);

    /// <summary>
    /// Asks the AI of a workspace a question in a fork of its conversation, which is thrown away afterwards, so neither the conversation nor the state of the AI changes and it may be asked while the AI works.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The question.</param>
    /// <param name="cancellation">Cancels the question.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="RequestException">The workspace is unknown, the question is empty, or the AI could not answer.</exception>
    Task<string> Ask(Guid id, string text, CancellationToken cancellation);

    /// <summary>
    /// Gives a file that is kept for a workspace to its AI: the AI of an isolated workspace gets a copy inside it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The path of the file as it is kept.</param>
    /// <param name="cancellation">Cancels the copy.</param>
    /// <returns>The path its AI reads it by.</returns>
    Task<string> Place(Guid id, string path, CancellationToken cancellation);

    /// <summary>
    /// Checks whether the AI of a workspace is at work on a message that names something.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">What may be named.</param>
    /// <returns><see langword="true" /> if a message sent since it started working does.</returns>
    bool Holds(Guid id, string name);

    /// <summary>
    /// Stores a file the user attached to a prompt, so the AI can read it by its path.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The file name; any folders in it are dropped.</param>
    /// <param name="data">The file content, base64 encoded.</param>
    /// <param name="cancellation">Cancels the store.</param>
    /// <returns>The path of the stored file on the server.</returns>
    /// <exception cref="RequestException">The workspace is unknown, the data is not base64 or it is empty or larger than the limit.</exception>
    Task<string> Attach(Guid id, string name, string data, CancellationToken cancellation);

    /// <summary>
    /// Closes the open AI session of a workspace that is not working, so that the next work opens it anew, such as after the workspace moved.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>A task that completes once the session is closed.</returns>
    Task Reopen(Guid id);

    /// <summary>
    /// Stops a workspace's AI at once, whatever it is doing, and forgets the prompts that wait to be taken into the work; the conversation stays, so the next prompt carries on from what the AI had done. Does nothing when the AI is not working.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>A task that completes once the AI no longer counts as working.</returns>
    Task Interrupt(Guid id);

    /// <summary>
    /// Makes an AI session for another folder that knows what a workspace's AI knew after the last work that finished, without waiting for work that is running. A workspace whose AI has had no conversation gives a session without one.
    /// </summary>
    /// <param name="id">The workspace whose AI to branch from.</param>
    /// <param name="folder">The existing folder the new session works in.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The identifier of the new session, which is stored and not open, with none of the server's tools.</returns>
    /// <exception cref="RequestException">The conversation could not be branched.</exception>
    Task<string> Fork(Guid id, string folder, CancellationToken cancellation);

    /// <summary>
    /// Lets the AI of a workspace read folders outside it without changing them, from now until <see cref="Unshare" />, also in work that is running and when its session is opened again.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="key">What the folders are shared for, which they are taken back by.</param>
    /// <param name="folders">The folders.</param>
    void Share(Guid id, string key, IReadOnlyList<string> folders);

    /// <summary>
    /// Ends the access <see cref="Share" /> gave.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="key">What they were shared for.</param>
    void Unshare(Guid id, string key);

    /// <summary>
    /// Takes back a prompt that is not on its way to the AI yet.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="text">The prompt.</param>
    void Withdraw(Guid id, string text);

    /// <summary>
    /// Ends every workspace's AI work and closes every session, including the commands the AI started, as the server stopping needs. Waits a few seconds for the work to end and for each session to finish closing, which is when it saves its configuration, so what was changed in the settings since the last prompt is not lost.
    /// </summary>
    /// <returns>A task that completes once the sessions are closed.</returns>
    Task Close();

    /// <summary>
    /// Closes a workspace's session and deletes its conversations, as a deleted workspace needs.
    /// </summary>
    /// <param name="workspace">The workspace being deleted.</param>
    /// <returns>A task that completes once they are gone.</returns>
    Task Forget(WorkspaceInfo workspace);

    /// <summary>
    /// Deletes an AI conversation that no workspace got, such as a fork made for one that is gone.
    /// </summary>
    /// <param name="sessionId">The identifier of the session.</param>
    /// <returns>A task that completes once it is deleted, or could not be.</returns>
    Task Discard(string sessionId);
}

/// <inheritdoc />
internal sealed class PromptService(IWorkspaceManager workspaces, IWorkspaceStore store, IPrompterHost host, IEventHub events, IWorkspaceActivity activity, IWorkspaceSnapshots snapshots, IUsageService? usage = null, Func<ISessionTools?>? tools = null, IShellCommandLog? commands = null, Func<IWorkCompletion?>? completion = null, IIsolation? isolation = null, ISessionRecords? records = null, IAgentCommits? agents = null) : IPromptService
{
    private readonly ConcurrentDictionary<Guid, Live> lives = new();

    private readonly ConcurrentDictionary<(Guid, string), Action> replaced = new();

    private readonly ConcurrentDictionary<(Guid, string), byte> continuing = new();

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, IReadOnlyList<string>>> shares = new();

    private readonly int defaultChunk = 50;

    private readonly int maxChunk = 200;

    private readonly int defaultCharacters = 20_000;

    private readonly int maxCharacters = 400_000;

    private readonly int maxAttachment = 20 * 1024 * 1024;

    private readonly string attachmentsShare = "attachments";

    private readonly int workLimit = 2000;

    private readonly int thoughtLimit = 20_000;

    private readonly IToolDescriber describer = new ToolDescriber();

    private IDisposable? subscription;

    private readonly TimeSpan idleTimeout = TimeSpan.FromMinutes(5);

    private readonly string silentEnd = "The AI finished without writing a reply or using a tool. A model can do this when it runs out of output tokens while it reasons, or when it answers with nothing.";

    private readonly TimeSpan stopWait = TimeSpan.FromSeconds(15);

    private readonly TimeSpan shutdownWait = TimeSpan.FromSeconds(10);

    private readonly string[] images = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    private readonly string attachedPrefix = "Attached file: ";

    private readonly string attachmentFolder = ".auto-remote-attachments";

    private CancellationToken stopping;

    /// <summary>
    /// Gets how long the pieces of a message the AI is writing are gathered before they are sent to the clients as one, so that a client lays out its text far less often than the AI writes.
    /// </summary>
    internal TimeSpan StreamInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <inheritdoc />
    public void Configure(CancellationToken cancellation)
    {
        this.stopping = cancellation;
        subscription?.Dispose();
        subscription = events.Subscribe(Follow);
    }

    /// <inheritdoc />
    public async Task Close()
    {
        List<Task> closing = [];

        foreach (Live live in lives.Values)
        {
            if (Detach(live) is { } session)
            {
                closing.Add(session.DisposeAsync().AsTask().ContinueWith(static _ => { }, TaskScheduler.Default));
            }
        }

        await Task.WhenAny(Task.WhenAll(closing), Task.Delay(shutdownWait));

        // What the closed sessions last said is on its way to the chat files.
        List<Task> writing = [];

        foreach (Live live in lives.Values)
        {
            lock (live.Sync)
            {
                writing.Add(live.Writing);
            }
        }

        await Task.WhenAny(Task.WhenAll(writing), Task.Delay(shutdownWait));
    }

    /// <inheritdoc />
    public bool IsBusy(Guid id) => lives.TryGetValue(id, out Live? live) && live.Working;

    /// <inheritdoc />
    public QueueStatus? Waiting(Guid id) => lives.TryGetValue(id, out Live? live) && live.Ahead is { } ahead ? new QueueStatus { Position = ahead + 1 } : null;

    /// <inheritdoc />
    public bool Names(string name) => lives.Keys.Any(id => Holds(id, name));

    /// <inheritdoc />
    public async Task<ChatHistory> History(Guid id, string? before, int? limit, int? characters, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        int? cursor = Decode(before);
        Live live = lives.GetOrAdd(id, _ => new Live());
        // A chat that is stored is read beside whatever holds the workspace, such as the AI starting, which can take long.
        IReadOnlyList<ChatMessage>? stored = await Stored(id, live, cancellation);

        if (stored is null)
        {
            await live.Gate.WaitAsync(cancellation);

            try
            {
                stored = await Stored(id, live, cancellation);

                if (stored is null)
                {
                    // The AI of a side session knows what main's knew before it was made, which is not part of its chat.
                    if (workspace.Side is not null || live.Session is null && workspace.SessionId is null)
                    {
                        return new ChatHistory { Messages = [], Working = live.Working, ShowWork = workspace.ShowWork, IsPlanning = workspace.IsPlanning };
                    }

                    IPromptSession session = await Session(id, workspace, live, cancellation);
                    List<ChatMessage> imported = await Import(session, cancellation);
                    stored = [.. imported, .. await store.LoadMessages(id, cancellation) ?? []];
                    await store.SaveMessages(id, stored, cancellation);
                }
            }
            finally
            {
                live.Gate.Release();
            }
        }

        IReadOnlyList<ChatMessage> shown = workspace.ShowWork ? stored : [.. stored.Where(message => !message.IsWork)];
        int end = cursor is { } point ? Math.Min(point, shown.Count) : shown.Count;
        int most = Math.Clamp(limit ?? defaultChunk, 1, maxChunk);
        int budget = Math.Clamp(characters ?? defaultCharacters, 1, maxCharacters);
        int start = end;
        int weight = 0;

        while (start > 0 && end - start < most && (start == end || weight + shown[start - 1].Text.Length <= budget))
        {
            weight += shown[start - 1].Text.Length;
            start--;
        }

        return new ChatHistory { Messages = [.. shown.Skip(start).Take(end - start)], Older = start > 0 ? start.ToString(CultureInfo.InvariantCulture) : null, Working = live.Working, ShowWork = workspace.ShowWork, IsPlanning = workspace.IsPlanning };
    }

    /// <inheritdoc />
    public void NoteCommit(Guid id, string message) => Say(id, lives.GetOrAdd(id, _ => new Live()), new ChatMessage { Role = MessageRole.Assistant, Text = message, Time = DateTimeOffset.UtcNow, IsCommit = true });

    /// <inheritdoc />
    public async Task<string?> Model(Guid id, bool next, CancellationToken cancellation)
    {
        try
        {
            WorkspaceInfo workspace = await workspaces.Get(id, cancellation);

            Live live = lives.GetOrAdd(id, _ => new Live());

            if (live.Session is { } running)
            {
                return next ? running.Configuration.Model.Name : live.Run?.Model ?? running.Model?.ModelId ?? running.Configuration.Model.Name;
            }

            await live.Gate.WaitAsync(cancellation);

            try
            {
                return (await Session(id, workspace, live, cancellation)).Configuration.Model.Name;
            }
            finally
            {
                live.Gate.Release();
            }
        }
        catch (Exception exception) when (exception is RequestException or PromptException or IOException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void NoteNotice(Guid id, string text) => Say(id, lives.GetOrAdd(id, _ => new Live()), new ChatMessage { Role = MessageRole.Assistant, Text = text, Time = DateTimeOffset.UtcNow, IsNotice = true });

    /// <inheritdoc />
    public void NoteResponse(Guid id, string question, string text) => Say(id, lives.GetOrAdd(id, _ => new Live()), new ChatMessage { Role = MessageRole.Assistant, Text = text, Time = DateTimeOffset.UtcNow, IsResponse = true, Question = question });

    /// <inheritdoc />
    public async Task<string?> LastReply(Guid id, CancellationToken cancellation)
        => (await Stored(id, lives.GetOrAdd(id, _ => new Live()), cancellation))?.LastOrDefault(message => message is { Role: MessageRole.Assistant, IsWork: false, IsCommit: false, IsNotice: false, IsResponse: false })?.Text;

    /// <inheritdoc />
    public void NoteAuto(Guid id, bool resumed, string text) => Say(id, lives.GetOrAdd(id, _ => new Live()), new ChatMessage { Role = MessageRole.Assistant, Text = text, Time = DateTimeOffset.UtcNow, IsNotice = true, IsAutoPause = !resumed, IsAutoResume = resumed });

    /// <inheritdoc />
    public void NoteUser(Guid id, bool resumed, string text) => Say(id, lives.GetOrAdd(id, _ => new Live()), new ChatMessage { Role = MessageRole.Assistant, Text = text, Time = DateTimeOffset.UtcNow, IsNotice = true, IsPause = !resumed, IsResume = resumed });

    /// <inheritdoc />
    public void ShowAs(Guid id, string text, Action shown) => replaced[(id, text)] = shown;

    /// <inheritdoc />
    public void Forget(Guid id, string text)
    {
        replaced.TryRemove((id, text), out _);
        continuing.TryRemove((id, text), out _);
    }

    /// <inheritdoc />
    public void KeepRun(Guid id, string text) => continuing[(id, text)] = 0;

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedPrompt>> OfferedPrompts(Guid id, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        return [.. host.Get().SavedPrompts.Where(prompt => !workspace.DisabledPrompts.Contains(prompt.Id)), .. workspace.SavedPrompts];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedPrompt>> KeptPrompts(Guid id, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        return [.. host.Get().SavedPrompts, .. workspace.SavedPrompts];
    }

    /// <inheritdoc />
    public Task Prompt(Guid id, string text, CancellationToken cancellation) => Prompt(id, text, false, cancellation);

    /// <inheritdoc />
    public Task Prompt(Guid id, string text, bool onlyWhenIdle, CancellationToken cancellation) => Deliver(id, text, onlyWhenIdle, null, cancellation);

    /// <inheritdoc />
    public Task PromptWhenIdle(Guid id, string text, Action taken, CancellationToken cancellation) => Deliver(id, text, true, taken, cancellation);

    private async Task Deliver(Guid id, string text, bool onlyWhenIdle, Action? taken, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new RequestException("The prompt is empty.");
        }

        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        Live live = lives.GetOrAdd(id, _ => new Live());
        await live.Gate.WaitAsync(cancellation);
        bool took = false;

        try
        {
            live.ShowWork = workspace.ShowWork;
            bool started = !live.Working;

            if (!started && onlyWhenIdle)
            {
                throw new RequestException("The AI is working.");
            }

            if (started && onlyWhenIdle && activity.Get(id) != WorkspaceState.Ready)
            {
                throw new RequestException(activity.Describe(id));
            }

            if (started && completion?.Invoke()?.IsCommitting(id) == true)
            {
                throw new RequestException("The changes of the workspace are being committed. Send it once that is done, or queue it.");
            }

            bool ready = activity.Get(id) == WorkspaceState.Ready;

            if (started && !activity.TryEnter(id, WorkspaceState.Working))
            {
                throw new RequestException(activity.Describe(id));
            }

            took = started && ready;

            // Looked at with the workspace taken, so a session being integrated or removed gets no prompt from anywhere in the server.
            if (workspaces.GetSide(id) is { State: not SideSessionState.Ready })
            {
                throw new RequestException("The side session is not ready.");
            }

            taken?.Invoke();

            if (started && activity.Get(id) == WorkspaceState.Working)
            {
                await snapshots.Capture(workspace, cancellation);
            }

            if (activity.Get(id) is WorkspaceState.Stopping or WorkspaceState.Canceling)
            {
                throw new RequestException(activity.Describe(id)) { IsHalted = true };
            }

            if (started && agents is not null)
            {
                await agents.Write(workspace, cancellation);
            }

            IPromptSession session = await Session(id, workspace, live, cancellation);

            if (tools?.Invoke() is { } offered)
            {
                await offered.Offer(workspace, session, cancellation);
            }

            events.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkspacesChanged, WorkspaceId = Guid.Empty });
            PromptSendOptions options = await Options(text, workspace, cancellation);

            if (onlyWhenIdle && (live.Working || session.State != PromptSessionState.Waiting))
            {
                throw new RequestException("The AI is working.");
            }

            // It may have been taken back while the session was being opened.
            lock (live.Sync)
            {
                if (live.Withdrawn.Contains(text))
                {
                    throw new RequestException("The prompt was withdrawn.");
                }
            }

            bool own = replaced.TryRemove((id, text), out Action? shown);

            if (own)
            {
                shown!();
            }
            else
            {
                Say(id, live, new ChatMessage { Role = MessageRole.User, Text = text, Time = DateTimeOffset.UtcNow });
            }

            // The files it names are used now, so they go as soon as no work needs them.
            store.StampAttachments(id, text.AttachedNames, DateTime.UnixEpoch);

            // New work is told what it has to know, which the chat does not show; a message that joins work is told nothing.
            string sent = started && completion?.Invoke()?.Brief(id, text) is { } brief ? $"{text}\n\n{brief}" : text;

            bool continues = continuing.TryRemove((id, text), out _);
            RunChoice? run = null;

            if (started)
            {
                run = RunChoice.Of(text).For(workspace.Service);

                if (continues && run == RunChoice.Default)
                {
                    run = workspaces.GetLastRun(id) ?? run;
                }
                else
                {
                    await workspaces.SetLastRun(id, run == RunChoice.Default ? null : run, cancellation);
                }

                options = Chosen(options, run, session.Configuration);
            }

            lock (live.Sync)
            {
                if (onlyWhenIdle && (live.Working || session.State != PromptSessionState.Waiting))
                {
                    throw new RequestException("The AI is working.");
                }

                if (!live.Working)
                {
                    live.Asked = text;
                    live.Run = run;
                }

                live.Sending++;
                live.Given.Add(text);
                SetWorking(id, live, true);
            }

            if (!started && !own)
            {
                completion?.Invoke()?.Joined(id, text);
            }

            RequestException? refused = null;

            try
            {
                await Give(session, sent, options, cancellation);
            }
            catch (Exception exception) when (exception is PromptException or ArgumentException or IOException)
            {
                refused = exception.Reported();
            }
            finally
            {
                lock (live.Sync)
                {
                    live.Sending--;

                    if (refused is not null && session.State == PromptSessionState.Waiting)
                    {
                        (live.Failed, live.Error, live.Kind) = (true, refused.Message, refused.Kind);
                    }
                }

                await Settle(id, live, session);
            }

            if (refused is not null)
            {
                throw refused;
            }
        }
        catch (Exception) when (!live.Working)
        {
            if (took)
            {
                completion?.Invoke()?.Abort(id);
            }

            if (activity.Get(id) == WorkspaceState.Working)
            {
                snapshots.Discard(id);
            }

            activity.Leave(id, WorkspaceState.Working);
            throw;
        }
        finally
        {
            live.Gate.Release();
        }
    }

    // Work that is under way keeps its model, also when it only began in the meantime, such as with a background task that ended.
    private async Task Give(IPromptSession session, string text, PromptSendOptions options, CancellationToken cancellation)
    {
        try
        {
            await session.Send(text, options, cancellation);
        }
        catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.WrongState && (options.Model ?? (object?)options.Effort) is not null)
        {
            await session.Send(text, options with { Model = null, Effort = null }, cancellation);
        }
    }

    // A model chosen without a version runs its latest, not the version the workspace stays on for its own model.
    private PromptSendOptions Chosen(PromptSendOptions options, RunChoice run, IPromptSessionConfiguration configuration)
        => options with { Model = run.Target ?? (run.Version is { } version && configuration.Model.Name is { } model ? PromptModelTarget.Named(model, version) : null), Effort = run.EffortTarget };

    // Ends the work once everything it reported was taken in. Most work ends later, with an event.
    private async Task Settle(Guid id, Live live, IPromptSession session)
    {
        if (session.State == PromptSessionState.Waiting)
        {
            await session.Delivered(CancellationToken.None);

            lock (live.Sync)
            {
                Reconcile(id, live, session);
            }
        }
    }

    /// <inheritdoc />
    public async Task<string> Ask(Guid id, string text, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new RequestException("The question is empty.");
        }

        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        Live live = lives.GetOrAdd(id, _ => new Live());
        await live.Gate.WaitAsync(cancellation);
        IPromptSession session;

        try
        {
            session = await Session(id, workspace, live, cancellation);
        }
        finally
        {
            live.Gate.Release();
        }

        try
        {
            return await session.Request(text, new PromptRequestOptions { Mode = PromptRequestMode.Fork }, cancellation);
        }
        catch (PromptException exception)
        {
            cancellation.ThrowIfCancellationRequested();
            throw exception.Reported();
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceSettings> GetSettings(Guid id, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        Live live = lives.GetOrAdd(id, _ => new Live());
        await live.Gate.WaitAsync(cancellation);

        try
        {
            return Describe(workspace, await Session(id, workspace, live, cancellation));
        }
        finally
        {
            live.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceSettings> SetSettings(Guid id, WorkspaceSettings settings, CancellationToken cancellation)
    {
        if (new RunChoice { Model = settings.Model, Version = settings.ModelVersion, Effort = settings.Effort }.Problem is { } wrong)
        {
            throw new RequestException(wrong);
        }

        if (settings.StatusMinutes is < 1 or > 1440)
        {
            throw new RequestException("The status interval must be from 1 to 1440 minutes.");
        }

        // Checked before anything is changed.
        IReadOnlyList<SavedPrompt> ownPrompts = (settings.SavedPrompts ?? []).Checked();

        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        Live live = lives.GetOrAdd(id, _ => new Live());
        await live.Gate.WaitAsync(cancellation);

        try
        {
            IPromptSession session = await Session(id, workspace, live, cancellation);

            bool shell = workspace.IsIsolated || !settings.IsSandboxed;
            // Settings without a model or an effort, as an earlier client sends them, leave those as they are.
            RunChoice run = new() { Model = settings.Model, Version = settings.ModelVersion, Effort = settings.Effort };

            try
            {
                session.Apply(new() { Model = run.Target, Effort = run.EffortTarget, IsShellAllowed = shell, IsSystemAccessAllowed = !settings.IsSandboxed && !workspace.IsIsolated, IsWebAllowed = settings.IsWebAllowed, IsImageGenerationAllowed = settings.IsImageGenerationAllowed, IsImageEditingAllowed = settings.IsImageEditingAllowed, Instructions = settings.Instructions?.Trim() ?? string.Empty, StatusInterval = Interval(settings.StatusMinutes) });
            }
            catch (Exception exception) when (exception is PromptException or ArgumentException)
            {
                throw exception.Reported();
            }

            await workspaces.SetLastRun(id, null, cancellation);

            // Only what the environment has can be turned off; what it no longer has is forgotten.
            List<Guid> disabled = [.. host.Get().SavedPrompts.Select(prompt => prompt.Id).Where((settings.DisabledPrompts ?? []).Contains)];
            WorkspaceInfo overridden = await workspaces.SetOverrides(id, ownPrompts, disabled, settings.StatusMinutes, cancellation);

            if (workspace.Side is null && (settings.SessionFiles != overridden.SessionFiles || settings.SessionSetupScript != overridden.SessionSetupScript))
            {
                overridden = await workspaces.SetSessionSetup(id, settings.SessionFiles, settings.SessionSetupScript, cancellation);
            }

            // An isolated workspace has no sandbox: its machine is what holds the AI.
            if (!overridden.IsIsolated && overridden.IsSandboxed != settings.IsSandboxed)
            {
                overridden = await workspaces.SetSandbox(id, settings.IsSandboxed, cancellation);
            }

            if (tools?.Invoke() is { } offered)
            {
                await offered.Offer(overridden, session, cancellation);
            }

            return Describe(overridden, session);
        }
        finally
        {
            live.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<string> Fork(Guid id, string folder, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        Live live = lives.GetOrAdd(id, _ => new Live());
        await live.Gate.WaitAsync(cancellation);

        try
        {
            if (live.Session is null && workspace.SessionId is null)
            {
                return workspace.Account is { } account ? await host.CreateSession(folder, workspace.Service, null, account, cancellation) : await host.CreateSession(folder, workspace.Service, null, cancellation);
            }

            IPromptSession session = await Session(id, workspace, live, cancellation);
            // Closed at once: what is only in memory, such as the tools that act for the main workspace, stays behind.
            await using IPromptSession fork = await session.Fork(new PromptForkOptions { WorkspacePath = folder, TempFolder = isolation?.TempFolder(folder), SkipRunning = true }, cancellation);
            return fork.Id;
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw new RequestException($"The AI conversation could not be copied: {exception.Message}");
        }
        finally
        {
            live.Gate.Release();
        }
    }

    /// <inheritdoc />
    public void Share(Guid id, string key, IReadOnlyList<string> folders)
    {
        shares.GetOrAdd(id, _ => new ConcurrentDictionary<string, IReadOnlyList<string>>())[key] = folders;

        if (lives.TryGetValue(id, out Live? live))
        {
            Grant(id, live);
        }
    }

    /// <inheritdoc />
    public void Unshare(Guid id, string key)
    {
        if (shares.TryGetValue(id, out ConcurrentDictionary<string, IReadOnlyList<string>>? shared))
        {
            shared.TryRemove(key, out _);
        }

        if (lives.TryGetValue(id, out Live? live))
        {
            Grant(id, live);
        }
    }

    /// <inheritdoc />
    public void Withdraw(Guid id, string text)
    {
        if (!lives.TryGetValue(id, out Live? live))
        {
            return;
        }

        lock (live.Sync)
        {
            live.Withdrawn.Add(text);
        }
    }

    /// <inheritdoc />
    public async Task<string> Place(Guid id, string path, CancellationToken cancellation)
        => (await workspaces.Get(id, cancellation)).IsIsolated ? await IntoMachine(id, path, cancellation) : path;

    /// <inheritdoc />
    public bool Holds(Guid id, string name)
    {
        if (!lives.TryGetValue(id, out Live? live))
        {
            return false;
        }

        lock (live.Sync)
        {
            return live.Given.Any(text => text.Contains(name, StringComparison.Ordinal));
        }
    }

    /// <inheritdoc />
    public async Task<string> Attach(Guid id, string name, string data, CancellationToken cancellation)
    {
        await workspaces.Get(id, cancellation);
        byte[] bytes = new byte[data.Length / 4 * 3 + 3];

        if (!Convert.TryFromBase64String(data, bytes, out int length) || length == 0)
        {
            throw new RequestException("The attachment is empty or not valid base64.");
        }

        if (length > maxAttachment)
        {
            throw new RequestException($"The attachment is larger than {maxAttachment / 1024 / 1024} MB.");
        }

        string path = await store.SaveAttachment(id, name, bytes.AsMemory(0, length), cancellation);

        if ((await workspaces.Get(id, cancellation)).IsIsolated)
        {
            path = await IntoMachine(id, path, cancellation);
        }

        // The first attachment may be sent into work that is already running.
        if (lives.TryGetValue(id, out Live? live))
        {
            Grant(id, live);
        }

        return path;
    }

    /// <inheritdoc />
    public async Task Reopen(Guid id)
    {
        if (!lives.TryGetValue(id, out Live? live))
        {
            return;
        }

        await live.Gate.WaitAsync(stopping);

        try
        {
            if (!live.Working && Detach(live) is { } session)
            {
                await session.DisposeAsync();
            }
        }
        finally
        {
            live.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task Interrupt(Guid id)
    {
        if (!lives.TryGetValue(id, out Live? live))
        {
            return;
        }

        await live.Gate.WaitAsync(CancellationToken.None);

        try
        {
            lock (live.Sync)
            {
                live.Stopped = true;
            }

            if (live.Session is { } session && live.Working)
            {
                try
                {
                    await session.Stop(stopWait, CancellationToken.None);
                    await session.Delivered(CancellationToken.None);
                }
                catch (PromptException)
                {
                }
            }

            lock (live.Sync)
            {
                SetWorking(id, live, false);
            }
        }
        finally
        {
            live.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task Forget(WorkspaceInfo workspace)
    {
        await Interrupt(workspace.Id);

        if (lives.TryRemove(workspace.Id, out Live? live) && Detach(live) is { } session)
        {
            await session.DisposeAsync();
        }

        await (records ?? new SessionRecords(host, workspaces)).Forget(workspace, CancellationToken.None);
    }

    // A session an earlier release made was told a capability and an effort: it keeps running what they stood for.
    private void Name(IPromptSessionConfiguration configuration, AiService service)
    {
        if (configuration.Model.Name is not null)
        {
            return;
        }

        AiEnvironment environment = host.Get();
        CapabilityNames? slots = environment.LegacyLocalModels;
        PromptCapability capability = configuration.Model.Capability;
        string? slot = capability switch
        {
            PromptCapability.Fast => slots?.Fast,
            PromptCapability.Strong => slots?.Strong,
            PromptCapability.Max => slots?.Max,
            _ => slots?.Balanced
        };
        string? model = service == AiService.Local
            ? string.IsNullOrWhiteSpace(slot) ? environment.NewWorkspaces.LocalRun.Model : slot.Trim()
            : service.ModelOf(capability.ToString());
        configuration.Run(new() { Model = model, Effort = configuration.Effort.Level ?? $"{configuration.Effort.Effort}".ToLowerInvariant() });
    }

    private IPromptSession? Detach(Live live)
    {
        lock (live.Sync)
        {
            IPromptSession? session = live.Session;
            live.Session = null;
            live.Watch?.Dispose();
            live.Watch = null;
            return session;
        }
    }

    // The sandbox is the one switch for what reaches beyond the workspace: the shell, which can reach anything, and files outside it. An isolated workspace has no files outside it and a shell that stays in its machine, so it always has one.
    private void Confine(IPromptSession session, WorkspaceInfo workspace)
    {
        bool shell = workspace.IsIsolated || !workspace.IsSandboxed;
        bool systemAccess = !workspace.IsSandboxed && !workspace.IsIsolated;

        if (session.Configuration.IsShellAllowed != shell || session.Configuration.IsSystemAccessAllowed != systemAccess)
        {
            session.Apply(new() { IsShellAllowed = shell, IsSystemAccessAllowed = systemAccess });
        }
    }

    private TimeSpan Interval(int? statusMinutes) => TimeSpan.FromMinutes(statusMinutes ?? host.Get().StatusMinutes);

    private WorkspaceSettings Describe(WorkspaceInfo workspace, IPromptSession session)
    {
        AiEnvironment environment = host.Get();
        RunChoice run = session.Configuration.Choice;
        return new()
        {
            Service = workspace.Service,
            Model = run.Model,
            ModelVersion = run.Version,
            Effort = run.Effort,
            IsSandboxed = workspace.IsSandboxed,
            IsTracked = workspace.IsTracked,
            CommitName = workspace.CommitName,
            CommitEmail = workspace.CommitEmail,
            GlobalCommitName = host.Get().CommitName,
            GlobalCommitEmail = host.Get().CommitEmail,
            IsWebAllowed = session.Configuration.IsWebAllowed,
            IsImageGenerationAllowed = session.Configuration.IsImageGenerationAllowed,
            IsImageEditingAllowed = session.Configuration.IsImageEditingAllowed,
            Instructions = session.Configuration.Instructions,
            StatusMinutes = workspace.StatusMinutes,
            GlobalStatusMinutes = environment.StatusMinutes,
            SavedPrompts = workspace.SavedPrompts,
            // One that was turned off and then deleted from the environment is left out, as it is when the settings are saved.
            DisabledPrompts = [.. environment.SavedPrompts.Select(prompt => prompt.Id).Where(workspace.DisabledPrompts.Contains)],
            SessionFiles = workspace.SessionFiles,
            SessionSetupScript = workspace.SessionSetupScript,
            GlobalSavedPrompts = environment.SavedPrompts,
            Descriptors = Running(workspace.Service, session.Model)
        };
    }

    // What the last prompt ran on, as the settings of a workspace show it.
    private IReadOnlyDictionary<string, string> Running(AiService service, PromptRunning? model)
    {
        Dictionary<string, string> running = new() { ["Provider"] = service.Label() };

        if (model is not null)
        {
            running["Model"] = model.ModelName;

            if (model.Effort is { } effort)
            {
                running["Effort"] = effort.EffortName();
            }
        }

        return running;
    }

    // The AI of an isolated workspace may only be handed files that are in the workspace, or a prompt could name any file of the host.
    private bool IsAttached(string path, WorkspaceInfo workspace) => Path.GetFullPath(path).StartsWith(Path.Combine(workspace.Folder, attachmentFolder) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    // An attachment is copied into the workspace, since the machine cannot see the server's own folders; git is told to leave it alone.
    private async Task<string> IntoMachine(Guid id, string path, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);

        if (isolation is not null)
        {
            await isolation.Use(workspace.Side?.ParentId ?? id, cancellation);
        }

        string folder = Path.Combine(workspace.Folder, attachmentFolder);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, ".gitignore"), "*\n", cancellation);
        string copy = Path.Combine(folder, Path.GetFileName(path));
        await File.WriteAllBytesAsync(copy, await File.ReadAllBytesAsync(path, cancellation), cancellation);
        return copy;
    }

    private async Task<PromptSendOptions> Options(string text, WorkspaceInfo workspace, CancellationToken cancellation)
    {
        List<PromptAttachment> attachments = [];

        foreach (string line in PromptPart.Split(text).Files.Split('\n').Reverse().Where(line => line.StartsWith(attachedPrefix, StringComparison.Ordinal)))
        {
            string path = line[attachedPrefix.Length..].Trim();

            if (images.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && File.Exists(path) && (!workspace.IsIsolated || IsAttached(path, workspace)))
            {
                try
                {
                    attachments.Add(await PromptAttachment.FromFile(path, cancellation));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        return new PromptSendOptions { Attachments = attachments };
    }

    private async Task<IPromptSession> Session(Guid id, WorkspaceInfo workspace, Live live, CancellationToken cancellation)
    {
        if (workspace.IsIsolated && isolation is not null)
        {
            await isolation.Use(workspace.Side?.ParentId ?? id, cancellation);
        }

        // What the environment says applies to a session once it is opened again, which waits until it has no work.
        if (live.Session is { State: PromptSessionState.Waiting } open && !live.Working && !ReferenceEquals(live.Environment, host.For(workspace.Folder).Environment))
        {
            Detach(live);
            await open.DisposeAsync();
        }

        IPromptSession session = live.Session ??= await Open(id, workspace, live, cancellation);
        string instructions = host.Instructions(await SideNote(workspace, cancellation));
        TimeSpan interval = Interval(workspace.StatusMinutes);

        if (session.Transient.ApplicationInstructions != instructions || session.Configuration.StatusInterval != interval)
        {
            session.Apply(new() { ApplicationInstructions = instructions, StatusInterval = interval });
        }

        Grant(id, live);
        return session;
    }

    // Brings the access the open session has up to what is shared with the workspace now, its own attachments included; a session that was opened again starts with none.
    private void Grant(Guid id, Live live)
    {
        lock (live.Sync)
        {
            if (live.Session is not { } session)
            {
                return;
            }

            if (!ReferenceEquals(live.GrantedTo, session))
            {
                live.Grants.Clear();
                live.GrantedTo = session;
            }

            Dictionary<string, IReadOnlyList<string>> wanted = shares.TryGetValue(id, out ConcurrentDictionary<string, IReadOnlyList<string>>? shared) ? new(shared) : [];

            // A prompt only names an attached file, which is outside the workspace; the AI has to be able to read it without access to anything else out there.
            if (store.AttachmentsFolder(id) is { } attached && Directory.Exists(attached))
            {
                wanted[attachmentsShare] = [attached];
            }


            foreach (string ended in live.Grants.Keys.Where(key => !wanted.ContainsKey(key)).ToList())
            {
                live.Grants[ended].ForEach(grant => grant.Dispose());
                live.Grants.Remove(ended);
            }

            foreach ((string key, IReadOnlyList<string> folders) in wanted.Where(pair => !live.Grants.ContainsKey(pair.Key)))
            {
                try
                {
                    live.Grants[key] = [.. folders.Where(Directory.Exists).Select(session.GrantReadAccess)];
                }
                catch (Exception exception) when (exception is PromptException or ArgumentException or IOException)
                {
                }
            }
        }
    }

    private async Task<string?> SideNote(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        if (workspace.Side is not { } side)
        {
            return null;
        }

        string main = (await workspaces.Get(side.ParentId, cancellation)).Folder;
        string start = side.StartedFrom == SideSessionStart.Files ? "main's files as they were then, changes that were not committed included" : "the commit main had checked out then, without its changes that were not committed";

        if (side.IsSpeculation)
        {
            return $"This is a speculation: a session that only answers one question. You can read and run what you need in your own copy of the project at {workspace.Folder}, which started from {start}, but make no changes to any files, make no commits, and change nothing in {main}. Everything earlier in this conversation is background from the main session, from before this session was made: work in it that was not finished belongs to main, so do not continue it. Your last reply is added to the main session's chat as the answer, so make it complete and do not ask the user anything back.";
        }

        return $"This is a side session named \"{side.Name}\". You work in your own copy of the project at {workspace.Folder}, on a branch of its own. It started from {start}. Everything earlier in this conversation is background from the main session, from before this session was made: paths in it point to the main workspace at {main}, and work in it that was not finished belongs to main, so do not continue it. Only do the work asked for in this session, in your own copy, and change nothing in {main}. Committing and discarding changes in your copy is fine; do not switch branches, merge, rebase, squash, push, pull, or change remotes or tags. When your work here ends with nothing left to do, this session may be brought into the main session by itself, so only reply once the task is done; if you cannot finish it, call report_unfinished.";
    }

    /// <inheritdoc />
    public Task Discard(string sessionId) => Delete(sessionId);

    private async Task Delete(string sessionId)
    {
        try
        {
            await host.Prompter.Delete(sessionId, CancellationToken.None);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
        }
    }

    private async Task<IPromptSession> Open(Guid id, WorkspaceInfo workspace, Live live, CancellationToken cancellation)
    {
        PromptEnvironment environment = host.For(workspace.Folder).Environment;
        PromptOpened opened = await host.OpenSession(workspace.SessionId, workspace.Folder, workspace.Service, new() { IdleRelease = idleTimeout, TempFolder = isolation?.TempFolder(workspace.Folder) }, cancellation);
        IPromptSession session = opened.Session;

        try
        {
            if (opened.IsNew)
            {
                await workspaces.AttachSession(id, session.Id, CancellationToken.None);
            }

            Name(session.Configuration, workspace.Service);
            await Separate(id, session, workspace.Service);
            Confine(session, workspace);
            string? own = host.UserInstructions(session.Configuration.Instructions);

            if (session.Configuration.Instructions != own)
            {
                session.Configuration.Instructions = own;
            }
        }
        catch (Exception exception)
        {
            await session.DisposeAsync();

            if (exception is PromptException or ArgumentException)
            {
                throw exception.Reported();
            }

            throw;
        }

        lock (live.Sync)
        {
            live.Environment = environment;
            live.Watch = session.Watch(output => Watched(() => Handle(id, live, session, new UsageSource(workspace.Service, workspace.Account), output)));
        }

        return session;
    }

    // An earlier release ran work with a model of its own by changing the session, and kept the workspace's own beside it.
    private async Task Separate(Guid id, IPromptSession session, AiService service)
    {
        if (workspaces.GetOwnRun(id) is { } own)
        {
            await workspaces.SetLastRun(id, session.Configuration.Choice, CancellationToken.None);
            session.Configuration.Run(own.For(service));
            await workspaces.ForgetOwnRun(id, CancellationToken.None);
        }
    }

    // A watcher that throws would leave the workspace working for good.
    private void Watched(Action handle)
    {
        try
        {
            handle();
        }
        catch (Exception)
        {
        }
    }

    private int? Decode(string? cursor)
    {
        if (cursor is null)
        {
            return null;
        }

        return int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out int position) ? position : throw new RequestException("The history cursor is not valid.");
    }

    private void Follow(RemoteEvent remoteEvent)
    {
        if (remoteEvent.Kind == RemoteEventKind.ShowWorkChanged && lives.TryGetValue(remoteEvent.WorkspaceId, out Live? live))
        {
            live.ShowWork = remoteEvent.ShowWork == true;
        }
    }

    private void Stream(Guid id, Live live, string piece, bool thought)
    {
        lock (live.Stream)
        {
            if (live.Partial.Length == 0)
            {
                live.PartialThought = thought;
            }

            live.Partial.Append(piece);

            if (live.Streaming)
            {
                return;
            }

            live.Streaming = true;
        }

        _ = Flush(id, live);
    }

    private async Task Flush(Guid id, Live live)
    {
        await Task.Delay(StreamInterval, CancellationToken.None);

        lock (live.Stream)
        {
            live.Streaming = false;
            string text = live.Partial.ToString();
            live.Partial.Clear();

            if (text.Length > 0)
            {
                events.Publish(new RemoteEvent { Kind = RemoteEventKind.MessageDelta, WorkspaceId = id, Text = text, Thought = live.PartialThought ? true : null });
            }
        }
    }

    private void EndThought(Guid id, Live live)
    {
        string text;
        DateTimeOffset started;

        lock (live.Stream)
        {
            text = live.Thought.ToString().Trim();
            started = live.ThoughtStart;
            live.Thought.Clear();
        }

        if (text.Length > 0)
        {
            Say(id, live, new ChatMessage { Role = MessageRole.Assistant, Text = text.Length > thoughtLimit ? $"{text[..thoughtLimit]}... ({text.Length - thoughtLimit} more characters)" : text, Time = started, IsWork = true, IsThought = true });
        }
    }

    // What is stored, once what was said before now is written.
    private async Task<IReadOnlyList<ChatMessage>?> Stored(Guid id, Live live, CancellationToken cancellation)
    {
        Task writing;

        lock (live.Sync)
        {
            writing = live.Writing;
        }

        await writing.ContinueWith(static _ => { }, TaskScheduler.Default);
        return await store.LoadMessages(id, cancellation);
    }

    private void Say(Guid id, Live live, ChatMessage message)
    {
        lock (live.Stream)
        {
            live.Partial.Clear();
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = id, Message = message });
        }

        lock (live.Sync)
        {
            live.Writing = Write(live.Writing, id, message);
        }
    }

    private async Task Write(Task previous, Guid id, ChatMessage message)
    {
        await previous.ContinueWith(static _ => { }, TaskScheduler.Default);

        try
        {
            await store.AppendMessage(id, message, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<List<ChatMessage>> Import(IPromptSession session, CancellationToken cancellation)
    {
        List<ChatMessage> newestFirst = [];

        try
        {
            await foreach (PromptHistoryEntry entry in session.GetHistory(null, cancellation))
            {
                if (Message(entry) is { } message)
                {
                    newestFirst.Add(message);
                }
            }
        }
        catch (PromptException exception)
        {
            throw new RequestException($"The conversation could not be read: {exception.Message}");
        }

        newestFirst.Reverse();
        return newestFirst;
    }

    private ChatMessage Work(string text) => new() { Role = MessageRole.Assistant, Text = text.Length > workLimit ? $"{text[..workLimit]}... ({text.Length - workLimit} more characters)" : text, Time = DateTimeOffset.UtcNow, IsWork = true };

    private ChatMessage? Message(PromptHistoryEntry entry)
    {
        MessageRole? role = entry.Event switch
        {
            PromptInputEvent => MessageRole.User,
            PromptMessageEvent => MessageRole.Assistant,
            _ => null
        };

        return role is { } found && !string.IsNullOrWhiteSpace(entry.Text) ? new ChatMessage { Role = found, Text = entry.Text, Time = entry.Time } : null;
    }

    private void Handle(Guid id, Live live, IPromptSession session, UsageSource source, PromptEvent output)
    {
        if (output is not PromptThinkingEvent)
        {
            EndThought(id, live);
        }

        Line(id, live, (output as PromptWaitingEvent)?.Ahead);

        switch (output)
        {
            case PromptMessageEvent { Text: { Length: > 0 } reply }:
                live.Produced = true;
                live.Reply = reply;
                Say(id, live, new ChatMessage { Role = MessageRole.Assistant, Text = reply, Time = DateTimeOffset.UtcNow });
                break;
            case PromptDeltaEvent { Text: { Length: > 0 } piece } when live.ShowWork:
                Stream(id, live, piece, false);
                break;
            case PromptThinkingEvent { Text: { Length: > 0 } thought }:
                lock (live.Stream)
                {
                    if (live.Thought.Length == 0)
                    {
                        live.ThoughtStart = DateTimeOffset.UtcNow;
                    }

                    live.Thought.Append(thought);
                }

                if (live.ShowWork)
                {
                    Stream(id, live, thought, true);
                }

                break;
            // That another model runs than was asked for is said whether or not the work is shown.
            case PromptNoticeEvent { Text: { Length: > 0 } notice, IsModelChange: true }:
                NoteNotice(id, notice);
                break;
            case PromptNoticeEvent { Text: { Length: > 0 } notice }:
                Say(id, live, Work(notice));
                break;
            case PromptToolCallEvent call:
                live.Produced = true;
                live.Calls[call.Id] = call.Name;

                if (call.Name == "shell" && describer.Command(call.Input) is { } command)
                {
                    commands?.Note(id, command);
                }

                Say(id, live, Work(describer.Call(call.Server, call.Name, call.Input)));
                break;
            case PromptToolResultEvent result:
                live.Calls.TryRemove(result.Id, out string? called);
                Say(id, live, Work(describer.Result(called, result.Output, result.IsError)));
                break;
            case PromptWindowsEvent windows:
                usage?.Note(source, windows.Windows);
                break;
            case PromptRetryEvent retry:
                Say(id, live, Work($"Trying again ({(retry.MostAttempts is { } most ? $"{retry.Attempt} of {most}" : $"{retry.Attempt}")}): {retry.Failure.Message}"));
                break;
            case PromptFailureEvent failure:
                lock (live.Sync)
                {
                    (live.Failed, live.Error, live.Kind) = (true, failure.Message, failure.Failure.Kind);
                }

                events.Publish(new RemoteEvent { Kind = RemoteEventKind.Failed, WorkspaceId = id, Time = DateTimeOffset.UtcNow, Error = failure.Message });
                break;
            case PromptStateEvent changed:
                lock (live.Sync)
                {
                    if (changed.State == PromptSessionState.Waiting)
                    {
                        Reconcile(id, live, session);
                    }
                    else if (ReferenceEquals(live.Session, session))
                    {
                        SetWorking(id, live, true);
                    }
                }

                break;
        }
    }

    // Tells the clients when work starts or stops waiting for the local AI, or moves up.
    private void Line(Guid id, Live live, int? ahead)
    {
        if (live.Ahead != ahead)
        {
            live.Ahead = ahead;
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = id, Queue = Waiting(id) });
        }
    }

    private void Reconcile(Guid id, Live live, IPromptSession session)
    {
        if (ReferenceEquals(live.Session, session) && live.Sending == 0 && session.State == PromptSessionState.Waiting)
        {
            Finish(id, live);
        }
    }

    private void SetWorking(Guid id, Live live, bool working)
    {
        if (working)
        {
            activity.TryEnter(id, WorkspaceState.Working);
        }

        if (live.Working != working)
        {
            live.Working = working;

            if (working)
            {
                live.Produced = false;
                live.Stopped = false;
                live.Failed = false;
                live.Error = null;
                live.Kind = null;
                live.Reply = null;
                completion?.Invoke()?.Began(id, live.Asked);
                live.Asked = null;
            }
            else
            {
                EndThought(id, live);
                Line(id, live, null);
                live.Given.Clear();
                live.Run = null;

                if (activity.Get(id) == WorkspaceState.Working)
                {
                    snapshots.Discard(id);
                }

                // Told while the workspace is still taken, so what commits the changes goes straight on from the work.
                if (completion?.Invoke()?.Complete(id, new WorkResult(live.Produced, live.Failed || !live.Stopped && !live.Produced, live.Stopped, live.Error, live.Reply, live.Kind)) != true)
                {
                    activity.Leave(id, WorkspaceState.Working);
                }
            }

            events.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = id, Working = working });
        }
    }

    private void Finish(Guid id, Live live)
    {
        if (live.Working && !live.Produced && !live.Stopped && !live.Failed)
        {
            live.Error = silentEnd;
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.Failed, WorkspaceId = id, Time = DateTimeOffset.UtcNow, Error = silentEnd });
        }

        SetWorking(id, live, false);
    }

    private sealed class Live
    {
        public Lock Sync { get; } = new();

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public IPromptSession? Session { get; set; }

        public IDisposable? Watch { get; set; }

        public PromptEnvironment? Environment { get; set; }

        public RunChoice? Run { get; set; }

        public int? Ahead { get; set; }

        public bool ShowWork { get; set; }

        public Lock Stream { get; } = new();

        public StringBuilder Partial { get; } = new();

        public bool Streaming { get; set; }

        public Task Writing { get; set; } = Task.CompletedTask;

        public int Sending { get; set; }

        public HashSet<string> Withdrawn { get; } = [];

        public List<string> Given { get; } = [];

        public Dictionary<string, List<IDisposable>> Grants { get; } = [];

        public IPromptSession? GrantedTo { get; set; }

        public bool Working { get; set; }

        public bool Produced { get; set; }

        public bool Stopped { get; set; }

        public bool Failed { get; set; }

        public string? Error { get; set; }

        public PromptFailureKind? Kind { get; set; }

        public string? Reply { get; set; }

        public string? Asked { get; set; }

        public StringBuilder Thought { get; } = new();

        public DateTimeOffset ThoughtStart { get; set; }

        public bool PartialThought { get; set; }

        public ConcurrentDictionary<string, string> Calls { get; } = new();
    }
}
