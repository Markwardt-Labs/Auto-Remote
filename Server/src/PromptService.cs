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
    /// Says that the next prompt of a workspace with the given text goes on with the work before it, such as a pause or a resume, so it runs with the capability and effort that work was given rather than the workspace's.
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
    /// Gives every open AI session the built-in instructions for its current status interval, which a change of the environment's interval makes stale; sessions that are not open get them when they are opened.
    /// </summary>
    /// <param name="cancellation">Cancels the update.</param>
    /// <returns>A task that completes once the open sessions have been updated.</returns>
    Task RefreshInstructions(CancellationToken cancellation);

    /// <summary>
    /// Keeps a workspace's AI session open, or lets the idle timer close it again. A loop holds it for as long as it runs, since the session closing between two runs would only cost the next run a start.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="held">Whether the session is held open.</param>
    void Hold(Guid id, bool held);

    /// <summary>
    /// Sends a prompt to the AI in a workspace. A prompt sent while the AI is working is steered into the work at once, and because the AI may have taken it for noise, it is followed up with a turn of its own after the work unless the conversation shows the AI got it. A prompt that arrives as the work ends is queued and sent right after, in order, so none is ever lost; the workspace stays working until all of them are done. The prompt and the replies, and the state of the work, are published as events.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="cancellation">Cancels the send.</param>
    /// <exception cref="RequestException">The workspace is unknown, the prompt is empty, or the AI could not take it.</exception>
    Task Prompt(Guid id, string text, CancellationToken cancellation);

    /// <summary>
    /// Sends a prompt to the AI in a workspace like <see cref="Prompt(Guid, string, CancellationToken)" />, but only when the AI is not working at that moment, so the prompt is never steered into or queued behind work it did not start.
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
    /// Closes a workspace's session if the AI is idle, so the next prompt opens one with the workspace's current settings; does nothing while the AI works.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>A task that completes once the session is closed.</returns>
    Task Release(Guid id);

    /// <summary>
    /// Closes the open AI session of a workspace that is not working, a held one too, so that the next work opens it anew, such as after the workspace moved into a virtual machine.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>A task that completes once the session is closed.</returns>
    Task Reopen(Guid id);

    /// <summary>
    /// Stops a workspace's AI at once, whatever it is doing, and forgets the prompts steered into the work or waiting behind it; the conversation stays, so the next prompt carries on from what the AI had done. Does nothing when the AI is not working.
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
    /// Takes back a prompt that has not reached the AI yet, or that would be sent again because it may have been missed.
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
internal sealed class PromptService(IWorkspaceManager workspaces, IWorkspaceStore store, IPrompterHost host, IEventHub events, IWorkspaceActivity activity, IWorkspaceSnapshots snapshots, IUsageService? usage = null, Func<ISessionTools?>? tools = null, IShellCommandLog? commands = null, Func<IWorkCompletion?>? completion = null, IIsolation? isolation = null, ISenderScope? senders = null, ISenderNames? names = null, ISessionRecords? records = null) : IPromptService
{
    private readonly ConcurrentDictionary<Guid, Live> lives = new();

    private readonly ConcurrentDictionary<(Guid, string), Action> replaced = new();

    private readonly ConcurrentDictionary<(Guid, string), byte> continuing = new();

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, IReadOnlyList<string>>> shares = new();

    private readonly int defaultChunk = 50;

    private readonly int maxChunk = 200;

    private readonly int defaultCharacters = 20_000;

    private readonly int maxCharacters = 400_000;

    private readonly int historyScan = 20000;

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

    private readonly TimeSpan windowInterval = TimeSpan.FromMinutes(1);

    private readonly string[] images = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    private readonly string interruptedMarker = "[Request interrupted by user";

    private readonly string reminderMarker = "<system-reminder>";

    private readonly string compactionMarker = "This session is being continued from a previous conversation";

    private readonly string attachedPrefix = "Attached file: ";

    private readonly string attachmentFolder = ".auto-remote-attachments";

    private readonly string steeringNote = "You were sent this message while you were working and it may have been missed. If you already acted on it, say so briefly instead of doing it again; otherwise do it now.";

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
        List<Tally> tallies = [];
        List<Task> closing = [];

        foreach (Live live in lives.Values)
        {
            tallies.Add(live.Tally);

            if (Detach(live) is { } session)
            {
                session.Dispose();
                closing.Add(session.DisposeAsync().AsTask().ContinueWith(static _ => { }, TaskScheduler.Default));
            }
        }

