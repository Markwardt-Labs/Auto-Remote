namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Decides which of the conversations the server started are deleted, with all that their tool keeps of them.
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
internal sealed class SessionRecords(IPrompterHost host, IWorkspaceManager workspaces) : ISessionRecords
{
    private readonly StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <inheritdoc />
    public async Task Forget(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        List<string> sessions = workspace.SessionId is { } current ? [current] : [];
        bool shared = (await Workspaces(cancellation)).Any(other => other.Id != workspace.Id && Same(other.Folder, workspace.Folder));

        if (!shared)
        {
            sessions.AddRange((await Stored(cancellation)).Where(info => Same(info.WorkspacePath, workspace.Folder)).Select(info => info.Id).Except(sessions));
        }

        foreach (string session in sessions)
        {
            try
            {
                await host.Prompter.Delete(session, cancellation);
            }
            catch (Exception exception) when (exception is PromptException or ArgumentException)
            {
                // It stays listed, so a later pruning tries again.
            }
        }
    }

    /// <inheritdoc />
    public async Task Prune(TimeSpan unused, TimeSpan withoutWorkspaces, CancellationToken cancellation)
    {
        IReadOnlyList<WorkspaceInfo> known = await Workspaces(cancellation);

        try
        {
            await host.Prompter.Prune(known.Count > 0 ? unused : withoutWorkspaces, info => known.All(workspace => workspace.SessionId != info.Id && !Same(info.WorkspacePath, workspace.Folder)), cancellation);
        }
        catch (PromptException)
        {
        }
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
        catch (Exception exception) when (exception is PromptException or InvalidOperationException)
        {
            return [];
        }
    }

    private bool Same(string first, string second) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), comparison);
}
