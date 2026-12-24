namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Removes attached files once no AI work needs them. A file is needed while an input is stored, waits or may be tried again, a loop or a task that is still to be sent names it, or the AI is at work on a message that names it. The chat only shows the names, so it keeps no file.
/// </summary>
internal interface IAttachmentCleanup
{
    /// <summary>
    /// Starts looking now and again for files that no work needs, which also removes those earlier versions left.
    /// </summary>
    /// <param name="cancellation">Ends the looking.</param>
    void Open(CancellationToken cancellation);

    /// <summary>
    /// Removes the files that no work needs. A file goes once it was found unneeded twice in a row, so one that is being handed from one holder to the next stays, and one that was never sent stays for a while, since its client may still be about to send it. It never fails.
    /// </summary>
    /// <param name="cancellation">Cancels the removal.</param>
    /// <returns>A task that completes once the files are looked at.</returns>
    Task Sweep(CancellationToken cancellation);

    /// <summary>
    /// Removes at once the files a prompt named that no work needs any more. It is for a prompt that was just changed or removed, and never fails.
    /// </summary>
    /// <param name="prompt">The prompt as it was.</param>
    /// <param name="cancellation">Cancels the removal.</param>
    /// <returns>A task that completes once the files are removed or found to be in use.</returns>
    Task Release(string prompt, CancellationToken cancellation);

    /// <summary>
    /// Keeps the files a prompt names for a while longer, for one that was handed back to a client to be sent again.
    /// </summary>
    /// <param name="prompt">The prompt.</param>
    void Keep(string prompt);

    /// <summary>
    /// Refuses a prompt that names a file that is no longer on the server.
    /// </summary>
    /// <param name="prompt">The prompt.</param>
    /// <exception cref="RequestException">A file it names was removed.</exception>
    void Require(string prompt);
}

/// <inheritdoc />
internal sealed class AttachmentCleanup(IWorkspaceManager workspaces, IWorkspaceStore store, IWorkspaceLoops loops, IWorkQueue queue, IPromptService prompts, IFollowUps followUps, ILog log, Func<Guid, bool>? suspended = null, TimeProvider? time = null) : IAttachmentCleanup
{
    private readonly TimeSpan unsent = TimeSpan.FromHours(1);

    private readonly TimeSpan every = TimeSpan.FromMinutes(1);

    private readonly TimeProvider time = time ?? TimeProvider.System;

    private readonly SemaphoreSlim sweeping = new(1, 1);

    private HashSet<string> unneeded = [];

    /// <inheritdoc />
    public void Open(CancellationToken cancellation) => _ = Run(cancellation);

    /// <inheritdoc />
    public async Task Sweep(CancellationToken cancellation)
    {
        await sweeping.WaitAsync(cancellation);

        try
        {
            IReadOnlyList<Guid> chats = await Chats(cancellation);
            HashSet<string> found = [];

            foreach (DirectoryInfo folder in Folders())
            {
                Guid? owner = Guid.TryParseExact(folder.Name, "N", out Guid id) ? id : null;

                foreach (FileInfo file in folder.GetFiles())
                {
                    if (owner is { } chat && suspended?.Invoke(chat) == true
                        || file.LastWriteTimeUtc > time.GetUtcNow().UtcDateTime - unsent
                        || await IsNeeded(chats, file.Name, cancellation))
                    {
                        continue;
                    }

                    if (unneeded.Contains(file.FullName))
                    {
                        file.Delete();
                    }
                    else
                    {
                        found.Add(file.FullName);
                    }
                }

                if (!folder.EnumerateFileSystemInfos().Any())
                {
                    folder.Delete();
                }
            }

            unneeded = found;
            await RemoveCopies(chats, cancellation);
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
            log.Write($"Attached files that are no longer used could not be removed: {exception.Message}");
        }
        finally
        {
            sweeping.Release();
        }
    }

