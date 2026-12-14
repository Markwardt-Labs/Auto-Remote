namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Pauses the AI work of every workspace so that the server can be updated, and tells it to resume once the server is back. What is paused is kept on disk, which carries it over the restart.
/// </summary>
internal interface IUpdatePause
{
    /// <summary>
    /// Gets a value indicating whether an update is under way, so nothing new is to start.
    /// </summary>
    bool IsHolding { get; }

    /// <summary>
    /// Checks whether the work of a workspace is paused for an update and still to be resumed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    bool IsSuspended(Guid id);

    /// <summary>
    /// Reads what an update left paused.
    /// </summary>
    /// <param name="dataFolder">The data folder of the server.</param>
    /// <param name="cancellation">Cancels the read, and later ends everything this does.</param>
    /// <returns>A task that completes once it is read.</returns>
    Task Open(string dataFolder, CancellationToken cancellation);

    /// <summary>
    /// Starts telling the work an update paused to resume.
    /// </summary>
    void Resume();

    /// <summary>
    /// Holds everything that runs by itself, tells every working AI to pause and waits until no workspace is busy, or until it waited as long as it does.
    /// </summary>
    /// <returns>A task that completes once the server can be shut down.</returns>
    /// <exception cref="OperationCanceledException">The server is shutting down.</exception>
    Task Pause();
}

/// <inheritdoc />
internal sealed class UpdatePause(IWorkspaceManager workspaces, IPromptService prompts, IWorkQueue queue, IWorkspaceActivity activity, IWindowGuard guard, Func<IFollowUps> following, IEventHub events, ILog log, Func<Guid, bool>? delegated = null) : IUpdatePause
{
    // Those told to pause by the update under way.
    private readonly ConcurrentDictionary<Guid, byte> told = new();

    // Those an earlier run of the server paused, which are to be told to resume.
    private readonly ConcurrentDictionary<Guid, byte> pending = new();

    private readonly SemaphoreSlim saving = new(1, 1);

    private readonly IStoredFile file = new StoredFile([]);

    private readonly string listName = "workspaces";

    private readonly string pausePrompt = "pause current work";

    private readonly string resumePrompt = "resume unfinished work";

    private volatile bool holding;

    private Task? goingOn;

    private string? path;

    private CancellationToken stopping;

    private IDisposable? subscription;

    /// <inheritdoc />
    public bool IsHolding => holding;

