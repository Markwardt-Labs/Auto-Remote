namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps which workspaces finished working and have not been looked at since, which every client shows until one of them opens the workspace. A workspace has finished once its AI worked, in any of its sessions, and nothing of it works or is to run by itself any more, as for the notification that it is ready: a queued input, a retry, a loop that goes on or a pause at the usage limit means it is not over. Work that waits because the user stopped it is over. Git work alone, which clients also start by themselves, does not count. What is kept survives a restart of the server.
/// </summary>
internal interface IFinishedWork
{
    /// <summary>
    /// Reads what was kept and starts to look for work that is over.
    /// </summary>
    /// <param name="dataFolder">The data folder of the server, where it is kept from now on.</param>
    /// <param name="cancellation">Ends the looking when cancelled, as the server stopping does.</param>
    /// <returns>A task that completes once what was kept is read.</returns>
    Task Open(string dataFolder, CancellationToken cancellation);

    /// <summary>
    /// Lists the workspaces that finished and have not been opened since.
    /// </summary>
    /// <returns>The workspaces, the one that finished last first.</returns>
    IReadOnlyList<FinishedWorkspace> List();

    /// <summary>
    /// Takes note that a client has a workspace on screen, so it no longer shows as finished anywhere. One whose work is not over yet still shows as finished once it is.
    /// </summary>
    /// <param name="id">The identifier of the workspace or of a side session of it.</param>
    void Opened(Guid id);

    /// <summary>
    /// Waits until every write asked for so far is done.
    /// </summary>
    /// <returns>A task that completes then.</returns>
    Task Flush();
}

