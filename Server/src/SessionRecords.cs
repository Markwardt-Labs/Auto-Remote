namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Removes what the AI services keep of the conversations the server started: the conversation itself and what its tool stored beside it.
/// </summary>
internal interface ISessionRecords
{
    /// <summary>
    /// Removes every conversation of a workspace that is being deleted: the one it has, and those made for its folder before, such as one that was replaced. It never fails.
    /// </summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="cancellation">Cancels the removal.</param>
    /// <returns>A task that completes once they are removed.</returns>
    Task Forget(WorkspaceInfo workspace, CancellationToken cancellation);

    /// <summary>
    /// Removes the conversations that belong to no workspace any more, such as those of a workspace deleted by an earlier release with its folder kept.
    /// </summary>
    /// <param name="unused">How long one must not have been used when there are workspaces; with none at all it must be far longer, so a lost catalog takes nothing at once.</param>
    /// <param name="withoutWorkspaces">How long it must not have been used when there is no workspace.</param>
    /// <param name="cancellation">Cancels the removal.</param>
    /// <returns>A task that completes once they are removed.</returns>
    Task Prune(TimeSpan unused, TimeSpan withoutWorkspaces, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class SessionRecords(IPrompterHost host, IWorkspaceManager workspaces, TimeProvider? time = null) : ISessionRecords
{
    private readonly TimeProvider time = time ?? TimeProvider.System;

    private readonly StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <inheritdoc />
    public async Task Forget(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        List<string> sessions = workspace.SessionId is { } current ? [current] : [];
        bool shared = (await Workspaces(cancellation)).Any(other => other.Id != workspace.Id && Same(other.Folder, workspace.Folder));

        if (!shared)
        {
            sessions.AddRange((await Stored(cancellation)).Where(info => info.WorkspacePath is { } folder && Same(folder, workspace.Folder)).Select(info => info.Id).Except(sessions));
        }

        await Delete(sessions, !shared, cancellation);
    }

    /// <inheritdoc />
    public async Task Prune(TimeSpan unused, TimeSpan withoutWorkspaces, CancellationToken cancellation)
    {
        IReadOnlyList<WorkspaceInfo> known = await Workspaces(cancellation);
        DateTimeOffset cutoff = time.GetUtcNow() - (known.Count > 0 ? unused : withoutWorkspaces);
        List<string> orphaned = [.. (await Stored(cancellation))
            .Where(info => info.LastLoaded < cutoff && known.All(workspace => workspace.SessionId != info.Id && (info.WorkspacePath is not { } folder || !Same(folder, workspace.Folder))))
            .Select(info => info.Id)];

        await Delete(orphaned, true, cancellation);
    }

    // The side sessions are workspaces of their own here, each with a folder and a conversation.
    private async Task<IReadOnlyList<WorkspaceInfo>> Workspaces(CancellationToken cancellation)
    {
        List<WorkspaceInfo> all = [.. (await workspaces.List(cancellation)).Workspaces];

        foreach ((Guid id, StoredSideSession _) in workspaces.Sides())
        {
            all.Add(await workspaces.Get(id, cancellation));
        }

        return all;
    }

    private async Task<IReadOnlyList<PromptSessionInfo>> Stored(CancellationToken cancellation)
    {
        try
        {
            return await host.Prompter.List(cancellation);
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return [];
        }
    }

    private bool Same(string first, string second) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), comparison);

    private async Task Delete(IReadOnlyList<string> sessions, bool folderGone, CancellationToken cancellation)
    {
        HashSet<string> projects = [];

        foreach (string session in sessions)
        {
            // Read before the deletion, which takes with it the only note of what the AI tool calls the conversation.
            string? conversation = await Conversation(session, cancellation);

            if (conversation is not null)
            {
                projects.UnionWith(Folders(Path.Combine(ClaudeFolder(), "projects")).Where(project => File.Exists(Path.Combine(project, $"{conversation}.jsonl"))));
            }

            try
            {
                await host.Prompter.Delete(session, cancellation);
            }
            catch (Exception exception) when (exception is PromptSessionException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // It stays listed, so a later pruning tries again.
                continue;
            }

            if (conversation is not null)
            {
                RemoveBeside(conversation);
            }
        }

        // What Claude Code remembers about a folder goes only when no conversation is left there, which could be one the user had in it.
        foreach (string project in projects.Where(project => folderGone && Directory.Exists(project) && !Directory.EnumerateFiles(project, "*.jsonl").Any()))
        {
            Try(() => Directory.Delete(project, true));
        }
    }

    // Live AI does not tell it, so it is read from the link it stores, which also holds settings that are left alone.
    private async Task<string?> Conversation(string session, CancellationToken cancellation)
    {
        if (host.SessionStore is not { } store || !Guid.TryParse(session, out Guid id))
        {
            return null;
        }

        string link = Path.Combine(store, "Sessions", $"{id:N}.json");

        try
        {
            return File.Exists(link) && JsonNode.Parse(await File.ReadAllTextAsync(link, cancellation))?["aiSessionId"]?.GetValue<string>() is { Length: > 0 } name && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_') ? name : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // What the tools keep about a conversation apart from the conversation, which Live AI leaves.
    private void RemoveBeside(string conversation)
    {
        string claude = ClaudeFolder();

        foreach (string kind in (string[])["file-history", "session-env", "tasks"])
        {
            string folder = Path.Combine(claude, kind, conversation);

            if (Directory.Exists(folder))
            {
                Try(() => Directory.Delete(folder, true));
            }
        }

        IEnumerable<string> files = Matching(Path.Combine(claude, "debug"), $"{conversation}.txt")
            .Concat(Matching(Path.Combine(claude, "todos"), $"{conversation}*.json"))
            .Concat(Matching(Path.Combine(host.Get().CodexConfigFolder ?? Environment.GetEnvironmentVariable("CODEX_HOME") ?? Home(".codex"), "shell_snapshots"), $"{conversation}.*"));

        foreach (string file in files.ToList())
        {
            Try(() => File.Delete(file));
        }
    }

    private string ClaudeFolder() => host.Get().ClaudeConfigFolder ?? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Home(".claude");

    private string Home(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);

    private IEnumerable<string> Folders(string folder) => Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];

    private IEnumerable<string> Matching(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];

    private void Try(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
