namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps the chat inputs users saved per workspace, so every client of the server sees the same ones.
/// </summary>
internal interface ISavedInputs
{
    /// <summary>
    /// Gets the workspaces with queued inputs that are to be sent, as far as their inputs have been read. The next run of a loop is not one of them.
    /// </summary>
    IReadOnlyList<Guid> Waiting { get; }

    /// <summary>
    /// Checks whether a workspace has any queued input that is to be sent, which the next run of a loop is not.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if it has.</returns>
    bool HasQueued(Guid id);

    /// <summary>
    /// Checks whether a queued input stands ahead of the next run of a workspace's loop, so it is sent before that run is made, as far as its inputs have been read.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if one does.</returns>
    bool IsAhead(Guid id);

    /// <summary>
    /// Checks whether any queued input of a workspace is to be committed, as far as its inputs have been read.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if one is.</returns>
    bool WantsCommit(Guid id);

    /// <summary>
    /// Lists the saved inputs of a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The queued inputs in the order they are sent, followed by the others, the last saved first.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<IReadOnlyList<SavedInput>> List(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Says once whether the inputs read of a workspace held queued ones that an older release had paused.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> the first time after they were read.</returns>
    bool TakeLegacyPause(Guid id);

    /// <summary>
    /// Stops counting the queued inputs of a workspace that is gone.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    void Forget(Guid id);

    /// <summary>
    /// Queues an input behind those already queued, or in place of a stored one: a queued one keeps its place and a draft goes to the end. One that is repeated goes no further ahead than right behind the next run of the loop that runs, and one that takes that run's place is a queued input like any other. Every client is told.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="input">The input and what was chosen about it.</param>
    /// <param name="replaced">The stored input it takes the place of, or <see langword="null" /> for a new one.</param>
    /// <param name="cancellation">Cancels the save.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RequestException">No such workspace exists, the text is empty or too long, or the input to replace is gone.</exception>
    Task<IReadOnlyList<SavedInput>> Queue(Guid id, InputOptions input, Guid? replaced, CancellationToken cancellation);

    /// <summary>
    /// Sends the first queued input and removes it once it was sent; nothing else can take or delete it meanwhile. The next run of a loop is left to the loop, and so is what is behind it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="send">Sends the input and answers <see langword="true" />, or answers <see langword="false" /> for one that cannot run as it is, which then is set aside as a draft. When it throws, the input stays queued. It must not use the saved inputs itself.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns><see langword="true" /> if there was one to send.</returns>
    /// <exception cref="RequestException">No such workspace exists, or what <paramref name="send" /> throws.</exception>
    Task<bool> SendNext(Guid id, Func<SavedInput, Task<bool>> send, CancellationToken cancellation);

    /// <summary>
    /// Stores an input as a draft, the newest one or in place of a stored input, which then is a draft. Every client is told and the oldest drafts are dropped beyond the limit.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="input">The input and what was chosen about it.</param>
    /// <param name="replaced">The stored input it takes the place of, or <see langword="null" /> for a new one.</param>
    /// <param name="cancellation">Cancels the save.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RequestException">No such workspace exists, the text is empty or too long, or the input to replace is gone.</exception>
    Task<IReadOnlyList<SavedInput>> Save(Guid id, InputOptions input, Guid? replaced, CancellationToken cancellation);

    /// <summary>
    /// Moves a queued input among the queued ones, which changes when it is sent, and tells every client.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputId">The queued input.</param>
    /// <param name="offset">How many places: negative is sooner, positive later. It stops at either end of the queue.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RequestException">No such workspace exists, the input is no longer queued, or the move would put a repeated input ahead of the next run of the loop that runs.</exception>
    Task<IReadOnlyList<SavedInput>> Move(Guid id, Guid inputId, int offset, CancellationToken cancellation);

    /// <summary>
    /// Puts the next run of a loop first in the queue, changes it where it stands, or takes it out, and tells every client of a change.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="next">Asked once nothing else changes the inputs for the run as it is now, or <see langword="null" /> when there is none. An entry that is there already keeps its identifier and time.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>A task that completes once the queue is as asked.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task PlaceLoop(Guid id, Func<SavedInput?> next, CancellationToken cancellation);