/// <inheritdoc />
internal sealed class FinishedWork : IFinishedWork
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FinishedWork" /> class, which takes note of work from then on, also of what is restored before it is opened.
    /// </summary>
    /// <param name="workspaces">Knows the workspaces and their side sessions.</param>
    /// <param name="agenda">Tells what a session is still to run by itself.</param>
    /// <param name="activity">Tells whether a session is busy.</param>
    /// <param name="loops">Tells whether a loop runs in a session.</param>
    /// <param name="guard">Tells whether a session is paused at the usage limit.</param>
    /// <param name="events">Tells of work, and clients of what finished.</param>
    /// <param name="log">Takes what could not be read or written, if there is a log.</param>
    /// <param name="interval">How often work that may be over is looked at, besides whenever a session becomes ready.</param>
    public FinishedWork(IWorkspaceManager workspaces, IAgendaService agenda, IWorkspaceActivity activity, IWorkspaceLoops loops, IWindowGuard guard, IEventHub events, ILog? log = null, TimeSpan? interval = null)
    {
        this.workspaces = workspaces;
        this.agenda = agenda;
        this.activity = activity;
        this.loops = loops;
        this.guard = guard;
        this.events = events;
        this.log = log;
        every = interval ?? TimeSpan.FromMilliseconds(500);
        events.Subscribe(Follow);
    }

    private readonly IWorkspaceManager workspaces;

    private readonly IAgendaService agenda;

    private readonly IWorkspaceActivity activity;

    private readonly IWorkspaceLoops loops;

    private readonly IWindowGuard guard;

    private readonly IEventHub events;

    private readonly ILog? log;

    private readonly TimeSpan every;

    private readonly Lock gate = new();

    private readonly SemaphoreSlim signal = new(0, 1);

    private readonly IStoredFile file = new StoredFile([], true);

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // The workspaces whose AI worked and whose work is not over yet, each with a number that changes whenever its AI takes up work again.
    private readonly Dictionary<Guid, long> worked = [];

    private readonly Dictionary<Guid, DateTimeOffset> finished = [];

    private long turn;

    private string? path;

    private Task last = Task.CompletedTask;

    private CancellationToken stopping;

    /// <inheritdoc />
    public async Task Open(string dataFolder, CancellationToken cancellation)
    {
        stopping = cancellation;
        string kept = Path.Combine(dataFolder, "finished.json");
        Content? stored = null;

        try
        {
            stored = (await file.Read(kept, cancellation))?.Deserialize<Content>(options);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException and not NewerFileException or UnauthorizedAccessException)
        {
            log?.Write($"Which workspaces had finished could not be read: {exception.Message}");
        }

        lock (gate)
        {
            // What was heard of since the server started is newer than what was kept.
            foreach ((Guid id, DateTimeOffset at) in stored?.Finished ?? [])
            {
                if (!worked.ContainsKey(id))
                {
                    finished.TryAdd(id, at);
                }
            }

            foreach (Guid id in stored?.Working ?? [])
            {
                worked.TryAdd(id, ++turn);
            }

            path = kept;
            Keep();
        }

        _ = Watch(cancellation);
    }

    /// <inheritdoc />
    public IReadOnlyList<FinishedWorkspace> List()
    {
        lock (gate)
        {
            return [.. finished.OrderByDescending(entry => entry.Value).Select(entry => new FinishedWorkspace { WorkspaceId = entry.Key, At = entry.Value })];
        }
    }

    /// <inheritdoc />
    public void Opened(Guid id)
    {
        Guid main = Main(id);

        lock (gate)
        {
            if (finished.Remove(main))
            {
                Tell(main, null);
                Keep();
            }
        }
    }

    /// <inheritdoc />
    public Task Flush()
    {
        lock (gate)
        {
            return last;
        }
    }

    private Guid Main(Guid id) => workspaces.GetSide(id)?.ParentId ?? id;

    // Called while the one who publishes may hold locks of its own, so nothing here asks anyone else for anything that needs a lock.
    private void Follow(RemoteEvent remoteEvent)
    {
        if (remoteEvent is { Kind: RemoteEventKind.WorkingChanged, Working: true })
        {
            Guid main = Main(remoteEvent.WorkspaceId);

            lock (gate)
            {
                bool isNew = !worked.ContainsKey(main);
                worked[main] = ++turn;

                if (finished.Remove(main))
                {
                    Tell(main, null);
                }

                if (isNew)
                {
                    Keep();
                }
            }
        }
        else if (remoteEvent is { Kind: RemoteEventKind.StateChanged, State: WorkspaceState.Ready })
        {
            Wake();
        }
    }

    private void Wake()
    {
        lock (gate)
        {
            if (signal.CurrentCount == 0)
            {
                signal.Release();
            }
        }
    }

    // Called with the lock held, so the changes leave in the order they were made.
    private void Tell(Guid id, DateTimeOffset? at) => events.Publish(new RemoteEvent { Kind = RemoteEventKind.FinishedChanged, WorkspaceId = id, Time = at });

    // Called with the lock held. Writes follow one another in the order of the changes, without holding up whoever made them.
    private void Keep()
    {
        if (path is not { } target)
        {
            return;
        }

        Content content = new() { Finished = new(finished), Working = [.. worked.Keys] };
        last = Write(last, target, content);
    }

    private async Task Write(Task previous, string target, Content content)
    {
        // A write that failed must not keep every later one from happening.
        await previous.ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.SuppressThrowing);

        try
        {
            await file.Write(target, JsonSerializer.SerializeToNode(content, options)!.AsObject(), CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log?.Write($"Which workspaces have finished could not be written: {exception.Message}");
        }
    }

    private async Task Watch(CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                await signal.WaitAsync(every, cancellation);
                await Look(cancellation);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task Look(CancellationToken cancellation)
    {
        List<KeyValuePair<Guid, long>> candidates;

        lock (gate)
        {
            candidates = [.. worked];
        }

        foreach ((Guid id, long seen) in candidates)
        {
            bool? over;

            try
            {
                over = await IsOver(id, cancellation);
            }
            // Whatever went wrong, it is looked at again, and the others are not held up.
            catch (Exception exception) when (exception is not (OutOfMemoryException or OperationCanceledException))
            {
                log?.Write($"Whether the work of a workspace is over could not be told: {exception.Message}");
                continue;
            }

            if (over == false)
            {
                continue;
            }

            lock (gate)
            {
                // The AI may have taken up work again while this was looked at, and a server that is stopping ends work that goes on after it.
                if (stopping.IsCancellationRequested || !worked.TryGetValue(id, out long now) || now != seen)
                {
                    continue;
                }

                worked.Remove(id);

                if (over == true)
                {
                    finished[id] = DateTimeOffset.UtcNow;
                    Tell(id, finished[id]);
                }

                Keep();
            }
        }
    }

    // Null for a workspace that is gone.
    private async Task<bool?> IsOver(Guid id, CancellationToken cancellation)
    {
        if ((await workspaces.All(cancellation)).All(workspace => workspace.Id != id))
        {
            return null;
        }

        foreach (Guid session in workspaces.Sides(id).Select(side => side.Id).Prepend(id))
        {
            if (activity.Get(session) != WorkspaceState.Ready || guard.Get(session) is not null)
            {
                return false;
            }

            Agenda next = await agenda.Get(session, cancellation);

            if (next.IsPending || loops.Get(session) is not null && !next.IsStopped)
            {
                return false;
            }
        }

        return true;
    }

    private sealed record Content
    {
        public Dictionary<Guid, DateTimeOffset> Finished { get; init; } = [];

        public IReadOnlyList<Guid> Working { get; init; } = [];
    }
}
