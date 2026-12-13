namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps what the server stores from growing for good: old chat messages and activity, what belongs to workspaces that are gone, and what earlier versions or settings left behind.
/// </summary>
internal interface IDataRetention
{
    /// <summary>
    /// Purges at once and then every few hours.
    /// </summary>
    /// <param name="config">The settings, which say where the data is and how long history is kept.</param>
    /// <param name="cancellation">Ends the purging.</param>
    void Open(ServerConfig config, CancellationToken cancellation);

    /// <summary>
    /// Purges once. It never fails for a file that cannot be removed.
    /// </summary>
    /// <param name="config">The settings.</param>
    /// <param name="cancellation">Cancels the purge.</param>
    /// <returns>A task that completes once the old data is removed.</returns>
    Task Purge(ServerConfig config, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class DataRetention(IWorkspaceManager workspaces, IWorkspaceStore store, IActivityLog journal, ISessionRecords sessions, ILog log, TimeProvider? time = null) : IDataRetention
{
    private readonly TimeSpan every = TimeSpan.FromHours(6);

    // No delegated task is kept longer than this, so nothing of the swarm that is older is still wanted.
    private readonly TimeSpan swarmKept = TimeSpan.FromDays(90);

    private readonly TimeProvider time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public void Open(ServerConfig config, CancellationToken cancellation) => _ = Run(config, cancellation);

    /// <inheritdoc />
    public async Task Purge(ServerConfig config, CancellationToken cancellation)
    {
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset cutoff = now - TimeSpan.FromDays(config.HistoryDays);
        HashSet<string> known = [.. (await workspaces.List(cancellation)).Workspaces.Select(workspace => workspace.Id).Union(workspaces.Sides().Select(entry => entry.Id)).Select(id => id.ToString("N"))];

        // Only files named as the server names them, and only what is as old as the history that is purged anyway, so a catalog that was lost takes nothing recent with it.
        foreach (string folder in (string[])["chats", "inputs", "activity", "errors"])
        {
            foreach (FileInfo file in Files(Path.Combine(config.DataFolder, folder)))
            {
                string owner = file.Name.Split('.')[0];

                if (Guid.TryParseExact(owner, "N", out _) && (!known.Contains(owner) && file.LastWriteTimeUtc < cutoff.UtcDateTime
                    || file.Extension == ".tmp" && file.LastWriteTimeUtc < now.UtcDateTime - TimeSpan.FromDays(1)))
                {
                    Try(file.Delete);
                }
            }
        }

        await store.PurgeMessages(cutoff, cancellation);
        await journal.Purge(cutoff, cancellation);
        await sessions.Prune(TimeSpan.FromDays(1), now - cutoff, cancellation);
        RemoveLeftovers(config);
        RemoveSwarm(config, now);
    }

    private async Task Run(ServerConfig config, CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                try
                {
                    await Purge(config, cancellation);
                }
                catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
                {
                    log.Write($"Old data could not be purged: {exception.Message}");
                }

                await Task.Delay(every, time, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void RemoveLeftovers(ServerConfig config)
    {
        // An earlier release kept chats here, and nothing reads them any more.
        string history = Path.Combine(config.DataFolder, "history");

        foreach (FileInfo file in Files(history).Where(file => file.Extension == ".jsonl" && Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out _)))
        {
            Try(file.Delete);
        }

        if (Directory.Exists(history) && !Directory.EnumerateFileSystemEntries(history).Any())
        {
            Remove(history);
        }

        // The voice input libraries of each release are extracted beside those of the ones before.
        string current = typeof(WhisperFactory).Assembly.GetName().Version!.ToString();

        foreach (DirectoryInfo old in Folders(Path.Combine(config.DataFolder, "native")).Where(folder => folder.Name != current && Version.TryParse(folder.Name, out _)))
        {
            Remove(old.FullName);
        }

        // A downloaded model that is no longer the one set is downloaded again if it is wanted again.
        string model = config.SpeechModel?.Trim() ?? string.Empty;

        foreach (FileInfo file in Files(Path.Combine(config.DataFolder, "models")))
        {
            if (file.Name.StartsWith("ggml-", StringComparison.Ordinal) && file.Extension == ".bin" && file.Name != $"ggml-{model}.bin" && file.FullName != Path.GetFullPath(model.Length == 0 ? "." : model))
            {
                Try(file.Delete);
            }
        }
    }

    private void RemoveSwarm(ServerConfig config, DateTimeOffset now)
    {
        DateTime cutoff = (now - swarmKept).UtcDateTime;
        string swarm = Path.Combine(config.DataFolder, "swarm");

        foreach (DirectoryInfo cache in Folders(Path.Combine(swarm, "repos")))
        {
            if (cache.LastWriteTimeUtc < cutoff && cache.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).All(entry => entry.LastWriteTimeUtc < cutoff))
            {
                Remove(cache.FullName);
            }
        }

        foreach (FileInfo package in Folders(Path.Combine(swarm, "outbox")).SelectMany(peer => peer.GetFiles()).Where(file => file.LastWriteTimeUtc < cutoff))
        {
            Try(package.Delete);
        }
    }

    private IReadOnlyList<FileInfo> Files(string folder) => Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles() : [];

    private IReadOnlyList<DirectoryInfo> Folders(string folder) => Directory.Exists(folder) ? new DirectoryInfo(folder).GetDirectories() : [];

    private void Remove(string folder)
    {
        if (Directory.Exists(folder))
        {
            // Git makes the objects of its repositories read only, which only Windows refuses to delete.
            Try(() => Directory.Delete(folder, true));
        }
    }

    private void Try(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.Write($"Old data could not be removed: {exception.Message}");
        }
    }
}