    /// <summary>
    /// Saves a prompt that will not run, whatever its length, since waiting prompts joined together can be longer than a saved input a client may send.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="cancellation">Cancels the save.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RequestException">No such workspace exists, or the text is empty.</exception>
    Task<IReadOnlyList<SavedInput>> Keep(Guid id, string text, CancellationToken cancellation);

    /// <summary>
    /// Adds an entry that is a recording being turned into text, and returns at once; the conversion goes on in the background and every client is told as the entry changes. When the text is ready the entry becomes a saved input like any other, and when it fails it stays with the reason until it is discarded.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="data">The base64 WAV recording.</param>
    /// <param name="cancellation">Cancels adding the entry, not the conversion.</param>
    /// <returns>The saved inputs now, with the new entry.</returns>
    /// <exception cref="RequestException">No such workspace exists, or the recording is empty.</exception>
    Task<IReadOnlyList<SavedInput>> Transcribe(Guid id, string data, CancellationToken cancellation);

    /// <summary>
    /// Removes a saved input without taking it, which also stops a conversion that is still running, and tells every client.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputId">The saved input.</param>
    /// <param name="cancellation">Cancels the removal.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<IReadOnlyList<SavedInput>> Discard(Guid id, Guid inputId, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class SavedInputs(IWorkspaceStore store, IWorkspaceManager workspaces, IEventHub events, ISpeechService speech, ISenderScope? senders = null) : ISavedInputs
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> gates = new();

    private readonly ConcurrentDictionary<Guid, Dictionary<Guid, Conversion>> conversions = new();

    // Whether each workspace that has queued inputs has any that is to be committed.
    private readonly ConcurrentDictionary<Guid, bool> queued = new();

    // The workspaces where a queued input stands ahead of the next run of the loop.
    private readonly ConcurrentDictionary<Guid, byte> ahead = new();

    private readonly ConcurrentDictionary<Guid, byte> sent = new();

    private readonly ConcurrentDictionary<Guid, byte> paused = new();

    private readonly int maxEntries = 200;

    private readonly int maxLength = 100000;

    /// <inheritdoc />
    public IReadOnlyList<Guid> Waiting => [.. queued.Keys];

    /// <inheritdoc />
    public bool HasQueued(Guid id) => queued.ContainsKey(id);

    /// <inheritdoc />
    public bool IsAhead(Guid id) => ahead.ContainsKey(id);

    /// <inheritdoc />
    public bool WantsCommit(Guid id) => queued.TryGetValue(id, out bool commits) && commits;

    /// <inheritdoc />
    public bool TakeLegacyPause(Guid id) => paused.TryRemove(id, out _);

