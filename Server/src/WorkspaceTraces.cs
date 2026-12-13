namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Removes what the server added to a workspace's folder and its repository, which matters when the workspace is deleted but its files stay.
/// </summary>
internal interface IWorkspaceTraces
{
    /// <summary>
    /// Removes the copies of attached files, the server's git references and its files in the git folder, keeping what another workspace of the same folder or repository still uses. The user's own files, commits, branches and stashes are not touched. It never fails.
    /// </summary>
    /// <param name="workspace">The workspace being deleted.</param>
    /// <param name="cancellation">Cancels the removal.</param>
    /// <returns>A task that completes once they are removed.</returns>
    Task Remove(WorkspaceInfo workspace, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class WorkspaceTraces(IWorkspaceManager workspaces, IGitService git, IAgentCommits? agents, ILog log) : IWorkspaceTraces
{
    /// <inheritdoc />
    public async Task Remove(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        try
        {
            List<string> others = [.. (await workspaces.List(cancellation)).Workspaces.Where(other => other.Id != workspace.Id).Select(other => other.Folder)];

            if (!others.Contains(workspace.Folder))
            {
                DirectoryInfo copies = new(Path.Combine(workspace.Folder, ".auto-remote-attachments"));

                if (copies.Exists && copies.LinkTarget is null)
                {
                    copies.Delete(true);
                }
            }

            // The repository of an isolated workspace was in its machine, which is gone.
            if (workspace.IsIsolated || !Directory.Exists(workspace.Folder) || await GitFolders(workspace.Folder, cancellation) is not (string own, string common))
            {
                return;
            }

            if (agents is not null)
            {
                await agents.Forget(workspace.Folder, cancellation);
            }

            foreach (string other in others.Where(Directory.Exists))
            {
                if (await GitFolders(other, cancellation) is (_, string used) && used == common)
                {
                    return;
                }
            }

            GitOutput references = await git.Run(workspace.Folder, ["for-each-ref", "--format=%(refname)", "refs/auto-remote"], cancellation);

            foreach (string reference in references.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                await git.Run(workspace.Folder, ["update-ref", "-d", reference], cancellation);
            }

            foreach (string folder in (string[])[Path.Combine(own, "auto-remote"), Path.Combine(common, "auto-remote")])
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
            log.Write($"What was added to '{workspace.Folder}' could not all be removed: {exception.Message}");
        }
    }

    private async Task<(string Own, string Common)?> GitFolders(string folder, CancellationToken cancellation)
    {
        GitOutput own = await git.Run(folder, ["rev-parse", "--absolute-git-dir"], cancellation);
        GitOutput common = await git.Run(folder, ["rev-parse", "--path-format=absolute", "--git-common-dir"], cancellation);
        return own.ExitCode == 0 && common.ExitCode == 0 ? (own.Output.Trim(), common.Output.Trim()) : null;
    }
}
