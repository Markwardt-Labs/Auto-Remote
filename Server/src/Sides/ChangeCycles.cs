namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The cycles that start a new change with the same prompt time after time.
/// </summary>
internal interface IChangeCycles
{
    /// <summary>
    /// Starts the cycles.
    /// </summary>
    /// <param name="cancellation">Ends them.</param>
    void Open(CancellationToken cancellation);

    /// <summary>
    /// Starts a change for every cycle that one is due for, and ends those that are over.
    /// </summary>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that ends when the cycles were looked through, which does not wait for the changes to be made.</returns>
    Task Advance(CancellationToken cancellation);

    /// <summary>
    /// Makes a cycle, or changes what one is set to do.
    /// </summary>
    /// <param name="mainId">The workspace.</param>
    /// <param name="cycleId">The cycle to change, or <see langword="null" /> to make one.</param>
    /// <param name="settings">What it is set to do.</param>
    /// <param name="author">Who asks, who is the author of the changes of a new cycle.</param>
    /// <param name="byOwner">Whether the owner of the server asks.</param>
    /// <param name="cancellation">Cancels the save.</param>
    /// <returns>The workspace with its cycles.</returns>
    /// <exception cref="RequestException">The settings cannot be, the workspace is not tracked in managed mode or the cycle no longer exists.</exception>
    Task<WorkspaceInfo> Save(Guid mainId, Guid? cycleId, CycleSettings settings, Contributor author, bool byOwner, CancellationToken cancellation);

    /// <summary>
    /// Resumes a cycle, or pauses it.
    /// </summary>
    /// <param name="mainId">The workspace.</param>
    /// <param name="cycleId">The cycle.</param>
    /// <param name="enabled">Whether it starts changes.</param>
    /// <returns>The workspace with its cycles.</returns>
    /// <exception cref="RequestException">The cycle no longer exists.</exception>
    Task<WorkspaceInfo> SetEnabled(Guid mainId, Guid cycleId, bool enabled);

    /// <summary>
    /// Ends a cycle, which leaves the changes it started.
    /// </summary>
    /// <param name="mainId">The workspace.</param>
    /// <param name="cycleId">The cycle.</param>
    /// <returns>The workspace with the cycles that are left.</returns>
    Task<WorkspaceInfo> Delete(Guid mainId, Guid cycleId);
}

