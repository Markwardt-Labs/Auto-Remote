namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Removes attached files the user gave up, once nothing names them any more.
/// </summary>
internal interface IAttachmentCleanup
{
    /// <summary>
    /// Removes the files a prompt named that nothing names any more: no stored input, loop, task that is still to be sent, chat message or work that waits or may be tried again. It is for a prompt that was just changed or removed, and never fails.
    /// </summary>
    /// <param name="prompt">The prompt as it was.</param>
    /// <param name="cancellation">Cancels the removal.</param>
    /// <returns>A task that completes once the files are removed or found to be in use.</returns>
    Task Release(string prompt, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class AttachmentCleanup(IWorkspaceManager workspaces, IWorkspaceStore store, IWorkspaceLoops loops, IWorkQueue queue, IPromptService prompts, IFollowUps followUps, ILog log) : IAttachmentCleanup
{
    private readonly string attachedPrefix = "Attached file: ";

    /// <inheritdoc />
    public async Task Release(string prompt, CancellationToken cancellation)
    {
        // Only the name is taken from the prompt, and only one the server gave a file it stored, so nothing outside its folders is ever touched.
        List<string> names = [.. PromptPart.Split(prompt).Files.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Path.GetFileName(line[attachedPrefix.Length..].Trim()))
            .Where(name => name.Length > 9 && name[8] == '-' && name.Take(8).All(char.IsAsciiHexDigitLower))];

        if (names.Count == 0)
        {
            return;
        }

        try
        {
            IReadOnlyList<Guid> chats = [.. (await workspaces.List(cancellation)).Workspaces.Select(workspace => workspace.Id).Union(workspaces.Sides().Select(entry => entry.Id))];

            foreach (string name in names)
            {
                if (!await IsNamed(chats, name, cancellation))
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

    private async Task<bool> IsNamed(IReadOnlyList<Guid> chats, string name, CancellationToken cancellation)
    {
        if (queue.Names(name) || followUps.Names(name))
        {
            return true;
        }

        foreach (Guid chat in chats)
        {
            if (loops.Get(chat)?.Settings.Prompt.Contains(name, StringComparison.Ordinal) == true
                || workspaces.GetSide(chat)?.UnsentTask?.Contains(name, StringComparison.Ordinal) == true
                || (await store.LoadInputs(chat, cancellation)).Any(input => input.Text.Contains(name, StringComparison.Ordinal))
                || await prompts.Says(chat, name, cancellation))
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
        WorkspaceInfo workspace = await workspaces.Get(chat, cancellation);
        DirectoryInfo copies = new(Path.Combine(workspace.Folder, ".auto-remote-attachments"));

        // The AI of an isolated workspace can write its folder, so a link it made there is not followed.
        if (workspace.IsIsolated && copies.Exists && copies.LinkTarget is null)
        {
            File.Delete(Path.Combine(copies.FullName, name));
        }
    }
}