        DateTime deadline = DateTime.UtcNow + shutdownWait;
        await Task.WhenAny(Task.WhenAll(closing), Task.Delay(shutdownWait));

        while (tallies.Any(tally => tally.Count > 0) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
        }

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
                        return new ChatHistory { Messages = [], Working = live.Working, ShowWork = workspace.ShowWork };
                    }

                    IPromptSession session = await Session(id, workspace, live, cancellation);
                    List<ChatMessage> imported = await Import(session, cancellation);
                    stored = [.. imported, .. await store.LoadMessages(id, cancellation) ?? []];
                    await store.SaveMessages(id, stored, cancellation);

                    if (!live.Working)
                    {
                        lock (live.Sync)
                        {
                            Expire(id, live);
                        }
                    }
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

        return new ChatHistory { Messages = [.. shown.Skip(start).Take(end - start)], Older = start > 0 ? start.ToString(CultureInfo.InvariantCulture) : null, Working = live.Working, ShowWork = workspace.ShowWork };
    }

    /// <inheritdoc />
    public void NoteCommit(Guid id, string message) => Say(id, lives.GetOrAdd(id, _ => new Live()), new ChatMessage { Role = MessageRole.Assistant, Text = message, Time = DateTimeOffset.UtcNow, IsCommit = true });

    /// <inheritdoc />
    public async Task<string?> Model(Guid id, bool next, CancellationToken cancellation)
    {
        try
        {
            WorkspaceInfo workspace = await workspaces.Get(id, cancellation);

            if (next && workspaces.GetOwnRun(id)?.For(workspace.Service).Model is { } own)
            {
                return own;
            }

            Live live = lives.GetOrAdd(id, _ => new Live());

            if (live.Session is { } running)
            {
                return running.Configuration.Model;
            }

            await live.Gate.WaitAsync(cancellation);

            try
            {
                IPromptSession session = await Session(id, workspace, live, cancellation);

                if (!live.Working)
                {
                    lock (live.Sync)
                    {
                        Expire(id, live);
                    }
                }

                return session.Configuration.Model;
            }
            finally
            {
                live.Gate.Release();
            }
        }
        catch (Exception exception) when (exception is RequestException or PromptSessionException or ObjectDisposedException or IOException)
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
    public void NoteUser(Guid id, bool resumed, string text) => Say(id, lives.GetOrAdd(id, _ => new Live()), new ChatMessage { Sender = senders?.Current.Label, Role = MessageRole.Assistant, Text = text, Time = DateTimeOffset.UtcNow, IsNotice = true, IsPause = !resumed, IsResume = resumed });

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
            // Whatever sends it, a change that is not open takes no work.
            if (workspaces.GetSide(id)?.WorkRefusal is { } refusal)
            {
                throw new RequestException(refusal);
            }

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

            lock (live.Sync)
            {
                StopIdle(live);
            }

            IPromptSession session = await Session(id, workspace, live, cancellation);

            if (tools?.Invoke() is { } offered)
            {
                await offered.Offer(workspace, session, cancellation);
            }

            events.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkspacesChanged, WorkspaceId = Guid.Empty });
            PromptSendOptions options = await Options(text, workspace, cancellation);

            // In a shared workspace the AI is told whose message it has, which the chat shows beside it.
            if (names?.Introduce(id, senders?.Current ?? []) is { } from)
            {
                string start = text.Trim().ReplaceLineEndings(" ");
                options = options with { Notes = [.. options.Notes, $"Several people share this workspace. The message that begins \"{(start.Length > 60 ? start[..60] : start)}\" was sent by {from}."] };
            }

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
                Say(id, live, new ChatMessage { Role = MessageRole.User, Text = text, Time = DateTimeOffset.UtcNow, Sender = senders?.Current.Label });
            }

            // The files it names are used now, so they go as soon as no work needs them.
            store.StampAttachments(id, text.AttachedNames, DateTime.UnixEpoch);

            // New work is told what it has to know, which the chat does not show; a message that joins work is told nothing.
            string sent = started && completion?.Invoke()?.Brief(id, text) is { } brief ? $"{text}\n\n{brief}" : text;

            bool queued = false;
            bool steering = false;

            lock (live.Sync)
            {
                bool busy = live.Working || session.State != PromptSessionState.Waiting;

                if (busy && onlyWhenIdle)
                {
                    throw new RequestException("The AI is working.");
                }

                if (busy && session.State == PromptSessionState.Working)
                {
                    steering = true;
                    live.Steered.Add((text, options));
                }
                else if (busy)
                {
                    live.Pending.Enqueue((sent, options, RunChoice.Of(text)));
                    queued = true;
                }
                else
                {
                    live.Expecting = true;
                }

                if (!queued)
                {
                    live.Sending++;
                }

                if (!live.Working)
                {
                    live.Asked = text;
                }

                live.Given.Add(text);
                SetWorking(id, live, true);
            }

            if (!started && !own)
            {
                completion?.Invoke()?.Joined(id, text);
            }

            if (queued)
            {
                return;
            }

            bool continues = continuing.TryRemove((id, text), out _);

            try
            {
                // What joins work under way runs as that work does.
                if (!steering)
                {
                    await Choose(id, session, RunChoice.Of(text), continues, cancellation);
                }

                await session.Send(steering ? text : sent, options, cancellation);
            }
            catch (Exception exception) when (exception is PromptSessionException or ObjectDisposedException or InvalidOperationException or NotSupportedException or ArgumentException or IOException)
            {
                lock (live.Sync)
                {
                    live.Sending--;

                    if (steering)
                    {
                        int index = live.Steered.FindLastIndex(item => item.Text == text);

                        if (index >= 0)
                        {
                            live.Steered.RemoveAt(index);
                        }
                    }
                    else
                    {
                        live.Expecting = false;
                    }

                    live.Error ??= exception.Message;
                    Reconcile(id, live, session);
                }

                throw new RequestException(exception.Message);
            }

            lock (live.Sync)
            {
                live.Sending--;
                Reconcile(id, live, session);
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

            lock (live.Sync)
            {
                StopIdle(live);
            }
        }
        finally
        {
            live.Gate.Release();
        }

        try
        {
            return await session.Request(text, new PromptRequestOptions { Mode = PromptRequestMode.Fork }, cancellation);
        }
        catch (Exception exception) when (exception is PromptSessionException or ObjectDisposedException or InvalidOperationException or NotSupportedException or IOException)
        {
            throw new RequestException(exception.Message);
        }
        finally
        {
            lock (live.Sync)
            {
                if (!live.Working)
                {
                    Expire(id, live);
                }
            }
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
            IPromptSession session = await Session(id, workspace, live, cancellation);

            if (!live.Working)
            {
                lock (live.Sync)
                {
                    Expire(id, live);
                }
            }

            return Describe(workspace, session);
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

            IPromptSessionConfiguration configuration = session.Configuration;
            WorkspaceSettings before = Describe(workspace, session);
            string? note = await SideNote(workspace, cancellation);

            try
            {
                Apply(configuration, settings, note, workspace.IsIsolated);
            }
            catch (Exception exception) when (exception is PromptSessionException or ArgumentException)
            {
                try
                {
                    Apply(configuration, before, note, workspace.IsIsolated);
                }
                catch (Exception restoring) when (restoring is PromptSessionException or ArgumentException)
                {
                }

                throw new RequestException(exception.Message);
            }

            if (workspaces.GetOwnRun(id) is not null)
            {
                await workspaces.SetOwnRun(id, null, cancellation);
            }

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

            WorkspaceSettings described = Describe(overridden, session);

            if (!live.Working)
            {
                lock (live.Sync)
                {
                    Expire(id, live);
                }
            }

            return described;
        }
        finally
        {
            live.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task RefreshInstructions(CancellationToken cancellation)
    {
        foreach ((Guid id, Live live) in lives.ToList())
        {
            await live.Gate.WaitAsync(cancellation);

            try
            {
                if (live.Session is { } session)
                {
                    WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
                    string wanted = host.ComposeInstructions(host.UserInstructions(session.Configuration.Instructions), workspace.StatusMinutes, await SideNote(workspace, cancellation));

                    if (session.Configuration.Instructions != wanted)
                    {
                        session.Configuration.Instructions = wanted;
                    }
                }
            }
            catch (Exception exception) when (exception is RequestException or PromptSessionException or ObjectDisposedException or ArgumentException)
            {
            }
            finally
            {
                live.Gate.Release();
            }
        }
    }

    /// <inheritdoc />
    public void Hold(Guid id, bool held)
    {
        Live live = lives.GetOrAdd(id, _ => new Live());

        lock (live.Sync)
        {
            live.Held = held;

            if (!held && !live.Working && live.Session is not null)
            {
                Expire(id, live);
            }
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
                return await host.CreateSession(folder, workspace.Service, null, cancellation);
            }

            IPromptSession session = await Session(id, workspace, live, cancellation);

            lock (live.Sync)
            {
                StopIdle(live);
            }

            try
            {
                IPromptSession fork = await session.ForkFinished(cancellation);
                string made = fork.Id;

                // Disposed at once: what is only in memory, such as the tools that act for the main workspace, stays behind.
                await using (fork)
                {
                    if (workspaces.GetOwnRun(id) is { } own)
                    {
                        Run(fork.Configuration, own.For(workspace.Service));
                    }

                    try
                    {
                        await fork.Move(folder, cancellation);
                    }
                    catch
                    {
                        await fork.DisposeAsync();
                        await Delete(made);
                        throw;
                    }
                }

                return made;
            }
            finally
            {
                lock (live.Sync)
                {
                    if (!live.Working)
                    {
                        Expire(id, live);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is PromptSessionException or ObjectDisposedException or InvalidOperationException or NotSupportedException or IOException or DirectoryNotFoundException)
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
            live.Steered.RemoveAll(item => item.Text == text);
            List<(string Text, PromptSendOptions Options, RunChoice Run)> waiting = [.. live.Pending.Where(item => item.Text != text)];
            live.Pending.Clear();

            foreach ((string Text, PromptSendOptions Options, RunChoice Run) item in waiting)
            {
                live.Pending.Enqueue(item);
            }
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
    public async Task Release(Guid id)
    {
        if (!lives.TryGetValue(id, out Live? live))
        {
            return;
        }

        await live.Gate.WaitAsync(stopping);

        try
        {
            if (!live.Working && !live.Held && Detach(live) is { } session)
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

        IPromptSession? session;
        await live.Gate.WaitAsync(CancellationToken.None);

        try
        {
            lock (live.Sync)
            {
                live.Stopped = true;
                live.Pending.Clear();
                live.Steered.Clear();
                live.Epoch++;
                StopIdle(live);
                session = live.Session;
            }
        }
        finally
        {
            live.Gate.Release();
        }

        for (int attempt = 0; attempt < 100 && session is not null && live.Working && Starting(live); attempt++)
        {
            await Task.Delay(20);
        }

        if (session is not null && live.Working)
        {
            if (live.Tally.Count > 0)
            {
                Detach(live)?.Dispose();
            }
            else
            {
                await Settle(live, session);
            }
        }

        lock (live.Sync)
        {
            SetWorking(id, live, false);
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

    // The session holds what the last work ran with, so the workspace's own is kept beside it until work runs with that again.
    private async Task Choose(Guid id, IPromptSession session, RunChoice choice, bool continues, CancellationToken cancellation)
    {
        if (continues && choice == RunChoice.Default)
        {
            return;
        }

        AiService service = Service(session);
        IPromptSessionConfiguration configuration = session.Configuration;
        RunChoice current = new() { Model = configuration.Model, Version = configuration.ModelVersion, Effort = configuration.EffortLevel };
        RunChoice? kept = workspaces.GetOwnRun(id)?.For(service);
        RunChoice own = kept ?? current;
        RunChoice asked = choice.For(service);
        // A model chosen without a version runs its latest, not the version the workspace stays on for its own model.
        RunChoice wanted = new() { Model = asked.Model ?? own.Model, Version = asked.Model is not null ? asked.Version : asked.Version ?? own.Version, Effort = asked.Effort ?? own.Effort };

        if (wanted != own && kept is null)
        {
            await workspaces.SetOwnRun(id, own, cancellation);
        }

        if (wanted != current)
        {
            Run(configuration, wanted);
        }

        if (wanted == own && kept is not null)
        {
            await workspaces.SetOwnRun(id, null, cancellation);
        }
    }

    private void Run(IPromptSessionConfiguration configuration, RunChoice run)
    {
        configuration.Model = run.Model;
        configuration.ModelVersion = run.Version;
        configuration.EffortLevel = run.Effort;
    }

    private AiService Service(IPromptSession session) => session.Provider switch
    {
        PromptProvider.Codex => AiService.Codex,
        PromptProvider.Local => AiService.Local,
        _ => AiService.ClaudeCode
    };

    // A session an earlier release made was told a capability and an effort: it keeps running what they stood for.
    private void Name(IPromptSessionConfiguration configuration, AiService service)
    {
        if (configuration.Model is not null)
        {
            return;
        }

        AiEnvironment environment = host.Get();
        CapabilityNames? slots = environment.LegacyLocalModels;
        string? slot = configuration.Capability switch
        {
            PromptCapability.Fast => slots?.Fast,
            PromptCapability.Strong => slots?.Strong,
            PromptCapability.Max => slots?.Max,
            _ => slots?.Balanced
        };
        configuration.Model = service == AiService.Local
            ? string.IsNullOrWhiteSpace(slot) ? environment.NewWorkspaces.LocalRun.Model : slot.Trim()
            : service.ModelOf(configuration.Capability.ToString());
        configuration.EffortLevel ??= configuration.Effort.ToString().ToLowerInvariant();
    }

    private bool Starting(Live live)
    {
        lock (live.Sync)
        {
            return live.Expecting;
        }
    }

    private async Task Settle(Live live, IPromptSession session)
    {
        DateTime deadline = DateTime.UtcNow + stopWait;

        while (session.State != PromptSessionState.Waiting && DateTime.UtcNow < deadline)
        {
            try
            {
                await session.Interrupt(CancellationToken.None);
            }
            catch (Exception exception) when (exception is PromptSessionException or ObjectDisposedException)
            {
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        for (int attempt = 0; attempt < 3 && session.State == PromptSessionState.Waiting && live.Tally.Count > 0; attempt++)
        {
            await Task.Delay(100);
        }

        if (session.State != PromptSessionState.Waiting || live.Tally.Count > 0)
        {
            Detach(live)?.Dispose();
        }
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

    private void Apply(IPromptSessionConfiguration configuration, WorkspaceSettings settings, string? note, bool isolated)
    {
        // Settings without a model or an effort, as an earlier client sends them, leave those as they are.
        if (settings.Model is not null)
        {
            configuration.Model = settings.Model;
            configuration.ModelVersion = settings.ModelVersion;
        }

        if (settings.Effort is not null)
        {
            configuration.EffortLevel = settings.Effort;
        }

        Confine(configuration, settings.IsSandboxed, isolated);
        configuration.IsWebAllowed = settings.IsWebAllowed;
        configuration.IsImageGenerationAllowed = settings.IsImageGenerationAllowed;
        configuration.Instructions = host.ComposeInstructions(settings.Instructions, settings.StatusMinutes, note);
    }

    // The sandbox is the one switch for what reaches beyond the workspace: the shell, which can reach anything, and files outside it. An isolated workspace has no files outside it and a shell that stays in its machine, so it always has one.
    private void Confine(IPromptSessionConfiguration configuration, bool sandboxed, bool isolated)
    {
        bool shell = isolated || !sandboxed;

        if (configuration.IsShellAllowed != shell)
        {
            configuration.IsShellAllowed = shell;
        }

        bool systemAccess = !sandboxed && !isolated;

        if (configuration.IsSystemAccessAllowed != systemAccess)
        {
            configuration.IsSystemAccessAllowed = systemAccess;
        }
    }

    private WorkspaceSettings Describe(WorkspaceInfo workspace, IPromptSession session)
    {
        AiEnvironment environment = host.Get();
        RunChoice? own = workspaces.GetOwnRun(workspace.Id)?.For(workspace.Service);
        return new()
        {
            Service = workspace.Service,
            Model = own?.Model ?? session.Configuration.Model,
            ModelVersion = own is null ? session.Configuration.ModelVersion : own.Version,
            Effort = own?.Effort ?? session.Configuration.EffortLevel,
            IsSandboxed = workspace.IsSandboxed,
            Tracking = workspace.Tracking,
            AutoMerge = workspace.AutoMerge,
            CommitName = workspace.CommitName,
            CommitEmail = workspace.CommitEmail,
            GlobalCommitName = host.Get().CommitName,
            GlobalCommitEmail = host.Get().CommitEmail,
            IsWebAllowed = session.Configuration.IsWebAllowed,
            IsImageGenerationAllowed = session.Configuration.IsImageGenerationAllowed,
            Instructions = host.UserInstructions(session.Configuration.Instructions),
            StatusMinutes = workspace.StatusMinutes,
            GlobalStatusMinutes = environment.StatusMinutes,
            SavedPrompts = workspace.SavedPrompts,
            // One that was turned off and then deleted from the environment is left out, as it is when the settings are saved.
            DisabledPrompts = [.. environment.SavedPrompts.Select(prompt => prompt.Id).Where(workspace.DisabledPrompts.Contains)],
            SessionFiles = workspace.SessionFiles,
            SessionSetupScript = workspace.SessionSetupScript,
            GlobalSavedPrompts = environment.SavedPrompts,
            Descriptors = session.Descriptors.ToDictionary(pair => pair.Key, pair => pair.Value)
        };
    }

    // The AI of an isolated workspace may only be handed files that are in the workspace, or a prompt could name any file of the host.
    private bool IsAttached(string path, WorkspaceInfo workspace) => Path.GetFullPath(path).StartsWith(Path.Combine(workspace.Folder, attachmentFolder) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    // An attachment is copied into the workspace, since the machine cannot see the server's own folders; git is told to leave it alone.
    private async Task<string> IntoMachine(Guid id, string path, CancellationToken cancellation)
    {
        string folder = Path.Combine((await workspaces.Get(id, cancellation)).Folder, attachmentFolder);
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
        if (workspace.IsIsolated && isolation is not null && !isolation.IsReady(workspace.Side?.ParentId ?? id))
        {
            throw new RequestException("The workspace's virtual machine is not up yet.");
        }

        IPromptSession session = live.Session ??= await Open(id, workspace, live, cancellation);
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
                catch (Exception exception) when (exception is ObjectDisposedException or DirectoryNotFoundException)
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
        catch (Exception exception) when (exception is PromptSessionException or IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
    }

    private async Task<IPromptSession> Open(Guid id, WorkspaceInfo workspace, Live live, CancellationToken cancellation)
    {
        IPromptSession session;

        try
        {
            string? note = await SideNote(workspace, cancellation);
            session = await Obtain(workspace, cancellation);
            Name(session.Configuration, workspace.Service);
            Confine(session.Configuration, workspace.IsSandboxed, workspace.IsIsolated);
            string wanted = host.ComposeInstructions(host.UserInstructions(session.Configuration.Instructions), workspace.StatusMinutes, note);

            if (session.Configuration.Instructions != wanted)
            {
                session.Configuration.Instructions = wanted;
            }

        }
        catch (Exception exception) when (exception is PromptSessionException or DirectoryNotFoundException or ArgumentException)
        {
            throw new RequestException(exception.Message);
        }

        lock (live.Sync)
        {
            live.Tally = new Tally();
            live.Watch = session.Subscribe(new Watcher(output => Handle(id, live, session, workspace.Service, output)));
        }

        return session;
    }

    private async Task<IPromptSession> Obtain(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        await host.Prepare(workspace.Service, cancellation);

        if (workspace.SessionId is { } stored)
        {
            IPromptSession? loaded = null;

            try
            {
                loaded = await host.Prompter.Load(stored, cancellation);

                if (!SameFolder(loaded.WorkspacePath, workspace.Folder))
                {
                    await loaded.Move(workspace.Folder, cancellation);
                }

                return loaded;
            }
            catch (Exception exception) when (exception is PromptSessionException and not PromptToolStartException or DirectoryNotFoundException or ArgumentException)
            {
                if (loaded is not null)
                {
                    await loaded.DisposeAsync();
                }
            }
        }

        return await Replace(workspace, cancellation);
    }

    private bool SameFolder(string first, string second) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), StringComparison.Ordinal);

    private async Task<IPromptSession> Replace(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        string sessionId = await host.CreateSession(workspace.Folder, workspace.Service, null, cancellation);
        await workspaces.AttachSession(workspace.Id, sessionId, CancellationToken.None);
        return await host.Prompter.Load(sessionId, cancellation);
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
        bool afterUser = false;

        try
        {
            await foreach (PromptHistoryEntry entry in session.GetHistory(cancellation).WithCancellation(cancellation))
            {
                if (entry.Event is PromptInputEvent && entry.Text.StartsWith(reminderMarker, StringComparison.Ordinal))
                {
                    if (afterUser)
                    {
                        newestFirst.RemoveAt(newestFirst.Count - 1);
                    }

                    afterUser = false;
                    continue;
                }

                ChatMessage? message = Message(entry);

                if (message is not null)
                {
                    newestFirst.Add(message);
                }

                afterUser = message?.Role == MessageRole.User;
            }
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException)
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

        if (role is not { } found || string.IsNullOrWhiteSpace(entry.Text) || entry.Text.StartsWith(interruptedMarker, StringComparison.Ordinal) || entry.Text.StartsWith(reminderMarker, StringComparison.Ordinal) || entry.Text.StartsWith(compactionMarker, StringComparison.Ordinal))
        {
            return null;
        }

        return new ChatMessage { Role = found, Text = entry.Text, Time = entry.Time };
    }

    private void Handle(Guid id, Live live, IPromptSession session, AiService service, PromptEvent output)
    {
        if (output is not PromptThinkingEvent)
        {
            EndThought(id, live);
        }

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

                if (call.Name == "shell")
                {
                    live.Tally.Running[call.Id] = 0;

                    if (describer.Command(call.Input) is { } command)
                    {
                        commands?.Note(id, command);
                    }
                }

                Say(id, live, Work(describer.Call(call.Server, call.Name, call.Input)));
                break;
            case PromptToolResultEvent result:
                live.Tally.Running.TryRemove(result.Id, out _);
                live.Calls.TryRemove(result.Id, out string? called);
                Say(id, live, Work(describer.Result(called, result.Output ?? string.Empty, result.IsError)));
                break;
            case PromptWindowsEvent windows:
                usage?.Note(service, windows.Windows);
                break;
            case PromptFailureEvent failure:
                string error = failure.Exception is PromptToolStartException ? $"{service.Label()} could not be started: {failure.Message}" : failure.Message;

                lock (live.Sync)
                {
                    live.Failed = true;
                    live.Error = error;
                    live.Pending.Clear();
                    live.Steered.Clear();
                    live.Epoch++;
                }

                events.Publish(new RemoteEvent { Kind = RemoteEventKind.Failed, WorkspaceId = id, Time = DateTimeOffset.UtcNow, Error = error });
                break;
            case PromptStateEvent changed:
                lock (live.Sync)
                {
                    Sync(id, live, session, changed.State);
                }

                break;
        }
    }

    private async Task Drain(Guid id, Live live, IPromptSession session)
    {
        bool again = true;

        try
        {
            while (again)
            {
                List<(string Text, PromptSendOptions Options)> steered;
                int epoch;

                lock (live.Sync)
                {
                    steered = [.. live.Steered];
                    live.Steered.Clear();
                    epoch = live.Epoch;
                }

                if (steered.Count > 0)
                {
                    List<(string Text, PromptSendOptions Options)> missed = await Unanswered(session, steered);

                    lock (live.Sync)
                    {
                        foreach ((string text, PromptSendOptions options) in live.Epoch == epoch ? missed.Where(item => !live.Withdrawn.Contains(item.Text)) : [])
                        {
                            live.Pending.Enqueue((text, options with { Notes = [.. options.Notes, steeringNote] }, RunChoice.Of(text)));
                        }
                    }
                }

                await live.Gate.WaitAsync(CancellationToken.None);

                try
                {
                    (string Text, PromptSendOptions Options, RunChoice Run) next;

                    lock (live.Sync)
                    {
                        if (!ReferenceEquals(live.Session, session))
                        {
                            live.Pending.Clear();
                            live.Steered.Clear();
                            live.Draining = false;
                            SetWorking(id, live, false);
                            return;
                        }

                        if (!live.Pending.TryDequeue(out next))
                        {
                            if (live.Steered.Count == 0)
                            {
                                live.Draining = false;
                                Finish(id, live);
                                Expire(id, live);
                                return;
                            }

                            continue;
                        }

                        live.Expecting = true;
                    }

                    // One that chose nothing goes on as the work before it ran.
                    await Choose(id, session, next.Run, true, CancellationToken.None);
                    await session.Send(next.Text, next.Options, CancellationToken.None);
                }
                finally
                {
                    live.Gate.Release();
                }

                lock (live.Sync)
                {
                    again = (live.Pending.Count > 0 || live.Steered.Count > 0) && session.State == PromptSessionState.Waiting && !live.Expecting && live.Sending == 0;
                    live.Draining = again;
                }
            }
        }
        catch (Exception exception) when (exception is PromptSessionException or ObjectDisposedException or InvalidOperationException or NotSupportedException or IOException)
        {
            lock (live.Sync)
            {
                live.Failed = true;
                live.Error = exception.Message;
                live.Pending.Clear();
                live.Steered.Clear();
                live.Expecting = false;
                live.Draining = false;
                SetWorking(id, live, false);
            }

            events.Publish(new RemoteEvent { Kind = RemoteEventKind.Failed, WorkspaceId = id, Time = DateTimeOffset.UtcNow, Error = exception.Message });
        }
    }

    private async Task<List<(string Text, PromptSendOptions Options)>> Unanswered(IPromptSession session, List<(string Text, PromptSendOptions Options)> steered)
    {
        List<(string Text, PromptSendOptions Options)> open = [.. steered];
        List<(string Text, PromptSendOptions Options)> missed = [];
        bool acted = false;
        int read = 0;

        try
        {
            await foreach (PromptHistoryEntry entry in session.GetHistory())
            {
                if (open.Count == 0)
                {
                    break;
                }

                if (++read > historyScan)
                {
                    open.Clear();
                    break;
                }

                if (entry.Event is PromptInputEvent input)
                {
                    if (input.Text.StartsWith(reminderMarker, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int found = open.FindIndex(item => input.Text.Contains(item.Text.Trim(), StringComparison.Ordinal));

                    if (found < 0)
                    {
                        break;
                    }

                    if (!acted)
                    {
                        missed.Add(open[found]);
                    }

                    open.RemoveAt(found);
                }
                else if (entry.Event is PromptMessageEvent or PromptToolCallEvent)
                {
                    acted = true;
                }
            }
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException or ObjectDisposedException)
        {
            open.Clear();
        }

        missed.AddRange(open);
        return missed;
    }

    private void Reconcile(Guid id, Live live, IPromptSession session)
    {
        if (!ReferenceEquals(live.Session, session) || live.Expecting || live.Sending > 0 || session.State != PromptSessionState.Waiting)
        {
            return;
        }

        if (live.Pending.Count > 0 || live.Steered.Count > 0)
        {
            if (!live.Draining)
            {
                live.Draining = true;
                _ = Drain(id, live, session);
            }

            return;
        }

        Finish(id, live);
        Expire(id, live);
    }

    private void Sync(Guid id, Live live, IPromptSession session, PromptSessionState state)
    {
        if (!ReferenceEquals(live.Session, session))
        {
            return;
        }

        if (state != PromptSessionState.Waiting)
        {
            live.Expecting = false;
            SetWorking(id, live, true);
        }
        else
        {
            Reconcile(id, live, session);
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
                live.Reply = null;
                completion?.Invoke()?.Began(id, live.Asked);
                live.Asked = null;
            }
            else
            {
                EndThought(id, live);
                live.Given.Clear();

                if (activity.Get(id) == WorkspaceState.Working)
                {
                    snapshots.Discard(id);
                }

                // Told while the workspace is still taken, so what commits the changes goes straight on from the work.
                if (completion?.Invoke()?.Complete(id, new WorkResult(live.Produced, live.Failed || !live.Stopped && !live.Produced, live.Stopped, live.Error, live.Reply)) != true)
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

    private void StopIdle(Live live)
    {
        live.Idle?.Cancel();
        live.Idle?.Dispose();
        live.Idle = null;
    }

    private void Expire(Guid id, Live live)
    {
        StopIdle(live);
        CancellationTokenSource idle = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        live.Idle = idle;
        _ = Task.Delay(idleTimeout, idle.Token).ContinueWith(task => task.IsCompletedSuccessfully ? Release(id) : Task.CompletedTask, TaskScheduler.Default);
    }

    private sealed class Watcher(Action<PromptEvent> next) : IObserver<PromptEvent>
    {
        public void OnNext(PromptEvent value)
        {
            try
            {
                next(value);
            }
            catch (Exception)
            {
                // Live AI drops a watcher that throws, which would leave the workspace working for good.
            }
        }

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }
    }

    private sealed class Tally
    {
        public ConcurrentDictionary<string, byte> Running { get; } = new();

        public int Count => Running.Count;
    }

    private sealed class Live
    {
        public Lock Sync { get; } = new();

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public IPromptSession? Session { get; set; }

        public IDisposable? Watch { get; set; }

        public bool Held { get; set; }

        public bool ShowWork { get; set; }

        public Lock Stream { get; } = new();

        public StringBuilder Partial { get; } = new();

        public bool Streaming { get; set; }

        public Task Writing { get; set; } = Task.CompletedTask;

        public Queue<(string Text, PromptSendOptions Options, RunChoice Run)> Pending { get; } = new();

        public bool Draining { get; set; }

        public int Epoch { get; set; }

        public int Sending { get; set; }

        public List<(string Text, PromptSendOptions Options)> Steered { get; } = [];

        public HashSet<string> Withdrawn { get; } = [];

        public List<string> Given { get; } = [];

        public Dictionary<string, List<IDisposable>> Grants { get; } = [];

        public IPromptSession? GrantedTo { get; set; }

        public Tally Tally { get; set; } = new();

        public bool Working { get; set; }

        public bool Produced { get; set; }

        public bool Stopped { get; set; }

        public bool Failed { get; set; }

        public string? Error { get; set; }

        public string? Reply { get; set; }

        public string? Asked { get; set; }

        public StringBuilder Thought { get; } = new();

        public DateTimeOffset ThoughtStart { get; set; }

        public bool PartialThought { get; set; }

        public ConcurrentDictionary<string, string> Calls { get; } = new();

        public bool Expecting { get; set; }

        public CancellationTokenSource? Idle { get; set; }
    }
}
