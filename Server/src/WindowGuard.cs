namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Holds the AI back while a usage window of its provider that applies to its model is at or past the maximum of the global settings: it tells the AI of a workspace to pause when that happens, reads the windows again every 2 minutes and a minute after they are to reset, once for all the paused workspaces of a provider, and tells the AI to resume once the windows that held it back have reset and none is at or past the maximum. A user may let a paused workspace go on, which raises its maximum to the whole of the windows for a while.
/// </summary>
internal interface IWindowGuard
{
    /// <summary>
    /// Starts following the work of every workspace and checking the windows of the providers it uses.
    /// </summary>
    /// <param name="cancellation">Stops the checks.</param>
    void Open(CancellationToken cancellation);

    /// <summary>
    /// Holds a workspace whose AI is idle when a usage window of its provider is at or past the maximum, which a loop asks before it sends its next prompt: the workspace is paused like one whose AI was told to pause, except that nothing is sent, and the pause ends by itself, without a resume, once no window is at or past the maximum.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="service">The AI provider of the workspace.</param>
    /// <param name="cancellation">Cancels the reading of the windows.</param>
    /// <param name="text">The prompt that is to be sent, which may choose the model it runs on, or <see langword="null" />.</param>
    /// <returns><see langword="true" /> if the workspace is paused, whether it already was or is now, so nothing should give its AI work.</returns>
    Task<bool> Hold(Guid id, AiService service, CancellationToken cancellation, string? text = null);

    /// <summary>
    /// Checks whether a prompt of a user may go ahead, which it may not while a usage window of the provider is at or past the maximum, unless the workspace ignores the maximum for the work in progress or the prompt is the one that pauses the work.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="service">The AI provider of the workspace.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="cancellation">Cancels the reading of the windows.</param>
    /// <returns>The window that is at or past the maximum, or <see langword="null" /> when the prompt may go ahead.</returns>
    Task<LimitPause?> Over(Guid id, AiService service, string text, CancellationToken cancellation);

    /// <summary>
    /// Lets the workspace ignore the maximum until the work it does now, or the work its next prompt starts, is done, which the user confirmed: the automatic pause ends, with nothing resumed, and the guard does not pause the work again.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    void Exempt(Guid id);

    /// <summary>
    /// Takes back <see cref="Exempt" />, for a prompt that failed to start work.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    void Unexempt(Guid id);

    /// <summary>
    /// Lets a paused workspace go on although a usage window is at or past the maximum, which the user asked for: work that was paused is told to resume at once, and what was only held back may run. The maximum of the workspace is the whole of each window from then on, so it is still paused when one is used up, until it has nothing left to run by itself, the user stops its work, or the window it was paused for is read below the maximum of the settings again, whichever comes first.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the reading of the windows and the resume.</param>
    /// <returns>A task that completes once the workspace is no longer paused.</returns>
    /// <exception cref="RequestException">The workspace is not paused, a usage window is used up, or the AI could not be told to resume; the pause stays then.</exception>
    Task Continue(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Ends the automatic pause of a workspace without resuming anything, which the user asked for, and does not pause the AI again while it finishes what it is doing.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    void Cancel(Guid id);

    /// <summary>
    /// Gets the automatic pause of a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>The pause, or <see langword="null" /> when the workspace is not paused.</returns>
    LimitPause? Get(Guid id);

    /// <summary>
    /// Checks whether a workspace is paused automatically, in which case nothing should give its AI new work.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if the workspace is paused.</returns>
    bool IsPaused(Guid id);

    /// <summary>
    /// Checks whether work of the workspace was paused at the limit and is still to be resumed, unlike new work that was only held back.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if work waits to be resumed.</returns>
    bool IsSuspended(Guid id);
}

/// <inheritdoc />
internal sealed class WindowGuard(IWorkspaceManager workspaces, IPromptService prompts, IUsageService usage, IPrompterHost host, IEventHub events, TimeProvider? time = null, Func<Guid, bool>? halted = null, Func<Guid, CancellationToken, Task<bool>>? unfinished = null, Func<bool>? updating = null, Action<Guid, bool, string>? mark = null) : IWindowGuard
{
    private readonly ConcurrentDictionary<Guid, Held> held = new();