    /// <inheritdoc />
    public void Forget(Guid id)
    {
        queued.TryRemove(id, out _);
        ahead.TryRemove(id, out _);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> List(Guid id, CancellationToken cancellation)
    {
        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            return Current(id, Track(id, await Load(id, cancellation)));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SavedInput>> Queue(Guid id, InputOptions input, Guid? replaced, CancellationToken cancellation) => Put(id, input, replaced, true, cancellation);

    /// <inheritdoc />
    public async Task<bool> SendNext(Guid id, Func<SavedInput, Task<bool>> send, CancellationToken cancellation)
    {
        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            IReadOnlyList<SavedInput> stored = Track(id, await Load(id, cancellation));

            if (Newest(stored).FirstOrDefault(input => input.IsQueued) is not { IsLoop: false } next)
            {
                return false;
            }

            if (!await send(next))
            {
                IReadOnlyList<SavedInput> aside = [.. stored.Select(input => input.Id == next.Id ? input with { IsQueued = false } : input)];
                await store.SaveInputs(id, aside, cancellation);
                Publish(id, Current(id, Track(id, aside)));
                return true;
            }

            IReadOnlyList<SavedInput> left = [.. stored.Where(input => input.Id != next.Id)];
            // It was sent, so it goes however the wait for it ends, also when that cannot be written down.
            try
            {
                await store.SaveInputs(id, left, CancellationToken.None);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                sent[next.Id] = 0;
            }

            Publish(id, Current(id, Track(id, left)));
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SavedInput>> Save(Guid id, InputOptions input, Guid? replaced, CancellationToken cancellation) => Put(id, input, replaced, false, cancellation);

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> Keep(Guid id, string text, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new RequestException("There is nothing to save.");
        }

        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            SavedInput added = new() { Id = Guid.NewGuid(), Text = text, Time = DateTimeOffset.UtcNow };
            IReadOnlyList<SavedInput> saved = Trim(Newest([.. await Load(id, cancellation), added]), added.Id);
            await store.SaveInputs(id, saved, cancellation);
            return Publish(id, Current(id, Track(id, saved)));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> Move(Guid id, Guid inputId, int offset, CancellationToken cancellation)
    {
        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            // The queue is kept in the order it is stored in, so a change of that order is written as it is.
            IReadOnlyList<SavedInput> stored = Newest(await Load(id, cancellation));
            List<SavedInput> queue = [.. stored.Where(input => input.IsQueued)];
            int index = queue.FindIndex(input => input.Id == inputId);

            if (index < 0)
            {
                throw new RequestException("That input is no longer queued.");
            }

            SavedInput moved = queue[index];
            queue.RemoveAt(index);
            queue.Insert((int)Math.Clamp((long)index + offset, 0, queue.Count), moved);

            // Taking up to -1, which is what is found where there is no next run, takes nothing.
            if (queue.Take(queue.FindIndex(input => input.IsLoop)).Any(input => input.Repeat is not null))
            {
                throw new RequestException("Only one loop runs at a time, so a repeated input waits behind the one that runs.");
            }

            IReadOnlyList<SavedInput> saved = [.. queue, .. stored.Where(input => !input.IsQueued)];
            await store.SaveInputs(id, saved, cancellation);
            return Publish(id, Current(id, Track(id, saved)));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task PlaceLoop(Guid id, Func<SavedInput?> next, CancellationToken cancellation)
    {
        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            List<SavedInput> stored = [.. Newest(await Load(id, cancellation))];
            int index = stored.FindIndex(input => input.IsLoop);
            SavedInput? run = next() is { } wanted ? wanted with { IsQueued = true, IsLoop = true } : null;

            if (run is not null && index >= 0)
            {
                run = run with { Id = stored[index].Id, Time = stored[index].Time };
            }

            if (run is null ? index < 0 : index >= 0 && JsonSerializer.Serialize(run) == JsonSerializer.Serialize(stored[index]))
            {
                Track(id, stored);
                return;
            }

            if (run is null)
            {
                stored.RemoveAt(index);
            }
            else if (index < 0)
            {
                stored.Insert(0, run);
            }
            else
            {
                stored[index] = run;
            }

            await store.SaveInputs(id, stored, cancellation);
            Publish(id, Current(id, Track(id, stored)));
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<IReadOnlyList<SavedInput>> Put(Guid id, InputOptions input, Guid? replaced, bool isQueued, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(input.Text))
        {
            throw new RequestException(isQueued ? "There is nothing to queue." : "There is nothing to save.");
        }

        if (input.Text.Length > maxLength)
        {
            throw new RequestException($"The input is longer than {maxLength} characters.");
        }

        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            List<SavedInput> stored = [.. Newest(await Load(id, cancellation))];
            int index = replaced is null ? -1 : stored.FindIndex(entry => entry.Id == replaced);

            if (replaced is not null && index < 0)
            {
                throw new RequestException("That input is no longer there.");
            }

            SavedInput? old = index < 0 ? null : stored[index];

            if (isQueued && old?.IsQueued != true && stored.Count(entry => entry is { IsQueued: true, IsLoop: false }) >= maxEntries)
            {
                throw new RequestException($"{maxEntries} inputs are queued already.");
            }

            IReadOnlyList<PromptPart>? parts = PromptPart.Kept(input.Text, input.Parts);
            SavedInput entry = (old ?? new() { Id = Guid.NewGuid(), Text = input.Text, Time = DateTimeOffset.UtcNow }) with
            {
                Text = input.Text,
                AutoCommit = input.AutoCommit,
                Parts = parts,
                Repeat = input.Repeat is { } repeat ? repeat with { Prompt = input.Text, Parts = parts, AutoCommit = input.AutoCommit, CommitAtEnd = input.AutoCommit && repeat.CommitAtEnd } : null,
                IsQueued = isQueued,
                IsLoop = false,
                // Whoever queues it is who it is sent for, which rewording one that is queued already does not change.
                Sender = old?.IsQueued == true ? old.Sender : isQueued ? senders?.Current.FirstOrDefault()?.Guest : null
            };

            if (old is null)
            {
                stored.Add(entry);
            }
            else if (old.IsQueued || !isQueued)
            {
                stored[index] = entry;
            }
            else
            {
                stored.RemoveAt(index);
                stored.Insert(stored.FindLastIndex(other => other.IsQueued) + 1, entry);
            }

            int loop = stored.FindIndex(other => other.IsLoop);
            int place = stored.FindIndex(other => other.Id == entry.Id);

            // Only one loop runs at a time, so a repeated input waits behind the one that runs.
            if (entry is { IsQueued: true, Repeat: not null } && place < loop)
            {
                stored.RemoveAt(place);
                stored.Insert(loop, entry);
            }

            IReadOnlyList<SavedInput> saved = Trim(Newest(stored), entry.Id);
            await store.SaveInputs(id, saved, cancellation);
            return Publish(id, Current(id, Track(id, saved)));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> Transcribe(Guid id, string data, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            throw new RequestException("The recording is empty.");
        }

        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            Conversion conversion = new(new SavedInput { Id = Guid.NewGuid(), Text = string.Empty, Time = DateTimeOffset.UtcNow, IsConverting = true });
            Conversions(id)[conversion.Entry.Id] = conversion;
            IReadOnlyList<SavedInput> saved = Publish(id, Current(id, await Load(id, cancellation)));
            _ = Convert(id, conversion, data);
            return saved;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> Discard(Guid id, Guid inputId, CancellationToken cancellation)
    {
        await workspaces.Get(id, cancellation);
        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync(cancellation);

        try
        {
            IReadOnlyList<SavedInput> stored = await Load(id, cancellation);

            if (Conversions(id).Remove(inputId, out Conversion? conversion))
            {
                if (conversion.Entry.IsConverting)
                {
                    conversion.Cancel.Cancel();
                }
            }
            else if (stored.Any(input => input.Id == inputId))
            {
                stored = [.. stored.Where(input => input.Id != inputId)];
                await store.SaveInputs(id, stored, cancellation);
            }
            else
            {
                return Current(id, stored);
            }

            return Publish(id, Current(id, Track(id, stored)));
        }
        finally
        {
            gate.Release();
        }
    }

    // A queued input that was sent but could not be taken off the disk is gone all the same, so it is never sent twice.
    private async Task<IReadOnlyList<SavedInput>> Load(Guid id, CancellationToken cancellation)
    {
        IReadOnlyList<SavedInput> stored = await store.LoadInputs(id, cancellation);

        if (stored.Any(input => input is { IsQueued: true, WasPaused: true }))
        {
            paused[id] = 0;
        }

        return [.. stored.Where(input => !sent.ContainsKey(input.Id)).Select(input => input.WasPaused is null ? input : input with { WasPaused = null })];
    }

    // The oldest of the saved ones go first. Queued inputs and the one just added are never dropped, since they would be lost without a word.
    private IReadOnlyList<SavedInput> Trim(IEnumerable<SavedInput> inputs, Guid added)
    {
        List<SavedInput> kept = [.. inputs];

        while (kept.Count > maxEntries && kept.FindLastIndex(input => !input.IsQueued && input.Id != added) is int oldest and >= 0)
        {
            kept.RemoveAt(oldest);
        }

        return kept;
    }

    private IReadOnlyList<SavedInput> Track(Guid id, IReadOnlyList<SavedInput> stored)
    {
        if (stored.Any(input => input is { IsQueued: true, IsLoop: false }))
        {
            queued[id] = stored.Any(input => input is { IsQueued: true, IsLoop: false, AutoCommit: true });
        }
        else
        {
            queued.TryRemove(id, out _);
        }

        if (stored.Any(input => input.IsLoop) && stored.Where(input => input.IsQueued).TakeWhile(input => !input.IsLoop).Any())
        {
            ahead[id] = 0;
        }
        else
        {
            ahead.TryRemove(id, out _);
        }

        return stored;
    }

    private SemaphoreSlim Gate(Guid id) => gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));

    private Dictionary<Guid, Conversion> Conversions(Guid id) => conversions.GetOrAdd(id, _ => []);

    private IReadOnlyList<SavedInput> Current(Guid id, IEnumerable<SavedInput> stored) => Newest([.. stored, .. Conversions(id).Values.Select(conversion => conversion.Entry)]);

    private IReadOnlyList<SavedInput> Publish(Guid id, IReadOnlyList<SavedInput> saved)
    {
        events.Publish(new RemoteEvent { Kind = RemoteEventKind.SavedInputsChanged, WorkspaceId = id, SavedInputs = saved });
        return saved;
    }

    private async Task Convert(Guid id, Conversion conversion, string data)
    {
        string text = string.Empty;
        string? error = null;

        try
        {
            text = (await speech.Transcribe(data, conversion.Cancel.Token)).Trim();
            error = text.Length == 0 ? "Nothing was heard." : text.Length > maxLength ? $"The text is longer than {maxLength} characters." : null;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (RequestException exception)
        {
            error = exception.Message;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            error = "The speech could not be turned into text.";
        }

        SemaphoreSlim gate = Gate(id);
        await gate.WaitAsync();
        IReadOnlyList<SavedInput> stored = [];

        try
        {
            Dictionary<Guid, Conversion> running = Conversions(id);

            if (!running.TryGetValue(conversion.Entry.Id, out Conversion? current) || current != conversion)
            {
                return;
            }

            // A workspace removed meanwhile keeps nothing, so nothing of it is written again.
            await workspaces.Get(id, CancellationToken.None);
            stored = await Load(id, CancellationToken.None);

            if (error is not null)
            {
                conversion.Entry = conversion.Entry with { IsConverting = false, Error = error };
            }
            else
            {
                IReadOnlyList<SavedInput> kept = Trim(Newest([.. stored, conversion.Entry with { Text = text, IsConverting = false }]), conversion.Entry.Id);
                await store.SaveInputs(id, kept, CancellationToken.None);
                running.Remove(conversion.Entry.Id);
                stored = kept;
            }

            Publish(id, Current(id, stored));
        }
        catch (RequestException)
        {
            Conversions(id).Remove(conversion.Entry.Id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What could not be written is not left to look as if it were still being converted.
            conversion.Entry = conversion.Entry with { IsConverting = false, Error = $"The text could not be saved: {exception.Message}" };
            Publish(id, Current(id, stored));
        }
        finally
        {
            gate.Release();

            if (!conversion.Cancel.IsCancellationRequested)
            {
                conversion.Cancel.Dispose();
            }
        }
    }

    // The queued ones come first, the next to be sent at the top. They stay in the order given, which the user can change, and the others go by their time.
    private IReadOnlyList<SavedInput> Newest(IEnumerable<SavedInput> inputs) => [.. inputs.OrderByDescending(input => input.IsQueued).ThenBy(input => input.IsQueued ? 0 : -input.Time.UtcTicks)];

    private sealed class Conversion(SavedInput entry)
    {
        public SavedInput Entry { get; set; } = entry;

        public CancellationTokenSource Cancel { get; } = new();
    }
}
