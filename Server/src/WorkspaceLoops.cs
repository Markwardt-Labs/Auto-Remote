namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Runs loops of the AI: a prompt sent over and over on an interval until a condition ends the loop or it is cancelled. A run is an ordinary prompt, sent once the workspace is free, so it takes part in everything a prompt does.
/// </summary>
internal interface IWorkspaceLoops
{
    /// <summary>
    /// Restores the loops that ran when the server stopped, which go on where they were.
    /// </summary>
    /// <param name="dataFolder">The data folder of the server, where the loops are kept from now on.</param>
    /// <param name="cancellation">Cancels the read; cancelling it later keeps what is kept for the next start.</param>
    /// <returns>A task that completes once they are restored.</returns>
    Task Open(string dataFolder, CancellationToken cancellation);

    /// <summary>
    /// Checks that a loop could be started with some settings, without starting one.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="settings">What the loop would run with.</param>
    /// <param name="cancellation">Cancels the check.</param>
    /// <returns>A task that completes once they are checked.</returns>
    /// <exception cref="RequestException">No such workspace exists, or the settings do not make a loop.</exception>
    Task Check(Guid id, LoopSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Starts a loop in a workspace and puts its next run first in the queue. A run starts as soon as the workspace and the AI are free and nothing is queued ahead of it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="settings">The prompt, the interval and the condition.</param>
    /// <param name="cancellation">Cancels the start.</param>
    /// <exception cref="RequestException">The settings are not valid, a loop already runs, the workspace is busy with something other than the AI, or the service reports no such usage window.</exception>
    Task Start(Guid id, LoopSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Changes what the loop of a workspace sends, how often and when it ends, which applies from its next run on: a run in progress goes on as it is, and one that still waits for the local AI is made anew. The loop stays the same one, with the runs it made. A way of ending that is left as it was keeps counting from where it did, and a changed one counts from now, except that a number of runs always counts the runs made. The next run is due the new interval after the start of the last, and a wait after runs that failed or could not be made ends.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="settings">The prompt, the interval and the condition as they are to be.</param>
    /// <param name="startedAt">When the loop that is meant started, so that one that took its place is left as it is, or <see langword="null" /> for whichever runs.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <exception cref="RequestException">The settings are not valid, no loop runs or the one meant ended, it made the number of runs already, or the service reports no such usage window.</exception>
    Task Update(Guid id, LoopSettings settings, DateTimeOffset? startedAt, CancellationToken cancellation);

    /// <summary>
    /// Takes the saved prompts as they are now into every loop whose prompt is made of them, which applies from its next run on as <see cref="Update" /> does. A saved prompt that is gone stays in the loop as it was.
    /// </summary>
    /// <returns>A task that completes once the loops send what the saved prompts say.</returns>
    Task FollowSavedPrompts();

    /// <summary>
    /// Cancels a workspace's loop at once without stopping the run in progress, which finishes. Does nothing when no loop runs.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>A task that completes once the loop no longer counts as running.</returns>
    Task Cancel(Guid id);

    /// <summary>
    /// Cancels the loop a client shows, as <see cref="Cancel" /> does. A loop that took its place is left running. Every client is told what runs afterwards even when nothing was cancelled, so one that shows a loop that is not there stops doing so.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="startedAt">When the loop that is meant started, or <see langword="null" /> for whichever runs.</param>
    /// <returns>A task that completes once the loop no longer counts as running.</returns>
    Task CancelShown(Guid id, DateTimeOffset? startedAt);

    /// <summary>
    /// Reads the loop that runs in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>The loop, or <see langword="null" /> when none runs.</returns>
    LoopInfo? Get(Guid id);

    /// <summary>
    /// Checks whether a run of a loop is under way in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if one is.</returns>
    bool IsRunning(Guid id);
}

/// <inheritdoc />
internal sealed class WorkspaceLoops(IWorkspaceManager workspaces, IPromptService prompts, IWorkspaceActivity activity, IUsageService usage, IEventHub events, TimeSpan? pollInterval = null, TimeSpan? windowInterval = null, IWindowGuard? guard = null, IWorkQueue? queue = null, Func<Guid, bool>? delivering = null, Func<IFollowUps?>? following = null, IWorkspaceSnapshots? snapshots = null, ICommitCredits? credits = null, ISenderScope? senders = null, ISavedInputs? inputs = null) : IWorkspaceLoops
{
    private readonly ConcurrentDictionary<Guid, LoopRun> loops = new();

    // Held while a loop is added, changed, removed or told of, so clients are told in the order in which that happens: never that a loop runs after they were told it is gone, nor what it was before after what it is.
    private readonly Lock telling = new();

    // A loop with no interval that changed no file in this many runs in a row is stopped: it has nothing left to do, and would only spend usage on runs that find so.
    private readonly int unchangedLimit = 3;

    private readonly TimeSpan poll = pollInterval ?? TimeSpan.FromMilliseconds(250);

    private readonly TimeSpan windowCheck = windowInterval ?? TimeSpan.FromMinutes(1);

    private readonly IStoredFile file = new StoredFile([], true);

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly SemaphoreSlim saving = new(1, 1);

    // Held from reading the saved prompts until a loop has what was read, so an older reading never replaces a newer one.
    private readonly SemaphoreSlim reading = new(1, 1);

    private string? path;

    private CancellationToken stopping;

    /// <inheritdoc />
    public async Task Open(string dataFolder, CancellationToken cancellation)
    {
        stopping = cancellation;
        path = Path.Combine(dataFolder, "loops.json");
        Dictionary<Guid, StoredLoop> stored = [];

        try
        {
            if (await file.Read(path, cancellation) is { } content)
            {
                stored = content.Deserialize<StoredLoops>(options)?.Loops ?? [];
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException and not NewerFileException or UnauthorizedAccessException)
        {
        }

        foreach ((Guid id, StoredLoop loop) in stored)
        {
            try
            {
                WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
                LoopRun run = new(id, await Latest(id, loop.Settings, cancellation), workspace.Service, loop.StartedAt, loop.Deadline) { Runs = loop.Runs };

                if (loop.NextRunAt is { } next)
                {
                    run.Schedule(next);
                }

                if (loops.TryAdd(id, run))
                {
                    prompts.Hold(id, true);
                    _ = Run(id, run);
                }
            }
            catch (RequestException)
            {
            }
        }

        // What the queue holds of loops that are gone goes with them.
        if (inputs is not null)
        {
            foreach (WorkspaceInfo workspace in await workspaces.All(cancellation))
            {
                await Place(workspace.Id);
            }
        }
    }

    /// <inheritdoc />
    public LoopInfo? Get(Guid id) => loops.TryGetValue(id, out LoopRun? run) ? run.Info() : null;

    /// <inheritdoc />
    public bool IsRunning(Guid id) => loops.TryGetValue(id, out LoopRun? run) && run.Running;

    /// <inheritdoc />
    public async Task Check(Guid id, LoopSettings settings, CancellationToken cancellation)
    {
        Prompt(settings);
        await Condition((await workspaces.Get(id, cancellation)).Service, settings, DateTimeOffset.UtcNow, cancellation);
    }

    /// <inheritdoc />
    public async Task Start(Guid id, LoopSettings settings, CancellationToken cancellation)
    {
        string prompt = Prompt(settings);
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset? deadline = await Condition(workspace.Service, settings, now, cancellation);

        // A commit that follows work ends by itself, and the loop's first run waits for it like for any work.
        if (activity.Get(id) is not (WorkspaceState.Ready or WorkspaceState.Working) && following?.Invoke()?.IsCommitting(id) != true)
        {
            throw new RequestException(activity.Describe(id));
        }

        LoopRun run;
        await reading.WaitAsync(cancellation);

        try
        {
            run = new(id, await Latest(id, Taken(settings, prompt), cancellation), workspace.Service, now, deadline);

            lock (telling)
            {
                if (!loops.TryAdd(id, run))
                {
                    throw new RequestException("A loop already runs in this workspace.");
                }

                prompts.Hold(id, true);
                Announce(id, run);
            }
        }
        finally
        {
            reading.Release();
        }

        await Keep();
        // Not waited for, since a loop may be started from the queue while the saved inputs are held.
        _ = Place(id);
        _ = Run(id, run);
    }

    /// <inheritdoc />
    public async Task Update(Guid id, LoopSettings settings, DateTimeOffset? startedAt, CancellationToken cancellation)
    {
        string prompt = Prompt(settings);

        if (!loops.TryGetValue(id, out LoopRun? run))
        {
            throw new RequestException("No loop runs in this workspace.");
        }

        if (startedAt is { } meant && run.StartedAt != meant)
        {
            throw new RequestException("The loop has ended.");
        }

        bool endsAsBefore = EndsAlike(run.Settings, settings);
        DateTimeOffset? deadline = endsAsBefore ? run.Deadline : await Condition(run.Service, settings, DateTimeOffset.UtcNow, cancellation);
        int made = Volatile.Read(ref run.Runs);

        // With as many as were made, a run in progress that is one of them is the last; one that still waits to start is not counted yet.
        if (!endsAsBefore && settings.Condition == LoopCondition.Runs && (settings.Runs < made || settings.Runs == made && !(run.Running && run.Counted)))
        {
            throw new RequestException($"The loop has made {made} run{(made == 1 ? string.Empty : "s")} already. Choose more than that, or cancel the loop.");
        }

        await reading.WaitAsync(cancellation);

        try
        {
            LoopSettings taken = await Latest(id, Taken(settings, prompt), cancellation);

            lock (telling)
            {
                // It may have ended while the windows were read.
                if (run.Over)
                {
                    throw new RequestException("The loop has ended.");
                }

                run.Change(taken, deadline);
                Announce(id, run);
            }
        }
        finally
        {
            reading.Release();
        }

        await Keep();
        await Place(id);
    }

    /// <inheritdoc />
    public async Task FollowSavedPrompts()
    {
        bool changed = false;
        await reading.WaitAsync();

        try
        {
            foreach ((Guid id, LoopRun run) in loops)
            {
                if (!HasSavedParts(run.Settings))
                {
                    continue;
                }

                IReadOnlyList<SavedPrompt> saved;

                try
                {
                    saved = await prompts.KeptPrompts(id, CancellationToken.None);
                }
                catch (RequestException)
                {
                    continue;
                }

                lock (telling)
                {
                    LoopSettings before = run.Settings;
                    LoopSettings latest = Latest(before, saved);

                    if (run.Over || ReferenceEquals(before, latest))
                    {
                        continue;
                    }

                    // A new name alone changes nothing about what is sent.
                    if (latest.Prompt == before.Prompt)
                    {
                        run.Rename(latest);
                    }
                    else
                    {
                        run.Change(latest, run.Deadline);
                    }

                    changed = true;
                    Announce(id, run);
                }
            }
        }
        finally
        {
            reading.Release();
        }

        if (changed)
        {
            await Keep();

            foreach (Guid id in loops.Keys)
            {
                await Place(id);
            }
        }
    }

    /// <inheritdoc />
    public async Task Cancel(Guid id)
    {
        if (loops.TryGetValue(id, out LoopRun? run))
        {
            // The workspace is going away or changing under the loop, which is no time to commit.
            End(id, run, null, false);
            await Place(id);
        }
    }

    /// <inheritdoc />
    public async Task CancelShown(Guid id, DateTimeOffset? startedAt)
    {
        lock (telling)
        {
            if (!loops.TryGetValue(id, out LoopRun? run))
            {
                events.Publish(new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = id });
            }
            else if (startedAt is { } meant && run.StartedAt != meant)
            {
                Announce(id, run);
            }
            else
            {
                End(id, run, null);
            }
        }

        await Place(id);
    }

    private string Prompt(LoopSettings settings)
    {
        string prompt = settings.Prompt?.Trim() ?? string.Empty;

        if (prompt.Length == 0)
        {
            throw new RequestException("The loop's prompt is empty.");
        }

        return settings.IntervalSeconds is < 0 or > 86400 ? throw new RequestException("The interval must be between 0 seconds and 24 hours.") : prompt;
    }

    // What the loop runs with: of the parts a client said the prompt is made of, only ones that make it are kept.
    private LoopSettings Taken(LoopSettings settings, string prompt) => settings with { Prompt = prompt, Parts = PromptPart.Kept(prompt, settings.Parts), CommitAtEnd = settings.AutoCommit && settings.CommitAtEnd };

    private bool HasSavedParts(LoopSettings settings) => settings.Parts?.Any(part => !part.IsCustom) == true;

    private async Task<LoopSettings> Latest(Guid id, LoopSettings settings, CancellationToken cancellation)
        => HasSavedParts(settings) ? Latest(settings, await prompts.KeptPrompts(id, cancellation)) : settings;

    // The parts that are saved prompts take the name and text those have now. The settings are returned as they are when nothing of that changed.
    private LoopSettings Latest(LoopSettings settings, IReadOnlyList<SavedPrompt> saved)
    {
        if (settings.Parts is not { } parts)
        {
            return settings;
        }

        List<PromptPart> latest = [.. parts.Select(part => saved.FirstOrDefault(prompt => prompt.Id == part.SavedPromptId) is { } found ? PromptPart.From(found) : part)];
        return latest.SequenceEqual(parts) ? settings : settings with { Prompt = PromptPart.Attach(PromptPart.Join(latest).Trim(), PromptPart.Split(settings.Prompt).Files), Parts = latest };
    }

    // Checks the way the loop is to end, and tells when that is for the ways that end it at a time.
    private async Task<DateTimeOffset?> Condition(AiService service, LoopSettings settings, DateTimeOffset now, CancellationToken cancellation)
    {
        DateTimeOffset? deadline = Deadline(settings, now);

        if (settings.Condition == LoopCondition.Runs && settings.Runs is not > 0)
        {
            throw new RequestException("Choose how many runs the loop makes.");
        }

        if (settings.Condition == LoopCondition.UntilWindow)
        {
            await Validate(service, settings, cancellation);
        }

        return deadline;
    }

    // Only what the way of ending goes by counts.
    private bool EndsAlike(LoopSettings first, LoopSettings second) => first.Condition == second.Condition && first.Condition switch
    {
        LoopCondition.UntilTime => first.Until == second.Until,
        LoopCondition.ForDuration => first.DurationSeconds == second.DurationSeconds,
        LoopCondition.Runs => first.Runs == second.Runs,
        LoopCondition.UntilWindow => first.Window == second.Window && first.Percent == second.Percent,
        _ => true
    };

    private DateTimeOffset? Deadline(LoopSettings settings, DateTimeOffset now)
    {
        DateTimeOffset? deadline = settings.Condition switch
        {
            LoopCondition.UntilTime => settings.Until ?? throw new RequestException("Choose when the loop ends."),
            LoopCondition.ForDuration => now + TimeSpan.FromSeconds(settings.DurationSeconds ?? throw new RequestException("Choose how long the loop runs.")),
            _ => null
        };

        if (deadline is { } end && (end <= now || end - now > TimeSpan.FromDays(24)))
        {
            throw new RequestException(settings.Condition == LoopCondition.UntilTime ? "The loop must end within the next 24 days." : "The loop must run for a time between a second and 24 days.");
        }

        return deadline;
    }

    private async Task Validate(AiService service, LoopSettings settings, CancellationToken cancellation)
    {
        string name = settings.Window ?? throw new RequestException("Choose the usage window to watch.");

        if (settings.Percent is not (> 0 and <= 100))
        {
            throw new RequestException("The share of the usage limit must be between 1 and 100.");
        }

        UsageStatus status = await usage.Get(service, cancellation);

        if (status.Windows.All(window => window.Name != name))
        {
            throw new RequestException($"{service.Label()} reports no usage window named {name}.");
        }
    }

    private async Task Run(Guid id, LoopRun run)
    {
        int unchanged = 0;
        int revision = run.Revision;

        try
        {
            // A restored loop keeps its pace.
            if (run.Next is not null && await Wait(run, () => run.Next is not { } due || DateTimeOffset.UtcNow >= due) is { } over)
            {
                End(id, run, over);
                return;
            }

            while (!run.Over)
            {
                run.LastWindowCheck = DateTimeOffset.MinValue;
                // A side session waiting to be brought in goes first, and so do a commit, work to try again and the queued inputs ahead of the run. A stopped chat and one waiting for delegated tasks wait.
                string? reason = await Wait(run, () => activity.Get(id) == WorkspaceState.Ready && !prompts.IsBusy(id) && queue?.Get(id) is null && guard?.IsPaused(id) != true && delivering?.Invoke(id) != true && !MustWait(id) && inputs?.IsAhead(id) != true);

                if (run.Over || reason is not null)
                {
                    End(id, run, reason);
                    return;
                }

                if (run.Settings.Condition == LoopCondition.Runs && run.Runs >= run.Settings.Runs)
                {
                    End(id, run, "The loop made all its runs.");
                    return;
                }

                if (guard is not null && await guard.Hold(id, run.Service, CancellationToken.None, run.Settings.Prompt))
                {
                    await Task.Delay(poll);
                    continue;
                }

                if (run.Over)
                {
                    return;
                }

                // An input may have been moved ahead of the run while the usage limit was asked about.
                if (inputs?.IsAhead(id) == true)
                {
                    continue;
                }

                revision = run.Revision;

                // Said before the prompt is sent, so nobody takes the work it starts for other work.
                Turn(id, run, true);
                LoopSettings sent = run.Settings;
                string? before = sent.IntervalSeconds == 0 ? await Fingerprint(id) : null;
                // A run is from whoever set the loop.
                IReadOnlyList<Contributor> setBy = [new Contributor { Guest = credits?.LoopSender(id) }];
                WorkStep step = new() { Source = ActivitySource.Loop, Text = sent.Prompt, Commit = sent.AutoCommit && !sent.CommitAtEnd ? true : null, Sender = setBy.Label };
                TaskCompletionSource<WorkEnd> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
                IFollowUps? followed = following?.Invoke();

                // Work that is still on its way to the workspace would be left unfollowed if the run were sent over it.
                if (followed?.TryExpect(id, step, end => ended.TrySetResult(end)) == false)
                {
                    Turn(id, run, false);
                    await Task.Delay(poll);
                    continue;
                }

                // It may have been cancelled while it was said to send.
                if (run.Over)
                {
                    followed?.NotSent(id, step.Id);
                    return;
                }

                WorkTicket? ticket = null;
                bool yielded = false;
                bool began = true;
                IReadOnlyList<Guid> tickets = [];

                try
                {
                    // Recorded before the run is sent, so that what it changes is seen to be changed.
                    tickets = credits is null ? [] : await credits.Run(id);
                    using IDisposable? from = senders?.As(setBy);

                    if (queue is null)
                    {
                        await prompts.Prompt(id, sent.Prompt, true, CancellationToken.None);
                    }
                    else
                    {
                        ticket = await queue.Submit(id, sent.Prompt, WorkSource.Loop, CancellationToken.None);
                    }

                    followed?.Sent(id, step.Id);

                    // Cancelled while the run was on its way. One that came to wait in the line was not there yet to be taken out of it, and would be sent later.
                    if (run.Over)
                    {
                        if (ticket is { Queued: true })
                        {
                            await queue!.CancelLoop(id);

                            // A run that was taken out of the line before it was said to be sent has nothing left to tell that its work will not come.
                            if (ticket.Started is { IsCompletedSuccessfully: true, Result: false })
                            {
                                followed?.NotSent(id, step.Id);
                            }
                        }

                        else if (run.CommitsAtEnd)
                        {
                            // It was cancelled while the run was on its way, which is under way all the same and part of what the loop commits.
                            followed?.CommitLoop(id);
                        }

                        return;
                    }

                    if (ticket is { Queued: true })
                    {
                        reason = await Wait(run, () => ticket.Started.IsCompleted || GoesFirst(id) || delivering?.Invoke(id) == true || IsOutdated(run, sent));

                        if (run.Over || reason is not null)
                        {
                            End(id, run, reason);
                            return;
                        }

                        if (!ticket.Started.IsCompleted)
                        {
                            // The run gives up its place in the line, and takes a new one once what goes first is done, or with what the loop was changed to send.
                            await queue!.YieldLoop(id);
                            yielded = ticket.Started.IsCompleted;

                            // A user's message that joined the waiting run keeps its place, and the run goes with it.
                            if (!yielded)
                            {
                                reason = await Wait(run, () => ticket.Started.IsCompleted);

                                if (run.Over || reason is not null)
                                {
                                    End(id, run, reason);
                                    return;
                                }
                            }
                        }

                        began = await ticket.Started;

                        // It may have been cancelled meanwhile, and one that was is not said to run.
                        if (run.Over)
                        {
                            if (began && run.CommitsAtEnd)
                            {
                                followed?.CommitLoop(id);
                            }

                            return;
                        }
                    }
                }
                catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
                {
                    followed?.NotSent(id, step.Id);

                    if (credits is not null)
                    {
                        await credits.Withdraw(id, tickets);
                    }

                    if (run.Over)
                    {
                        return;
                    }

                    // The loop does not end over a run that could not start: the work is paused, and it makes the run once resumed.
                    if (activity.Get(id) == WorkspaceState.Ready && !prompts.IsBusy(id) && followed is not null)
                    {
                        events.Publish(new RemoteEvent { Kind = RemoteEventKind.Failed, WorkspaceId = id, Time = DateTimeOffset.UtcNow, Error = $"A run of the loop could not be made, so the work is paused: {exception.Message}" });
                        followed.Halt(id, exception.Message);
                    }

                    Turn(id, run, false);
                    await Task.Delay(poll);
                    continue;
                }

                if (!began)
                {
                    followed?.NotSent(id, step.Id);

                    if (yielded)
                    {
                        Turn(id, run, false);
                        continue;
                    }

                    End(id, run, "The loop stopped: its waiting run was cancelled.");
                    return;
                }

                DateTimeOffset started = DateTimeOffset.UtcNow;
                run.Schedule(started + TimeSpan.FromSeconds(run.Settings.IntervalSeconds));
                Interlocked.Increment(ref run.Runs);
                run.Counted = true;
                Announce(id, run);
                await Keep();
                await Place(id);
                int gone = 0;

                // The run is over once what follows the work says so, which is after its commit.
                reason = await Wait(run, () => !prompts.IsBusy(id) && activity.Get(id) == WorkspaceState.Ready && (followed is null || ended.Task.IsCompleted || (gone = IsFollowed(followed, id, step.Id) ? 0 : gone + 1) > 3));

                if (run.Over)
                {
                    return;
                }

                if (reason is not null)
                {
                    End(id, run, reason);
                    return;
                }

                if (ended.Task.IsCompleted && (await ended.Task).CouldNotRun)
                {
                    // The error paused the work, so the run is made once that is resumed.
                    run.Counted = false;
                    Interlocked.Decrement(ref run.Runs);
                    Turn(id, run, false);
                    await Place(id);
                    await Task.Delay(poll);
                    continue;
                }

                if (run.Settings.Condition == LoopCondition.Runs && run.Runs >= run.Settings.Runs)
                {
                    End(id, run, "The loop made all its runs.");
                    return;
                }

                unchanged = before is not null && revision == run.Revision && run.Settings.IntervalSeconds == 0 && ended.Task.IsCompleted && (await ended.Task).Outcome is ActivityOutcome.Done or ActivityOutcome.Unfinished && await Fingerprint(id) == before ? unchanged + 1 : 0;

                if (unchanged >= unchangedLimit)
                {
                    if (End(id, run, null))
                    {
                        prompts.NoteNotice(id, $"The loop was automatically stopped: its last {unchanged} runs changed nothing and it has no interval.");
                    }

                    return;
                }

                Turn(id, run, false);
                // The interval is read as it goes, since it may be changed while it is waited out.
                reason = await Wait(run, () => DateTimeOffset.UtcNow - started >= TimeSpan.FromSeconds(run.Settings.IntervalSeconds));

                if (reason is not null)
                {
                    End(id, run, reason);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            End(id, run, $"The loop stopped: {exception.Message}", false);
        }
    }

    private bool IsOutdated(LoopRun run, LoopSettings sent) => run.Settings.Prompt != sent.Prompt || run.Settings.AutoCommit != sent.AutoCommit || run.Settings.CommitAtEnd != sent.CommitAtEnd;

    private bool GoesFirst(Guid id) => following?.Invoke()?.GoesFirst(id) == true;

    private bool MustWait(Guid id) => following?.Invoke() is { } followed && (followed.GoesFirst(id) || followed.IsWaiting(id));

    private bool IsFollowed(IFollowUps followed, Guid id, Guid stepId)
    {
        FollowState state = followed.Describe(id);
        return state.IsCommitting || state.Step?.Id == stepId || state.Retry?.Id == stepId;
    }

    private void Turn(Guid id, LoopRun run, bool running)
    {
        if (running)
        {
            run.Counted = false;
        }

        run.Running = running;
        Announce(id, run);
    }

    // Tells every client what the loop is now, unless it has ended, of which they were told already.
    private void Announce(Guid id, LoopRun run)
    {
        lock (telling)
        {
            if (!run.Over)
            {
                events.Publish(new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = id, Loop = run.Info() });
            }
        }
    }

    private async Task Keep()
    {
        // Once the server is stopping, what is kept stays as it is for the next start.
        if (path is null || stopping.IsCancellationRequested)
        {
            return;
        }

        await saving.WaitAsync();

        try
        {
            StoredLoops stored = new() { Loops = loops.ToDictionary(pair => pair.Key, pair => pair.Value.Store()) };
            await file.Write(path, JsonSerializer.SerializeToNode(stored, options)!.AsObject(), CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            saving.Release();
        }
    }

    private async Task<string?> Wait(LoopRun run, Func<bool> done)
    {
        while (!run.Over)
        {
            stopping.ThrowIfCancellationRequested();

            if (await Ended(run) is { } reason)
            {
                return reason;
            }

            if (done())
            {
                return null;
            }

            await Task.Delay(poll);
        }

        return null;
    }

    private async Task<string?> Ended(LoopRun run)
    {
        // A loop that waits out a pause before its first run has not begun: the full window does not end it, and the time it is to run for starts after the pause.
        if (Volatile.Read(ref run.Runs) == 0 && run.Settings.Condition != LoopCondition.UntilTime && guard?.IsPaused(run.WorkspaceId) == true)
        {
            run.Postpone(DateTimeOffset.UtcNow);
            return null;
        }

        if (run.Deadline is { } deadline && DateTimeOffset.UtcNow >= deadline)
        {
            return run.Settings.Condition == LoopCondition.UntilTime ? "The loop reached its end time." : "The loop ran for the time it was given.";
        }

        if (run.Settings.Condition != LoopCondition.UntilWindow || DateTimeOffset.UtcNow - run.LastWindowCheck < windowCheck)
        {
            return null;
        }

        run.LastWindowCheck = DateTimeOffset.UtcNow;

        try
        {
            UsageStatus status = await usage.Get(run.Service, CancellationToken.None);
            return status.Windows.Any(window => window.Name == run.Settings.Window && window.PercentUsed >= run.Settings.Percent) ? $"{run.Settings.Window} reached {run.Settings.Percent:0.#}% of its limit, so the loop ended." : null;
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException)
        {
            return null;
        }
    }

    private async Task<string?> Fingerprint(Guid id) => snapshots is null ? null : await snapshots.Fingerprint(await workspaces.Get(id, CancellationToken.None), CancellationToken.None);

    private bool End(Guid id, LoopRun run, string? reason, bool commit = true)
    {
        lock (telling)
        {
            if (!loops.TryGetValue(id, out LoopRun? current) || current != run)
            {
                return false;
            }

            run.CommitsAtEnd = commit && run.Settings is { AutoCommit: true, CommitAtEnd: true };

            // Asked for while the loop still holds the workspace, so no queued input gets in ahead of the commit. A loop that made no run has nothing of its own to commit.
            if (run.CommitsAtEnd && run.Runs > 0)
            {
                following?.Invoke()?.CommitLoop(id);
            }

            loops.TryRemove(id, out _);
            run.Over = true;
            _ = Keep();
            _ = queue?.CancelLoop(id);
            prompts.Hold(id, false);
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = id, Text = reason });
            _ = Place(id);
            return true;
        }
    }

    // Keeps the entry of the next run in the queue as the loop is by the time it is written, whoever asked last.
    private async Task Place(Guid id)
    {
        if (inputs is null || stopping.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await inputs.PlaceLoop(id, () => NextRun(id), CancellationToken.None);
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
        }
    }

    // Null when no loop runs, or the last of the runs it is to make has started.
    private SavedInput? NextRun(Guid id)
    {
        if (!loops.TryGetValue(id, out LoopRun? run))
        {
            return null;
        }

        LoopSettings settings = run.Settings;
        return settings.Condition == LoopCondition.Runs && Volatile.Read(ref run.Runs) >= settings.Runs
            ? null
            : new SavedInput { Id = Guid.NewGuid(), Text = settings.Prompt, Time = run.StartedAt, AutoCommit = settings.AutoCommit, Parts = settings.Parts, Repeat = settings, Sender = credits?.LoopSender(id) };
    }

    private sealed class LoopRun(Guid workspaceId, LoopSettings initial, AiService service, DateTimeOffset startedAt, DateTimeOffset? deadline)
    {
        private DateTimeOffset? nextRunAt;

        private volatile LoopSettings settings = initial;

        public int Runs;

        // Counts the times the settings were changed.
        public volatile int Revision;

        public volatile bool Over;

        public volatile bool Running;

        // Whether the run under way is among the runs made, which it is once it has started.
        public volatile bool Counted;

        // Whether the loop ended in a way that commits what it changed.
        public volatile bool CommitsAtEnd;

        public LoopSettings Settings => settings;

        public AiService Service { get; } = service;

        public DateTimeOffset StartedAt { get; } = startedAt;

        public DateTimeOffset? Deadline { get; private set; } = deadline;

        public DateTimeOffset LastWindowCheck { get; set; } = DateTimeOffset.MinValue;

        public Guid WorkspaceId { get; } = workspaceId;

        public void Postpone(DateTimeOffset now)
        {
            lock (this)
            {
                if (settings is { Condition: LoopCondition.ForDuration, DurationSeconds: { } seconds })
                {
                    Deadline = now + TimeSpan.FromSeconds(seconds);
                }
            }
        }

        public void Change(LoopSettings changed, DateTimeOffset? ends)
        {
            lock (this)
            {
                // What is due is the interval after the start of the last run.
                nextRunAt += TimeSpan.FromSeconds(changed.IntervalSeconds - settings.IntervalSeconds);
                Deadline = ends;
                LastWindowCheck = DateTimeOffset.MinValue;
                settings = changed;
                Revision++;
            }
        }

        public void Rename(LoopSettings renamed)
        {
            lock (this)
            {
                settings = renamed;
            }
        }

        public void Schedule(DateTimeOffset next)
        {
            lock (this)
            {
                nextRunAt = next;
            }
        }

        public DateTimeOffset? Next
        {
            get
            {
                lock (this)
                {
                    return nextRunAt;
                }
            }
        }

        public StoredLoop Store()
        {
            lock (this)
            {
                return new() { Settings = Settings, StartedAt = StartedAt, Deadline = Deadline, Runs = Volatile.Read(ref Runs), NextRunAt = nextRunAt };
            }
        }

        public LoopInfo Info()
        {
            lock (this)
            {
                return new() { Settings = Settings, StartedAt = StartedAt, Runs = Volatile.Read(ref Runs), NextRunAt = nextRunAt, IsRunning = Running };
            }
        }
    }

    private sealed record StoredLoops
    {
        public Dictionary<Guid, StoredLoop> Loops { get; init; } = [];
    }

    private sealed record StoredLoop
    {
        public required LoopSettings Settings { get; init; }

        public required DateTimeOffset StartedAt { get; init; }

        public DateTimeOffset? Deadline { get; init; }

        public int Runs { get; init; }

        public DateTimeOffset? NextRunAt { get; init; }
    }
}