    private readonly ConcurrentDictionary<Guid, byte> working = new();

    private readonly ConcurrentDictionary<Guid, bool> exempt = new();

    private readonly ConcurrentDictionary<Guid, byte> cancelled = new();

    // The workspaces the user let go on past the maximum.
    private readonly ConcurrentDictionary<Guid, Continued> continued = new();

    // Taken around whatever may tell a paused AI to resume, so it is told once.
    private readonly SemaphoreSlim resuming = new(1, 1);

    private readonly double wholeWindow = 100;

    // Reset times of one window differ a little with where they are read from, which is not a new window.
    private readonly TimeSpan resetSlack = TimeSpan.FromMinutes(10);

    // A window emptied at least this long before its reset was emptied early; one emptied closer to it is waited for.
    private readonly TimeSpan earlyBy = TimeSpan.FromMinutes(15);

    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private readonly string pausePrompt = "pause current work";

    private readonly string resumePrompt = "resume unfinished work";

    private IDisposable? subscription;

    /// <summary>
    /// Gets how often the windows are read while the AI works somewhere.
    /// </summary>
    internal TimeSpan CheckEvery { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets how long a paused workspace waits before the windows are read again to see whether its AI can resume.
    /// </summary>
    internal TimeSpan RecheckEvery { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Gets how long after a usage window is to reset it counts as reset, and how long apart two readings are that have to agree when that time is not known.
    /// </summary>
    internal TimeSpan SettleFor { get; init; } = TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    public void Open(CancellationToken cancellation)
    {
        subscription?.Dispose();
        subscription = events.Subscribe(Follow);
        _ = Repeat(cancellation);
    }

    /// <inheritdoc />
    public async Task<bool> Hold(Guid id, AiService service, CancellationToken cancellation, string? text = null)
    {
        if (held.ContainsKey(id))
        {
            return true;
        }

        if (host.Get().MaxWindowPercentOf(service) is not { } max || exempt.ContainsKey(id))
        {
            return false;
        }

        UsageStatus? status = await Read(async () => await usage.Get(await Source(id, service, cancellation), cancellation));
        status = await Applying(id, service, status, Limit(id, max), true, text, cancellation);
        EndIfReset(id, status, max);
        double limit = Limit(id, max);

        if (Past(status, limit) is not { } window)
        {
            return false;
        }

        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyList<UsagePeriod> over = Holding(status!, limit, [], now);
        LimitPause info = new() { Window = window.Name, PercentUsed = window.PercentUsed, MaxPercent = limit, PausedAt = now, NextCheckAt = NextCheck(over, now) };

        if (held.TryAdd(id, new Held(await Source(id, service, cancellation), info, info.NextCheckAt, over, Idle: true)))
        {
            Announce(id, info);
            mark?.Invoke(id, false, Paused(info));
        }

        return true;
    }

    /// <inheritdoc />
    public async Task<LimitPause?> Over(Guid id, AiService service, string text, CancellationToken cancellation)
    {
        if (text == pausePrompt || exempt.ContainsKey(id))
        {
            return null;
        }

        if (Get(id) is { } pause)
        {
            return pause;
        }

        if (host.Get().MaxWindowPercentOf(service) is not { } max)
        {
            return null;
        }

        // A prompt that comes after the work the workspace was let go on for is new work.
        if (continued.ContainsKey(id) && await IsDone(id, cancellation))
        {
            continued.TryRemove(id, out _);
        }

        UsageStatus? status = await Read(async () => await usage.Get(await Source(id, service, cancellation), cancellation));
        status = await Applying(id, service, status, Limit(id, max), true, text, cancellation);
        EndIfReset(id, status, max);
        double limit = Limit(id, max);

        if (Past(status, limit) is not { } window)
        {
            return null;
        }

        DateTimeOffset now = clock.GetUtcNow();
        return new LimitPause { Window = window.Name, PercentUsed = window.PercentUsed, MaxPercent = limit, PausedAt = now, NextCheckAt = now + RecheckEvery };
    }

    /// <inheritdoc />
    public void Exempt(Guid id)
    {
        exempt[id] = working.ContainsKey(id);
        cancelled.TryRemove(id, out _);
        Release(id);
    }

    /// <inheritdoc />
    public void Unexempt(Guid id) => exempt.TryRemove(id, out _);

    /// <inheritdoc />
    public async Task Continue(Guid id, CancellationToken cancellation)
    {
        await resuming.WaitAsync(cancellation);

        try
        {
            if (!held.TryGetValue(id, out Held? pause))
            {
                throw new RequestException("The workspace is not paused at the usage limit.");
            }

            // Read from the provider, since the reading of the pause can be 2 minutes old.
            UsageStatus? status = await Read(async () => await usage.Refresh(pause.Source, cancellation));
            status = await Applying(id, pause.Source.Service, status, host.Get().MaxWindowPercentOf(pause.Source.Service) ?? wholeWindow, pause.Idle, null, cancellation);

            // Looked at again, since the work may have been stopped meanwhile.
            if (!held.TryGetValue(id, out pause))
            {
                throw new RequestException("The workspace is not paused at the usage limit.");
            }

            UsagePeriod? full = Past(status, wholeWindow);

            if (full is not null || status is null && pause.Info.PercentUsed >= wholeWindow)
            {
                if (full is not null)
                {
                    DateTimeOffset now = clock.GetUtcNow();
                    IReadOnlyList<UsagePeriod> over = Holding(status!, host.Get().MaxWindowPercentOf(pause.Source.Service) ?? wholeWindow, pause.Over, now);
                    Renew(id, pause, pause.Info with { Window = full.Name, PercentUsed = full.PercentUsed, NextCheckAt = NextCheck(over, now) }, over);
                }

                throw new RequestException($"The {full?.Name ?? pause.Info.Window} usage window is used up, so the AI cannot go on until it resets.");
            }

            string window = (host.Get().MaxWindowPercentOf(pause.Source.Service) is { } max ? Past(status, max)?.Name : null) ?? pause.Info.Window;
            continued[id] = new Continued(window);
            cancelled.TryRemove(id, out _);

            // Told while the pause still holds, so the work that waits is not taken for done. It joins what the AI may still be doing.
            string going = $"Resumed past the maximum of the {window} usage window, as you asked.";

            if (pause.Idle)
            {
                mark?.Invoke(id, true, going);
            }
            else
            {
                try
                {
                    await Send(id, resumePrompt, false, true, going, cancellation);
                }
                catch (RequestException)
                {
                    continued.TryRemove(id, out _);
                    throw;
                }
            }

            Release(id);
        }
        finally
        {
            resuming.Release();
        }
    }

    /// <inheritdoc />
    public void Cancel(Guid id)
    {
        continued.TryRemove(id, out _);

        if (working.ContainsKey(id))
        {
            cancelled[id] = 0;
        }

        Release(id);
    }

    /// <inheritdoc />
    public LimitPause? Get(Guid id) => held.TryGetValue(id, out Held? pause) ? pause.Info : null;

    /// <inheritdoc />
    public bool IsPaused(Guid id) => held.ContainsKey(id);

    /// <inheritdoc />
    public bool IsSuspended(Guid id) => held.TryGetValue(id, out Held? pause) && !pause.Idle;

    /// <summary>
    /// Reads the windows of the providers of the workspaces whose AI works, pauses the ones past the maximum, and does the checks that are due of the paused workspaces.
    /// </summary>
    /// <param name="cancellation">Cancels the checks.</param>
    /// <returns>A task that completes when the checks are done.</returns>
    internal async Task Sweep(CancellationToken cancellation)
    {
        DateTimeOffset began = clock.GetUtcNow();
        AiEnvironment environment = host.Get();
        Dictionary<UsageSource, UsageStatus?> readings = [];

        foreach (Guid id in continued.Keys)
        {
            await Review(id, cancellation);
        }

        foreach (Guid id in working.Keys.Where(id => !held.ContainsKey(id) && !exempt.ContainsKey(id) && !cancelled.ContainsKey(id)))
        {
            if (await Service(id, cancellation) is not { } service || environment.MaxWindowPercentOf(service) is not { } max)
            {
                continue;
            }

            UsageSource source = await Source(id, service, cancellation);

            if (!readings.TryGetValue(source, out UsageStatus? status))
            {
                status = await Read(async () => await usage.Get(source, cancellation));
                readings[source] = status;
            }

            UsageStatus? applying = await Applying(id, service, status, Limit(id, max), false, null, cancellation);
            EndIfReset(id, applying, max);
            double limit = Limit(id, max);

            if (Past(applying, limit) is { } window)
            {
                await Pause(id, service, applying!, window, limit);
            }
        }

        // Forgets the paused workspaces that are gone.
        foreach (Guid id in held.Keys)
        {
            await Service(id, cancellation);
        }

        foreach (UsageSource source in held.Values.Select(pause => pause.Source).Distinct().ToArray())
        {
            await Recheck(source, environment.MaxWindowPercentOf(source.Service) ?? wholeWindow, began, cancellation);
        }
    }

    private async Task Repeat(CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                await Task.Delay(CheckEvery, clock, cancellation);
                await Sweep(cancellation);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Follow(RemoteEvent remoteEvent)
    {
        switch (remoteEvent.Kind)
        {
            case RemoteEventKind.WorkingChanged when remoteEvent.Working == true:
                working[remoteEvent.WorkspaceId] = 0;

                if (continued.TryGetValue(remoteEvent.WorkspaceId, out Continued? going))
                {
                    continued.TryUpdate(remoteEvent.WorkspaceId, going with { IsQuiet = false }, going);
                }

                if (exempt.ContainsKey(remoteEvent.WorkspaceId))
                {
                    exempt[remoteEvent.WorkspaceId] = true;
                }

                break;
            case RemoteEventKind.WorkingChanged:
                working.TryRemove(remoteEvent.WorkspaceId, out _);
                cancelled.TryRemove(remoteEvent.WorkspaceId, out _);

                if (exempt.TryGetValue(remoteEvent.WorkspaceId, out bool started) && started)
                {
                    exempt.TryRemove(remoteEvent.WorkspaceId, out _);
                }

                break;
            case RemoteEventKind.StateChanged when remoteEvent.State is WorkspaceState.Stopping or WorkspaceState.Canceling:
                continued.TryRemove(remoteEvent.WorkspaceId, out _);
                Release(remoteEvent.WorkspaceId);
                break;
        }
    }

    private async Task<AiService?> Service(Guid id, CancellationToken cancellation)
    {
        try
        {
            return (await workspaces.Get(id, cancellation)).Service;
        }
        catch (RequestException)
        {
            working.TryRemove(id, out _);
            exempt.TryRemove(id, out _);
            cancelled.TryRemove(id, out _);
            continued.TryRemove(id, out _);
            Release(id);
            return null;
        }
    }

    // The limits are those of the account the workspace works with.
    private async Task<UsageSource> Source(Guid id, AiService service, CancellationToken cancellation)
    {
        try
        {
            return new UsageSource(service, (await workspaces.Get(id, cancellation))?.Account);
        }
        catch (RequestException)
        {
            return service;
        }
    }

    private async Task<UsageStatus?> Read(Func<Task<UsageStatus?>> reading)
    {
        try
        {
            return await reading();
        }
        catch (Exception exception) when (exception is PromptException or RequestException)
        {
            return null;
        }
    }

    private bool Applies(UsagePeriod window, string model) => new PromptWindow { Name = window.Name, Used = window.PercentUsed / 100, ReadAt = DateTimeOffset.UnixEpoch, Scope = window.Scope }.Covers(model);

    // The windows that count for the model. It is only asked for when the window of some model is at the maximum, and every window counts while it cannot be told.
    private async Task<UsageStatus?> Applying(Guid id, AiService service, UsageStatus? status, double max, bool next, string? text, CancellationToken cancellation)
    {
        if (status is null || !status.Windows.Any(window => window.PercentUsed >= max && window.Scope is not null))
        {
            return status;
        }

        string? model = (text is null ? null : RunChoice.Of(text).For(service).Model) ?? await prompts.Model(id, next, cancellation);
        return model is null ? status : status with { Windows = [.. status.Windows.Where(window => Applies(window, model))] };
    }

    private UsagePeriod? Past(UsageStatus? status, double max) => status?.Windows.Where(window => window.PercentUsed >= max).MaxBy(window => window.PercentUsed);

    // The windows at or past the maximum, with when each is to reset, which a reading that does not say keeps from before.
    private IReadOnlyList<UsagePeriod> Holding(UsageStatus status, double max, IReadOnlyList<UsagePeriod> before, DateTimeOffset now)
        => [.. status.Windows.Where(window => window.PercentUsed >= max).Select(window => window with { ResetsAt = Believed(window, now) ?? before.FirstOrDefault(earlier => earlier.Name == window.Name)?.ResetsAt })];

    // A time of day that has just passed is read as that of the next day, which is further off than the window is long.
    private DateTimeOffset? Believed(UsagePeriod window, DateTimeOffset now)
        => window.ResetsAt is { } reset && reset - now <= TimeSpan.FromMinutes(window.WindowMinutes) + resetSlack ? reset : null;

    private DateTimeOffset NextCheck(IReadOnlyList<UsagePeriod> over, DateTimeOffset now)
    {
        DateTimeOffset usual = now + RecheckEvery;
        DateTimeOffset? reset = over.All(window => window.ResetsAt is not null) ? over.Max(window => window.ResetsAt) + SettleFor : null;
        return reset > now && reset < usual ? reset.Value : usual;
    }

    // Past when it was to reset, or no longer held back by it because the maximum was raised.
    private bool HasReset(UsagePeriod window, double max, DateTimeOffset now) => window.PercentUsed < max || window.ResetsAt is { } reset && now >= reset + SettleFor;

    // When it is to reset is not known, the reading is of a window that already resets later, or the provider emptied one long before its time, which would otherwise hold the work for as long as days.
    private bool MayHaveReset(UsagePeriod window, UsageStatus status, DateTimeOffset now)
        => window.ResetsAt is not { } reset
            || status.Windows.FirstOrDefault(read => read.Name == window.Name) is { } read && (Believed(read, now) > reset + resetSlack || reset - now > earlyBy && read.PercentUsed < window.PercentUsed / 2);

    private async Task Pause(Guid id, AiService service, UsageStatus status, UsagePeriod window, double max)
    {
        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyList<UsagePeriod> over = Holding(status, max, [], now);
        LimitPause info = new() { Window = window.Name, PercentUsed = window.PercentUsed, MaxPercent = max, PausedAt = now, NextCheckAt = NextCheck(over, now) };

        try
        {
            await Send(id, pausePrompt, false, false, Paused(info), CancellationToken.None);
        }
        catch (RequestException)
        {
            return;
        }

        if (held.TryAdd(id, new Held(await Source(id, service, CancellationToken.None), info, info.NextCheckAt, over)))
        {
            Announce(id, info);
        }
    }

    // One reading serves every paused workspace of a provider, so a check that is due for one of them is done for all of them.
    private async Task Recheck(UsageSource source, double max, DateTimeOffset now, CancellationToken cancellation)
    {
        await resuming.WaitAsync(cancellation);

        try
        {
            // Looked up here, since the user may have let a workspace go on while this waited.
            KeyValuePair<Guid, Held>[] paused = [.. held.Where(entry => entry.Value.Source == source)];

            // Those found ready to resume that the workspace could not take yet need no reading.
            foreach ((Guid id, Held pause) in paused.Where(entry => entry.Value.Below && entry.Value.Due <= now))
            {
                await Resume(id, pause, now);
            }

            KeyValuePair<Guid, Held>[] waiting = [.. paused.Where(entry => !entry.Value.Below)];

            if (!waiting.Any(entry => entry.Value.Due <= now))
            {
                return;
            }

            UsageStatus? status = await Read(async () => await usage.Refresh(source, cancellation));

            foreach ((Guid id, Held pause) in waiting)
            {
                // The work may have been stopped or its resume cancelled while the windows were read.
                if (held.TryGetValue(id, out Held? current) && current == pause)
                {
                    string? model = pause.Over.Any(window => window.Scope is not null) ? await prompts.Model(id, pause.Idle, cancellation) : null;
                    await CheckAgain(id, pause, status, model, max, now);
                }
            }
        }
        finally
        {
            resuming.Release();
        }
    }

    private async Task CheckAgain(Guid id, Held pause, UsageStatus? status, string? model, double max, DateTimeOffset now)
    {
        // A window of another model holds nothing back once the workspace no longer runs the one it limits.
        if (model is not null && status is not null)
        {
            status = status with { Windows = [.. status.Windows.Where(window => Applies(window, model))] };
        }

        IReadOnlyList<UsagePeriod> holding = model is null ? pause.Over : [.. pause.Over.Where(window => Applies(window, model))];
        EndIfReset(id, status, max);
        double limit = Limit(id, max);
        UsagePeriod? past = Past(status, limit);

        // A reading without any window is one that did not get them, which says nothing of whether they reset.
        if (status is null or { Windows.Count: 0 } || past is not null)
        {
            IReadOnlyList<UsagePeriod> over = past is null ? holding : Holding(status!, limit, holding, now);
            LimitPause info = past is null ? pause.Info : pause.Info with { Window = past.Name, PercentUsed = past.PercentUsed };
            Renew(id, pause, info with { MaxPercent = limit, NextCheckAt = NextCheck(over, now) }, over);
            return;
        }

        // A reading below the maximum is not enough: one taken as a window is about to reset, or one that lags behind, is soon followed by one that pauses the work again.
        if (!holding.All(window => HasReset(window, limit, now) || MayHaveReset(window, status, now)))
        {
            Renew(id, pause, pause.Info with { MaxPercent = limit, NextCheckAt = NextCheck(holding, now) }, holding);
            return;
        }

        // The reading that agrees has to come a while after the first, also when another workspace has the windows read sooner.
        if (!holding.All(window => HasReset(window, limit, now)) && !(pause.LowSince is { } since && now >= since + SettleFor))
        {
            DateTimeOffset first = pause.LowSince ?? now;
            Renew(id, pause, pause.Info with { MaxPercent = limit, NextCheckAt = first + SettleFor }, holding, first);
            return;
        }

        await Resume(id, pause, now);
    }

    private async Task Resume(Guid id, Held pause, DateTimeOffset now)
    {
        string going = $"Resumed automatically: the {pause.Info.Window} usage window no longer holds the work back.";

        // A chat the user stopped is not made to go on by itself.
        if (halted?.Invoke(id) == true)
        {
            Release(id);
            return;
        }

        if (pause.Idle)
        {
            Release(id);
            mark?.Invoke(id, true, going);
            return;
        }

        // A server that is about to be updated starts nothing.
        if (prompts.IsBusy(id) || updating?.Invoke() == true)
        {
            Retry(id, pause, now);
            return;
        }

        try
        {
            await Send(id, resumePrompt, true, true, going, CancellationToken.None);
        }
        catch (RequestException)
        {
            Retry(id, pause, now);
            return;
        }

        Release(id);
    }

    // What the AI is told is no input of the user, so the chat shows what happened instead.
    private async Task Send(Guid id, string prompt, bool onlyWhenIdle, bool resumed, string happened, CancellationToken cancellation)
    {
        if (mark is not null)
        {
            prompts.KeepRun(id, prompt);
            prompts.ShowAs(id, prompt, () => mark(id, resumed, happened));
        }

        try
        {
            await prompts.Prompt(id, prompt, onlyWhenIdle, cancellation);
        }
        catch (Exception)
        {
            prompts.Forget(id, prompt);
            throw;
        }
    }

    private string Paused(LimitPause info) => string.Create(CultureInfo.InvariantCulture, $"Paused automatically: the {info.Window} usage window is at {info.PercentUsed:0.#}%, at or past the maximum of {info.MaxPercent:0.#}%.");

    private double Limit(Guid id, double max) => continued.ContainsKey(id) ? wholeWindow : max;

    // Only readings that are taken anyway are looked at. One can leave windows out, so only one that has the window itself says it has reset.
    private void EndIfReset(Guid id, UsageStatus? status, double max)
    {
        if (continued.TryGetValue(id, out Continued? going) && status?.Windows.FirstOrDefault(window => window.Name == going.Window) is { } read && read.PercentUsed < max && Past(status, max) is null)
        {
            continued.TryRemove(id, out _);
        }
    }

    // What follows work is set up a moment after it ends, so a workspace has to be found done twice, a check apart, before its maximum comes back.
    private async Task Review(Guid id, CancellationToken cancellation)
    {
        if (await Service(id, cancellation) is null || !continued.TryGetValue(id, out Continued? going))
        {
            return;
        }

        if (!await IsDone(id, cancellation))
        {
            continued.TryUpdate(id, going with { IsQuiet = false }, going);
        }
        else if (going.IsQuiet)
        {
            continued.TryRemove(new KeyValuePair<Guid, Continued>(id, going));
        }
        else
        {
            continued.TryUpdate(id, going with { IsQuiet = true }, going);
        }
    }

    private async Task<bool> IsDone(Guid id, CancellationToken cancellation)
    {
        if (working.ContainsKey(id) || held.ContainsKey(id) || prompts.IsBusy(id))
        {
            return false;
        }

        try
        {
            return unfinished is null || !await unfinished(id, cancellation);
        }
        catch (Exception exception) when (exception is IOException or RequestException)
        {
            return false;
        }
    }

    private void Renew(Guid id, Held pause, LimitPause info, IReadOnlyList<UsagePeriod> over, DateTimeOffset? lowSince = null)
    {
        if (held.TryUpdate(id, pause with { Info = info, Due = info.NextCheckAt, Over = over, Below = false, LowSince = lowSince }, pause))
        {
            Announce(id, info);
        }
    }

    private void Retry(Guid id, Held pause, DateTimeOffset now) => held.TryUpdate(id, pause with { Due = now + CheckEvery, Below = true }, pause);

    private void Release(Guid id)
    {
        if (held.TryRemove(id, out _))
        {
            Announce(id, null);
        }
    }

    private void Announce(Guid id, LimitPause? info) => events.Publish(new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = id, LimitPause = info });

    // Over holds the windows that hold the work back. LowSince is set while a reading below the maximum waits for a second one.
    private sealed record Held(UsageSource Source, LimitPause Info, DateTimeOffset Due, IReadOnlyList<UsagePeriod> Over, bool Below = false, bool Idle = false, DateTimeOffset? LowSince = null);

    // The window the workspace was paused for, and whether the last check found nothing of its work left.
    private sealed record Continued(string Window, bool IsQuiet = false);
}
