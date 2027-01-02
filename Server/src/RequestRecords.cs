namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps in the activity what the user does beside giving the AI work: git actions, stops and what happens to side sessions.
/// </summary>
internal interface IRequestRecords
{
    /// <summary>
    /// Tells how to record a request, from how things are before it is carried out.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>What records it once it succeeded, or <see langword="null" /> when it is not one that is recorded.</returns>
    Action? Prepare(RemoteRequest request);

    /// <summary>
    /// Records that the user stopped work that waits to be tried again.
    /// </summary>
    /// <param name="id">The session.</param>
    void StoppedRetrying(Guid id);
}

/// <inheritdoc />
internal sealed class RequestRecords(IActivityLog journal, IWorkspaceManager workspaces, IWorkspaceActivity activity, IWorkspaceLoops loops) : IRequestRecords
{
    private readonly int titleLimit = 200;

    /// <inheritdoc />
    public Action? Prepare(RemoteRequest request)
    {
        if (request.WorkspaceId is not { } id)
        {
            return null;
        }

        string name = request.Name?.Trim() ?? string.Empty;
        string onto = request.Base?.Trim() ?? string.Empty;
        StoredSideSession? side = workspaces.GetSide(id);
        // What happens to a side session is told in its workspace, which outlasts it.
        Guid main = side?.ParentId ?? id;
        string session = side is null ? string.Empty : $"side session \"{side.Name}\"";

        return request.Command switch
        {
            RemoteCommand.GitCommit => Git(id, $"Committed: {request.Text?.Trim().Split('\n')[0]}"),
            RemoteCommand.GitReset => Git(id, "Discarded uncommitted changes"),
            RemoteCommand.GitCreateBranch => Git(id, $"Created branch {name}"),
            RemoteCommand.GitCreateTag => Git(id, $"Created tag {name}"),
            RemoteCommand.GitSetRemote => Git(id, $"Set the remote to {WithoutCredentials(request.Url?.Trim() ?? string.Empty)}"),
            RemoteCommand.GitCheckout => Git(id, request.Force == true ? $"Discarded changes and checked out {name}" : $"Checked out {name}"),
            RemoteCommand.GitDeleteBranch => Git(id, $"Deleted branch {name}"),
            RemoteCommand.GitDeleteTag => Git(id, $"Deleted tag {name}"),
            RemoteCommand.GitSquash => Git(id, $"Squashed {name}"),
            RemoteCommand.GitRebase => Git(id, $"Rebased {name} onto {onto}"),
            RemoteCommand.GitMerge => Git(id, $"Merged {name} into {onto}"),
            RemoteCommand.GitCancel => Record(id, ActivitySource.Stop, "Cancelled a git action"),
            RemoteCommand.StopWorkspace when activity.Get(id) != WorkspaceState.Ready => Record(id, ActivitySource.Stop, activity.Get(id) == WorkspaceState.Managing ? "Stopped a git action" : "Stopped the AI"),
            RemoteCommand.CancelWorkspace when activity.Get(id) != WorkspaceState.Ready => Record(id, ActivitySource.Stop, "Stopped the AI and reverted its changes"),
            RemoteCommand.CancelLoop when loops.Get(id) is not null => Record(id, ActivitySource.Stop, "Cancelled the loop"),
            RemoteCommand.CancelLimitPause => Record(id, ActivitySource.Stop, "Cancelled the auto pause"),
            RemoteCommand.DeleteSideSession when side is not null => Record(main, ActivitySource.Action, $"Deleted {session}"),
            RemoteCommand.CancelIntegration when side is not null => Record(main, ActivitySource.Action, $"Cancelled bringing in {session}"),
            RemoteCommand.ResetToSnapshot => Record(id, ActivitySource.Action, $"Reset to snapshot {name}"),
            _ => null
        };
    }

    /// <inheritdoc />
    public void StoppedRetrying(Guid id) => Record(id, ActivitySource.Stop, "Stopped retrying")();

    private Action Git(Guid id, string title) => Record(id, ActivitySource.Git, title);

    private Action Record(Guid id, ActivitySource source, string title) => () =>
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        journal.Add(id, new ActivityEntry { Id = Guid.NewGuid(), StartedAt = now, EndedAt = now, Source = source, Title = title.Length > titleLimit ? $"{title[..titleLimit]}..." : title, Outcome = ActivityOutcome.Done });
    };

    // An address may carry a password, which the activity is not the place for.
    private string WithoutCredentials(string url) => Uri.TryCreate(url, UriKind.Absolute, out Uri? address) && address.UserInfo.Length > 0 ? url.Replace($"{address.UserInfo}@", string.Empty, StringComparison.Ordinal) : url;
}
