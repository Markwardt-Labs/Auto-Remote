namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps in the activity what people do themselves beside giving the AI work: git actions, scripts, stops and what happens to side sessions and changes.
/// </summary>
internal interface IRequestRecords
{
    /// <summary>
    /// Tells how to record a request, from how things are before it is carried out.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="requester">Who made it.</param>
    /// <returns>What records it once it succeeded, or <see langword="null" /> when it is not one that is recorded.</returns>
    Action? Prepare(RemoteRequest request, Contributor requester);

    /// <summary>
    /// Records that someone stopped work that waits to be tried again.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="requester">Who did.</param>
    void StoppedRetrying(Guid id, Contributor requester);
}

/// <inheritdoc />
internal sealed class RequestRecords(IActivityLog journal, IWorkspaceManager workspaces, IWorkspaceActivity activity, IWorkspaceLoops loops) : IRequestRecords
{
    private readonly int titleLimit = 200;

    /// <inheritdoc />
    public Action? Prepare(RemoteRequest request, Contributor requester)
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
        string session = side is null ? string.Empty : side.Title is { } title ? $"change \"{title}\"" : $"side session \"{side.Name}\"";

        return request.Command switch
        {
            RemoteCommand.GitCommit => Git(id, $"Committed: {request.Text?.Trim().Split('\n')[0]}", requester),
            RemoteCommand.GitReset => Git(id, "Discarded uncommitted changes", requester),
            RemoteCommand.GitCreateBranch => Git(id, $"Created branch {name}", requester),
            RemoteCommand.GitCreateTag => Git(id, $"Created tag {name}", requester),
            RemoteCommand.GitSetRemote => Git(id, $"Set the remote to {WithoutCredentials(request.Url?.Trim() ?? string.Empty)}", requester),
            RemoteCommand.GitCheckout => Git(id, request.Force == true ? $"Discarded changes and checked out {name}" : $"Checked out {name}", requester),
            RemoteCommand.GitDeleteBranch => Git(id, $"Deleted branch {name}", requester),
            RemoteCommand.GitDeleteTag => Git(id, $"Deleted tag {name}", requester),
            RemoteCommand.GitSquash => Git(id, $"Squashed {name}", requester),
            RemoteCommand.GitRebase => Git(id, $"Rebased {name} onto {onto}", requester),
            RemoteCommand.GitMerge => Git(id, $"Merged {name} into {onto}", requester),
            RemoteCommand.RunScript => Record(id, ActivitySource.Script, $"Ran {request.Path}", requester),
            RemoteCommand.StopScript => Record(id, ActivitySource.Script, $"Stopped {request.Path}", requester),
            RemoteCommand.GitCancel => Record(id, ActivitySource.Stop, "Cancelled a git action", requester),
            RemoteCommand.StopWorkspace when activity.Get(id) != WorkspaceState.Ready => Record(id, ActivitySource.Stop, activity.Get(id) == WorkspaceState.Managing ? "Stopped a git action" : "Stopped the AI", requester),
            RemoteCommand.CancelWorkspace when activity.Get(id) != WorkspaceState.Ready => Record(id, ActivitySource.Stop, "Stopped the AI and reverted its changes", requester),
            RemoteCommand.CancelLoop when loops.Get(id) is not null => Record(id, ActivitySource.Stop, "Cancelled the loop", requester),
            RemoteCommand.CancelQueuedWork => Record(id, ActivitySource.Stop, "Cancelled waiting work", requester),
            RemoteCommand.CancelLimitPause => Record(id, ActivitySource.Stop, "Cancelled the auto pause", requester),
            RemoteCommand.DeleteSideSession when side is not null => Record(main, ActivitySource.Action, $"Deleted {session}", requester),
            RemoteCommand.MergeChange when side is not null => Record(main, ActivitySource.Action, $"Asked to merge {session}", requester),
            RemoteCommand.SetChangeComplete when side is not null => Record(main, ActivitySource.Action, $"Marked {session} {(request.Enabled == true ? "complete" : "incomplete")}", requester),
            RemoteCommand.CancelIntegration when side is not null => Record(main, ActivitySource.Action, $"Cancelled bringing in {session}", requester),
            RemoteCommand.ResetToSnapshot => Record(id, ActivitySource.Action, $"Reset to snapshot {name}", requester),
            _ => null
        };
    }

    /// <inheritdoc />
    public void StoppedRetrying(Guid id, Contributor requester) => Record(id, ActivitySource.Stop, "Stopped retrying", requester)();

    private Action Git(Guid id, string title, Contributor requester) => Record(id, ActivitySource.Git, title, requester);

    private Action Record(Guid id, ActivitySource source, string title, Contributor requester) => () =>
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        IReadOnlyList<Contributor> by = [requester];
        journal.Add(id, new ActivityEntry { Id = Guid.NewGuid(), StartedAt = now, EndedAt = now, Source = source, Title = title.Length > titleLimit ? $"{title[..titleLimit]}..." : title, Outcome = ActivityOutcome.Done, Sender = by.Label });
    };

    // An address may carry a password, which the activity is not the place for.
    private string WithoutCredentials(string url) => Uri.TryCreate(url, UriKind.Absolute, out Uri? address) && address.UserInfo.Length > 0 ? url.Replace($"{address.UserInfo}@", string.Empty, StringComparison.Ordinal) : url;
}