/// <inheritdoc />
internal sealed class ChangeCycles(IWorkspaceManager workspaces, IChanges changes, IWorkspaceLoops loops, IUsageService usage, IWindowGuard guard, ICommitCredits? credits = null, Func<bool>? holding = null, TimeProvider? clock = null) : IChangeCycles
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    private readonly TimeSpan every = TimeSpan.FromSeconds(1);

    // How often the usage of the AI is asked about, which is not free to ask.
    private readonly TimeSpan usageCheck = TimeSpan.FromSeconds(30);

    private readonly string failing = "A change of the cycle has an error.";

    private readonly string limited = "Waiting for the usage limit.";

    private readonly ConcurrentDictionary<Guid, Task> making = new();

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> asked = new();

    private CancellationToken stopping;

    /// <inheritdoc />
    public void Open(CancellationToken cancellation)
    {
        stopping = cancellation;
        _ = Run(cancellation);
    }

    /// <inheritdoc />
    public async Task Advance(CancellationToken cancellation)
    {
        if (holding?.Invoke() == true)
        {
            return;
        }

        foreach (WorkspaceInfo main in (await workspaces.List(cancellation)).Workspaces.Where(workspace => workspace is { Tracking: TrackingMode.Managed, Cycles.Count: > 0 }))
        {
            foreach (StoredCycle stored in workspaces.GetCycles(main.Id))
            {
                await Advance(main, stored, cancellation);
            }
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> Save(Guid mainId, Guid? cycleId, CycleSettings settings, Contributor author, bool byOwner, CancellationToken cancellation)
    {
        WorkspaceInfo main = await workspaces.Get(mainId, cancellation);

        if (main.Tracking != TrackingMode.Managed || main.Side is not null)
        {
            throw new RequestException("Change cycles are for a workspace that is tracked in managed mode.");
        }

        DateTimeOffset now = time.GetUtcNow();
        await Check(mainId, settings, cancellation);
        TimeSpan interval = TimeSpan.FromSeconds(settings.Repeat.IntervalSeconds);
        StoredCycle? before = cycleId is { } id ? Find(mainId, id) : null;

        if (before is null)
        {
            StoredCycle made = new() { Cycle = new ChangeCycle { Id = Guid.NewGuid(), Settings = settings, NextAt = now, EndsAt = End(settings.Repeat, now) }, Author = author, ByOwner = byOwner };
            return await workspaces.UpdateCycles(mainId, kept => [.. kept, made]);
        }

        LoopSettings old = before.Cycle.Settings.Repeat;
        bool endsAsBefore = old.Condition == settings.Repeat.Condition && old.Until == settings.Repeat.Until && old.DurationSeconds == settings.Repeat.DurationSeconds && old.Runs == settings.Repeat.Runs;

        if (!endsAsBefore && settings.Repeat.Condition == LoopCondition.Runs && settings.Repeat.Runs <= before.Cycle.Created)
        {
            throw new RequestException($"The cycle has started {before.Cycle.Created} change{(before.Cycle.Created == 1 ? string.Empty : "s")} already. Choose more than that, or delete the cycle.");
        }

        DateTimeOffset? ends = endsAsBefore ? before.Cycle.EndsAt : End(settings.Repeat, now);
        DateTimeOffset? next = before.Cycle.NextAt is { } due && due < now + interval && old.IntervalSeconds == settings.Repeat.IntervalSeconds ? due : now + interval;
        asked.TryRemove(before.Cycle.Id, out _);
        return await Update(mainId, before.Cycle.Id, current => current with
        {
            Title = current.Cycle.Settings.Repeat.Prompt == settings.Repeat.Prompt ? current.Title : null,
            Cycle = current.Cycle with { Settings = settings, EndsAt = ends, NextAt = next, Holding = null }
        });
    }

    /// <inheritdoc />
    public Task<WorkspaceInfo> SetEnabled(Guid mainId, Guid cycleId, bool enabled)
    {
        Find(mainId, cycleId);
        asked.TryRemove(cycleId, out _);
        return Update(mainId, cycleId, current => current with { Cycle = current.Cycle with { IsPaused = !enabled, Error = enabled ? null : current.Cycle.Error, Holding = null } });
    }

    /// <inheritdoc />
    public Task<WorkspaceInfo> Delete(Guid mainId, Guid cycleId)
    {
        asked.TryRemove(cycleId, out _);
        return workspaces.UpdateCycles(mainId, kept => [.. kept.Where(entry => entry.Cycle.Id != cycleId)]);
    }

    private async Task Advance(WorkspaceInfo main, StoredCycle stored, CancellationToken cancellation)
    {
        ChangeCycle cycle = stored.Cycle;
        CycleSettings settings = cycle.Settings;
        DateTimeOffset now = time.GetUtcNow();

        if (cycle.IsPaused || making.ContainsKey(cycle.Id))
        {
            return;
        }

        if (cycle.EndsAt <= now || settings.Repeat.Condition == LoopCondition.Runs && cycle.Created >= settings.Repeat.Runs)
        {
            await Delete(main.Id, cycle.Id);
            return;
        }

        List<StoredSideSession> started = [.. workspaces.Sides(main.Id).Select(entry => entry.Side).Where(side => side.CycleId == cycle.Id)];

        if (started.Any(side => side is { Error: not null, IsClosed: false }))
        {
            await Hold(main.Id, cycle, failing);
            return;
        }

        int working = started.Count(side => side is { IsComplete: false, IsMerging: false, IsClosed: false });
        int completed = started.Count(side => side.IsComplete || side.IsMerging);
        // Those that complete by themselves will be waiting too, so they count against the most that may.
        bool full = working >= settings.MaxWorking || completed + (settings.AutoComplete ? working : 0) >= settings.MaxCompleted;
        bool wanted = cycle.NextAt <= now || working < settings.MinWorking || completed + working < settings.MinCompleted;

        if (full || !wanted)
        {
            await Hold(main.Id, cycle, null);
            return;
        }

        // Looked at only when a change is wanted, and not over and over while the answer is no.
        if (asked.TryGetValue(cycle.Id, out DateTimeOffset last) && now - last < usageCheck)
        {
            return;
        }

        if (settings.Repeat.Condition == LoopCondition.UntilWindow && await IsReached(main.Service, settings.Repeat, cancellation))
        {
            await Delete(main.Id, cycle.Id);
            return;
        }

        if (await guard.Over(main.Id, main.Service, settings.Repeat.Prompt, cancellation) is not null)
        {
            asked[cycle.Id] = now;
            await Hold(main.Id, cycle, limited);
            return;
        }

        asked.TryRemove(cycle.Id, out _);
        TaskCompletionSource turn = new(TaskCreationOptions.RunContinuationsAsynchronously);

        if (making.TryAdd(cycle.Id, turn.Task))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Make(main, stored);
                }
                finally
                {
                    making.TryRemove(cycle.Id, out _);
                    turn.SetResult();
                }
            }, CancellationToken.None);
        }
    }

    private async Task Make(WorkspaceInfo main, StoredCycle stored)
    {
        ChangeCycle cycle = stored.Cycle;
        CycleSettings settings = cycle.Settings;
        ChangeMarks marks = new() { AutoComplete = settings.AutoComplete, AutoCompleteByOwner = stored.ByOwner, AutoMerge = settings.AutoMerge, CycleId = cycle.Id };
        string? title = stored.Title is null ? null : $"{stored.Title} ({cycle.Created + 1})";

        try
        {
            WorkspaceInfo made = await changes.Start(main.Id, Latest(main, settings.Repeat), stored.Author, stopping, title, null, marks);

            if (credits is not null && (marks.AutoComplete || marks.AutoMerge))
            {
                await credits.SetMerger(made.Id, stored.Author);
            }

            await Update(main.Id, cycle.Id, current => current with
            {
                Title = current.Title ?? made.Side?.Title,
                Cycle = current.Cycle with { Created = current.Cycle.Created + 1, NextAt = time.GetUtcNow() + TimeSpan.FromSeconds(current.Cycle.Settings.Repeat.IntervalSeconds), Holding = null }
            });
        }
        catch (Exception exception) when (exception is RequestException or PromptSessionException or IOException or UnauthorizedAccessException)
        {
            await Update(main.Id, cycle.Id, current => current with { Cycle = current.Cycle with { IsPaused = true, Error = exception.Message, Holding = null } });
        }
    }

    // A saved prompt that the cycle's prompt takes in is sent as it is now.
    private string Latest(WorkspaceInfo main, LoopSettings repeat)
    {
        if (repeat.Parts is not { } parts)
        {
            return repeat.Prompt;
        }

        List<PromptPart> latest = [.. parts.Select(part => main.SavedPrompts.FirstOrDefault(prompt => prompt.Id == part.SavedPromptId) is { } found ? PromptPart.From(found) : part)];
        return latest.SequenceEqual(parts) ? repeat.Prompt : PromptPart.Attach(PromptPart.Join(latest).Trim(), PromptPart.Split(repeat.Prompt).Files);
    }

    private async Task<bool> IsReached(AiService service, LoopSettings repeat, CancellationToken cancellation)
    {
        try
        {
            UsageStatus status = await usage.Get(service, cancellation);
            return status.Windows.Any(window => window.Name == repeat.Window && window.PercentUsed >= repeat.Percent);
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException)
        {
            return false;
        }
    }

    private async Task Check(Guid mainId, CycleSettings settings, CancellationToken cancellation)
    {
        LoopSettings repeat = settings.Repeat;

        if (PromptPart.Split(repeat.Prompt).Body.Trim().Length == 0)
        {
            throw new RequestException("Describe the change.");
        }

        if (repeat.IntervalSeconds < 0 || settings.MinWorking < 0 || settings.MinCompleted < 0 || settings.MaxWorking < 1 || settings.MaxCompleted < 1)
        {
            throw new RequestException("The numbers of a cycle cannot be negative, and a max is at least 1.");
        }

        if (settings.MinWorking > settings.MaxWorking || settings.MinCompleted > settings.MaxCompleted)
        {
            throw new RequestException("A min of the cycle is above its max.");
        }

        if (repeat.IntervalSeconds == 0 && settings.MaxWorking is null)
        {
            throw new RequestException("With no time between changes, set a max of working changes.");
        }

        if (settings.AutoMerge && settings.MinCompleted > 0)
        {
            throw new RequestException("A cycle that merges its changes keeps none waiting, so it cannot have a min of completed changes.");
        }

        if (repeat.Condition == LoopCondition.Runs && repeat.Runs is not > 0)
        {
            throw new RequestException("Choose how many changes the cycle starts.");
        }

        if (repeat.Condition == LoopCondition.UntilTime && !(repeat.Until > time.GetUtcNow()))
        {
            throw new RequestException("Choose a time in the future for the cycle to end.");
        }

        if (repeat.Condition == LoopCondition.ForDuration && repeat.DurationSeconds is not > 0)
        {
            throw new RequestException("Choose how long the cycle runs.");
        }

        // The usage window is checked as that of a loop, which this is one way of repeating.
        if (repeat.Condition == LoopCondition.UntilWindow)
        {
            await loops.Check(mainId, repeat, cancellation);
        }
    }

    private DateTimeOffset? End(LoopSettings repeat, DateTimeOffset now) => repeat.Condition switch
    {
        LoopCondition.UntilTime => repeat.Until,
        LoopCondition.ForDuration => now + TimeSpan.FromSeconds(repeat.DurationSeconds!.Value),
        _ => null
    };

    private StoredCycle Find(Guid mainId, Guid cycleId) => workspaces.GetCycles(mainId).FirstOrDefault(entry => entry.Cycle.Id == cycleId) ?? throw new RequestException("The cycle has ended.");

    private Task<WorkspaceInfo> Update(Guid mainId, Guid cycleId, Func<StoredCycle, StoredCycle> change)
        => workspaces.UpdateCycles(mainId, kept => kept.Any(entry => entry.Cycle.Id == cycleId) ? [.. kept.Select(entry => entry.Cycle.Id == cycleId ? change(entry) : entry)] : kept);

    private async Task Hold(Guid mainId, ChangeCycle cycle, string? reason)
    {
        if (cycle.Holding != reason)
        {
            await Update(mainId, cycle.Id, current => current with { Cycle = current.Cycle with { Holding = reason } });
        }
    }

    private async Task Run(CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                await Task.Delay(every, time, cancellation);

                try
                {
                    await Advance(cancellation);
                }
                catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