    /// <summary>
    /// Gets how often the workspaces are looked at while they pause or wait to resume.
    /// </summary>
    internal TimeSpan CheckEvery { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets how long an update waits at most for the work to pause, so that an AI that does not stop cannot hold it back for good.
    /// </summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(30);

    /// <inheritdoc />
    public bool IsSuspended(Guid id) => told.ContainsKey(id) || pending.ContainsKey(id);

    /// <inheritdoc />
    public async Task Open(string dataFolder, CancellationToken cancellation)
    {
        stopping = cancellation;
        path = Path.Combine(dataFolder, "update-pause.json");
        subscription?.Dispose();
        subscription = events.Subscribe(Follow);

        try
        {
            if ((await file.Read(path, cancellation))?[listName] is JsonArray stored)
            {
                foreach (JsonNode? node in stored)
                {
                    if (Guid.TryParse(node?.ToString(), out Guid id))
                    {
                        pending[id] = 0;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException and not NewerFileException or UnauthorizedAccessException)
        {
            log.Write($"What the update paused could not be read: {exception.Message}");
        }
    }

    /// <inheritdoc />
    public void Resume()
    {
        if (goingOn is null or { IsCompleted: true })
        {
            goingOn = GoOn();
        }
    }

    /// <inheritdoc />
    public async Task Pause()
    {
        holding = true;
        queue.Suspend();

        try
        {
            await WaitForPause();
        }
        catch (Exception) when (!stopping.IsCancellationRequested)
        {
            // There is no update after all, so what was told to pause is told to resume.
            Release();
            throw;
        }
    }

    private void Release()
    {
        foreach (Guid id in told.Keys)
        {
            pending[id] = 0;
        }

        told.Clear();
        holding = false;
        queue.Resume();
        Resume();
    }

    private async Task WaitForPause()
    {
        log.Write("Pausing the AI work for the update");
        DateTimeOffset deadline = DateTimeOffset.UtcNow + Patience;
        int quiet = 0;

        // Looked at twice in a row, since work that was already on its way can arrive a moment later.
        while (quiet < 2)
        {
            bool busy = false;
            IReadOnlyList<Guid> all = await All();

            foreach (Guid id in all)
            {
                if (activity.Get(id) == WorkspaceState.Working && !told.ContainsKey(id))
                {
                    await Tell(id);
                }

                busy |= activity.Get(id) != WorkspaceState.Ready || prompts.IsBusy(id) || queue.IsStarting(id);
            }

            quiet = busy ? 0 : quiet + 1;
            // Written as it goes, so a server that ends meanwhile still resumes what had paused.
            await Save(all.Where(IsPaused));

            if (busy && DateTimeOffset.UtcNow >= deadline)
            {
                log.Write("Some work did not pause in time, so it is taken up again as after any restart");
                return;
            }

            if (quiet < 2)
            {
                await Task.Delay(CheckEvery, stopping);
            }
        }

        log.Write("The AI work is paused");
    }

    // Work that ended its turn and waits to be resumed: paused for this update, left by an earlier one or paused at the usage limit. A bring-in is not among it, since whoever asks for it asks again after a restart.
    private bool IsPaused(Guid id)
        => following().Describe(id) is { Step: { IsSuspended: true, Source: not ActivitySource.BringIn } } state
            && (IsSuspended(id) || !state.IsStopped && guard.IsSuspended(id));

    private async Task<IReadOnlyList<Guid>> All()
    {
        IReadOnlyList<WorkspaceInfo> known = await workspaces.All(stopping);
        return [.. known.Select(workspace => workspace.Id).Concat(workspaces.Sides().Select(side => side.Id)).Distinct()];
    }

    private async Task Tell(Guid id)
    {
        // Marked before it is told, so its work is not taken for over however soon it ends.
        told[id] = 0;

        prompts.KeepRun(id, pausePrompt);
        prompts.ShowAs(id, pausePrompt, () => following().Mark(id, false, "Paused automatically for a server update."));

        try
        {
            await prompts.Prompt(id, pausePrompt, false, stopping);
        }
        catch (Exception exception) when (exception is RequestException or IOException)
        {
            prompts.Forget(id, pausePrompt);
            told.TryRemove(id, out _);
            log.Write($"A workspace could not be told to pause: {exception.Message}");
        }
    }

    private async Task GoOn()
    {
        try
        {
            while (!pending.IsEmpty && !stopping.IsCancellationRequested)
            {
                foreach (Guid id in pending.Keys)
                {
                    if (!holding)
                    {
                        await GoOn(id);
                    }
                }

                await Task.Delay(CheckEvery, stopping);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task GoOn(Guid id)
    {
        WorkspaceInfo workspace;

        try
        {
            workspace = await workspaces.Get(id, stopping);
        }
        catch (RequestException)
        {
            await Drop(id);
            return;
        }

        // It was stopped or cancelled, or other work took it up.
        if (following().Describe(id).Step is not { IsSuspended: true })
        {
            await Drop(id);
            return;
        }

        if (activity.Get(id) != WorkspaceState.Ready || prompts.IsBusy(id) || queue.Get(id) is not null || queue.IsStarting(id) || await guard.Hold(id, workspace.Service, stopping))
        {
            return;
        }

        prompts.KeepRun(id, resumePrompt);
        prompts.ShowAs(id, resumePrompt, () => following().Mark(id, true, "Resumed automatically after the server update."));

        try
        {
            // Work of the local AI takes its turn like any other.
            if (workspace.Service == AiService.Local)
            {
                await queue.SubmitWhenFree(id, resumePrompt, delegated?.Invoke(id) == true ? WorkSource.Delegated : WorkSource.Direct, () => { }, stopping);
            }
            else
            {
                await prompts.Prompt(id, resumePrompt, true, stopping);
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException)
        {
            prompts.Forget(id, resumePrompt);
            log.Write($"A workspace could not be told to resume, and is told again: {exception.Message}");
        }
    }

    // Work that was stopped, or taken up again, waits for nothing any more. The latter is told once whoever follows the work knows it resumed.
    private void Follow(RemoteEvent remoteEvent)
    {
        if (remoteEvent is { Kind: RemoteEventKind.StateChanged, State: WorkspaceState.Stopping or WorkspaceState.Canceling })
        {
            told.TryRemove(remoteEvent.WorkspaceId, out _);
            _ = Drop(remoteEvent.WorkspaceId);
        }
        else if (remoteEvent is { Kind: RemoteEventKind.WorkingChanged, Working: true } && pending.ContainsKey(remoteEvent.WorkspaceId) && activity.Get(remoteEvent.WorkspaceId) == WorkspaceState.Working)
        {
            _ = Drop(remoteEvent.WorkspaceId);
        }
    }

    private async Task Drop(Guid id)
    {
        if (pending.TryRemove(id, out _) && !holding)
        {
            await Save(pending.Keys);
        }
    }

    private async Task Save(IEnumerable<Guid> ids)
    {
        await saving.WaitAsync(CancellationToken.None);

        try
        {
            JsonObject content = new() { [listName] = new JsonArray([.. ids.Order().Select(id => (JsonNode?)JsonValue.Create(id.ToString()))]) };
            await file.Write(path!, content, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Write($"What the update paused could not be written: {exception.Message}");
        }
        finally
        {
            saving.Release();
        }
    }
}