    /// <inheritdoc />
    public async Task Release(string prompt, CancellationToken cancellation)
    {
        IReadOnlyList<string> names = prompt.AttachedNames;

        if (names.Count == 0)
        {
            return;
        }

        try
        {
            IReadOnlyList<Guid> chats = await Chats(cancellation);

            foreach (string name in names)
            {
                if (!await IsNeeded(chats, name, cancellation))
                {
                    foreach (Guid chat in chats)
                    {
                        await Delete(chat, name, cancellation);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
            log.Write($"Attached files that are no longer used could not be removed: {exception.Message}");
        }
    }

    /// <inheritdoc />
    public void Keep(string prompt)
    {
        IReadOnlyList<string> names = prompt.AttachedNames;

        if (names.Count == 0)
        {
            return;
        }

        foreach (DirectoryInfo folder in Folders())
        {
            if (Guid.TryParseExact(folder.Name, "N", out Guid chat))
            {
                store.StampAttachments(chat, names, time.GetUtcNow().UtcDateTime);
            }
        }
    }

    /// <inheritdoc />
    public void Require(string prompt)
    {
        IReadOnlyList<string> names = prompt.AttachedNames;

        if (names.Count > 0 && !names.All(name => Folders().Any(folder => File.Exists(Path.Combine(folder.FullName, name)))))
        {
            throw new RequestException("An attached file is no longer on the server. Attach it again.");
        }
    }

    private async Task Run(CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                try
                {
                    await Sweep(cancellation);
                }
                catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
                {
                    log.Write($"Attached files could not be looked through: {exception.Message}");
                }

                await Task.Delay(every, time, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Every chat has its own folder of attachments beside those of the others.
    private IReadOnlyList<DirectoryInfo> Folders()
    {
        DirectoryInfo root = new(Path.GetDirectoryName(store.AttachmentsFolder(Guid.Empty))!);
        return root.Exists ? root.GetDirectories() : [];
    }

    private async Task<IReadOnlyList<Guid>> Chats(CancellationToken cancellation)
        => [.. (await workspaces.List(cancellation)).Workspaces.Select(workspace => workspace.Id).Union(workspaces.Sides().Select(entry => entry.Id))];

    private async Task<bool> IsNeeded(IReadOnlyList<Guid> chats, string name, CancellationToken cancellation)
    {
        if (queue.Names(name) || followUps.Names(name))
        {
            return true;
        }

        foreach (Guid chat in chats)
        {
            if (prompts.Holds(chat, name)
                || loops.Get(chat)?.Settings.Prompt.Contains(name, StringComparison.Ordinal) == true
                || workspaces.GetCycles(chat).Any(cycle => cycle.Cycle.Settings.Repeat.Prompt.Contains(name, StringComparison.Ordinal))
                || workspaces.GetSide(chat)?.UnsentTask?.Contains(name, StringComparison.Ordinal) == true
                || (await store.LoadInputs(chat, cancellation)).Any(input => input.Text.Contains(name, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private async Task Delete(Guid chat, string name, CancellationToken cancellation)
    {
        string kept = Path.Combine(store.AttachmentsFolder(chat), name);

        if (!File.Exists(kept))
        {
            return;
        }

        File.Delete(kept);

        if (await Copies(chat, cancellation) is { } copies)
        {
            File.Delete(Path.Combine(copies.FullName, name));
        }
    }

    // The copies an isolated workspace was given, which go once the server no longer keeps the file. A workspace that is no longer isolated may still hold some.
    private async Task RemoveCopies(IReadOnlyList<Guid> chats, CancellationToken cancellation)
    {
        HashSet<string> kept = [.. Folders().SelectMany(folder => folder.GetFiles()).Select(file => file.Name)];

        foreach (Guid chat in chats)
        {
            if (await Copies(chat, cancellation) is not { } copies)
            {
                continue;
            }

            foreach (FileInfo copy in copies.GetFiles().Where(copy => copy.Name.IsAttachmentName && !kept.Contains(copy.Name)))
            {
                copy.Delete();
            }

            if (!copies.EnumerateFileSystemInfos().Any())
            {
                copies.Delete();
            }
        }
    }

    // The AI of an isolated workspace can write its folder, so a link it made there is not followed.
    private async Task<DirectoryInfo?> Copies(Guid chat, CancellationToken cancellation)
    {
        DirectoryInfo copies = new(Path.Combine((await workspaces.Get(chat, cancellation)).Folder, ".auto-remote-attachments"));
        return copies.Exists && copies.LinkTarget is null ? copies : null;
    }
}

internal static class AttachmentNameExtensions
{
    extension(string text)
    {
        /// <summary>
        /// Gets a value indicating whether this is a file name the server gives a file it stored.
        /// </summary>
        public bool IsAttachmentName => text.Length > 9 && text[8] == '-' && text.Take(8).All(char.IsAsciiHexDigitLower);

        /// <summary>
        /// Gets the names of the stored files the trailing lines of a prompt name.
        /// </summary>
        // Only the name is taken from the prompt, and only one the server gave a file it stored, so nothing outside its folders is ever touched.
        public IReadOnlyList<string> AttachedNames => [.. PromptPart.Split(text).Files.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("Attached file: ", StringComparison.Ordinal))
            .Select(line => Path.GetFileName(line["Attached file: ".Length..].Trim()))
            .Where(name => name.IsAttachmentName)];
    }
}
