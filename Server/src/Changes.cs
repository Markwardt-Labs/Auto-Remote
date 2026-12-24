namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The changes of a workspace tracked in managed mode. The user works in changes without seeing git: a change is a branch with a session of its own, which starts as an empty commit holding the title the AI gave the request, gets a commit with a regenerated title whenever its session finishes work, and ends by being merged into the workspace's main line as one commit.
/// </summary>
internal interface IChanges
{
    /// <summary>
    /// Sets how a workspace is tracked. Managed mode makes the folder a repository with a commit, and an identity of its own when git knows none, since nobody sees git to set them.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="tracking">The mode.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace as it now is.</returns>
    /// <exception cref="RequestException">The workspace is a side session, or the folder cannot be tracked in managed mode.</exception>
    Task<WorkspaceInfo> SetTracking(Guid id, TrackingMode tracking, CancellationToken cancellation);

    /// <summary>
    /// Starts a change: the AI titles the request, and a session on a branch of its own is made, whose first task is the request.
    /// </summary>
    /// <param name="mainId">The workspace.</param>
    /// <param name="request">What the user asked for.</param>
    /// <param name="author">Who asked, the author of the change.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <param name="loop">How the request is repeated, or <see langword="null" /> to send it once.</param>
    /// <param name="marks">What the change is marked with, or <see langword="null" /> for nothing.</param>
    /// <param name="title">The title, which the AI writes from the request when omitted.</param>
    /// <returns>The session of the pending change.</returns>
    /// <exception cref="RequestException">The workspace is not tracked in managed mode, or the title or the session could not be made.</exception>
    Task<WorkspaceInfo> Start(Guid mainId, string request, Contributor author, CancellationToken cancellation, string? title = null, LoopSettings? loop = null, ChangeMarks? marks = null);

    /// <summary>
    /// Marks a complete pending change to be merged. The integration of the workspace takes the marked changes one at a time: it squashes the branch of the change, rebases it onto the main line with the AI of the workspace resolving conflicts, fast-forwards the main line to it, deletes the branch and removes the session of the change.
    /// </summary>
    /// <param name="id">The session of the change.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that completes once the change is marked.</returns>
    /// <exception cref="RequestException">The session is no change, is not complete or has work under way or waiting.</exception>
    Task Merge(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Marks a pending change complete or incomplete. A change that is marked to be merged stays complete.
    /// </summary>
    /// <param name="id">The session of the change.</param>
    /// <param name="complete">Whether it is complete.</param>
    /// <param name="isOwner">Whether the owner marks it, not a guest.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <param name="endsLoop">Whether a loop that waits for its next run is cancelled rather than refused.</param>
    /// <returns>The session as it now is.</returns>
    /// <exception cref="RequestException">The session is no change, has work under way or waiting, is closed or is being merged.</exception>
    Task<WorkspaceInfo> SetComplete(Guid id, bool complete, bool isOwner, CancellationToken cancellation, bool endsLoop = false);

    /// <summary>
    /// Goes on with the changes that were marked to be merged before the server stopped.
    /// </summary>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that completes once the integrations are started.</returns>
    Task Resume(CancellationToken cancellation);

    /// <summary>
    /// Reads the changes that were merged, the newest first.
    /// </summary>
    /// <param name="id">The workspace, or a session of it.</param>
    /// <param name="skip">How many to skip.</param>
    /// <param name="limit">How many to return.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>One commit per change, in a straight line.</returns>
    Task<GitHistory> History(Guid id, int skip, int limit, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class Changes : IChanges
{
    public Changes(IWorkspaceManager workspaces, ISideSessions sideSessions, ISideSessionRepository repository, IGitService git, IWorkspaceVersioning versioning, IWorkspaceActivity activity, IChangeGate gate, IIsolation? isolation = null, ICommitCredits? credits = null, Func<Guid, Task>? merged = null)
    {
        this.workspaces = workspaces;
        this.sideSessions = sideSessions;
        this.repository = repository;
        this.git = git;
        this.versioning = versioning;
        this.activity = activity;
        this.isolation = isolation;
        this.credits = credits;
        this.merged = merged;
        this.gate = gate;
    }

    private readonly IWorkspaceManager workspaces;

    private readonly ISideSessions sideSessions;

    private readonly ISideSessionRepository repository;

    private readonly IGitService git;

    private readonly IWorkspaceVersioning versioning;

    private readonly IWorkspaceActivity activity;

    private readonly IChangeGate gate;

    private readonly IIsolation? isolation;

    private readonly ICommitCredits? credits;

    private readonly Func<Guid, Task>? merged;

    private readonly HashSet<Guid> integrating = [];

    private readonly string name = "Auto Remote";

    private readonly string email = "auto-remote@localhost";

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetTracking(Guid id, TrackingMode tracking, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);

        if (workspace.Side is not null)
        {
            throw new RequestException("This is a side session. Set the tracking of its workspace instead.");
        }

        if (workspace.Tracking == TrackingMode.Managed && tracking != TrackingMode.Managed && workspaces.Sides(id).Any(entry => entry.Side.Title is not null))
        {
            throw new RequestException("Merge or delete the pending changes of this workspace before changing how it is tracked.");
        }

        if (tracking == TrackingMode.Managed && workspace.Tracking != TrackingMode.Managed)
        {
            await Prepare(workspace, cancellation);

            if (await git.HasChangesToCommit(workspace.Folder, cancellation))
            {
                throw new RequestException("The workspace has uncommitted changes. Commit or discard them before tracking it simply.");
            }
        }

        if (tracking != TrackingMode.Managed && workspaces.GetCycles(id) is { Count: > 0 })
        {
            throw new RequestException("Delete the change cycles of this workspace before changing how it is tracked.");
        }

        return await workspaces.SetTracking(id, tracking, cancellation);
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> Start(Guid mainId, string request, Contributor author, CancellationToken cancellation, string? title = null, LoopSettings? loop = null, ChangeMarks? marks = null)
    {
        WorkspaceInfo main = await workspaces.Get(mainId, cancellation);
        RequireManaged(main);

        if (string.IsNullOrWhiteSpace(request))
        {
            throw new RequestException("Describe the change.");
        }

        await Prepare(main, cancellation);
        string named = title ?? await versioning.ChangeTitle(main, PromptPart.Split(request).Body.Trim(), cancellation);
        return await sideSessions.CreateChange(mainId, named, request.Trim(), author, cancellation, loop, marks);
    }

    /// <inheritdoc />
    public async Task Merge(Guid id, CancellationToken cancellation)
    {
        using IDisposable turn = await gate.Enter(id, cancellation);
        await MarkToMerge(id, cancellation);
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetComplete(Guid id, bool complete, bool isOwner, CancellationToken cancellation, bool endsLoop = false)
    {
        using IDisposable turn = await gate.Enter(id, cancellation);
        StoredSideSession side = Change(id);

        if (side.Phase is ChangePhase.Merging or ChangePhase.Closed)
        {
            throw new RequestException(side.WorkRefusal!);
        }

        if (complete)
        {
            await gate.RequireSettled(id, endsLoop, cancellation);
        }

        // Whatever work was done before is spent, so that a change marked incomplete is not at once marked complete again.
        await workspaces.UpdateSide(id, current => current with { IsComplete = complete, CompletionDue = false });

        AutoMergeMode mode = complete ? (await workspaces.Get(side.ParentId, cancellation)).AutoMerge : AutoMergeMode.Off;

        if (complete && side.AutoMerge || mode == AutoMergeMode.On || mode == AutoMergeMode.Owner && isOwner)
        {
            await MarkToMerge(id, cancellation);
        }

        return await workspaces.Get(id, cancellation);
    }

    private StoredSideSession Change(Guid id) => workspaces.GetSide(id) is { Title: not null } found ? found : throw new RequestException("This is not a change.");

    // Called with the turn on the change held, so that nothing is given to it between the look at it and the mark.
    private async Task MarkToMerge(Guid id, CancellationToken cancellation)
    {
        StoredSideSession side = Change(id);

        if (side.Phase != ChangePhase.Complete)
        {
            throw new RequestException(side.Phase == ChangePhase.Open ? "Mark the change complete before merging it." : side.WorkRefusal!);
        }

        await gate.RequireSettled(id, false, cancellation);
        await RequireCleanMain(await workspaces.Get(side.ParentId, cancellation), cancellation);
        await gate.StopScripts(id);
        await workspaces.UpdateSide(id, current => current with { IsMerging = true, Error = null });
        Integrate(side.ParentId);
    }

    /// <inheritdoc />
    public async Task Resume(CancellationToken cancellation)
    {
        WorkspaceCatalog catalog = await workspaces.List(cancellation);

        foreach (Guid main in catalog.Sessions.Where(session => session.Side is { IsMerging: true }).Select(session => session.Side!.ParentId).Distinct())
        {
            Integrate(main);
        }
    }

    private void Integrate(Guid mainId)
    {
        lock (integrating)
        {
            if (!integrating.Add(mainId))
            {
                return;
            }
        }

        _ = Task.Run(() => Integrating(mainId));
    }

    private async Task Integrating(Guid mainId)
    {
        try
        {
            while (true)
            {
                WorkspaceCatalog catalog = await workspaces.List(CancellationToken.None);
                WorkspaceInfo? next = catalog.Sessions.FirstOrDefault(session => session.Side is { IsMerging: true } side && side.ParentId == mainId);

                if (next is null)
                {
                    break;
                }

                try
                {
                    await WaitForMachine(mainId);
                    await MergeNow(next.Id, CancellationToken.None);

                    if (merged is not null)
                    {
                        await merged(next.Id);
                    }

                    await sideSessions.Delete(next.Id);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    await workspaces.UpdateSide(next.Id, current => current with { IsMerging = false, Error = exception.Message });
                }
            }
        }
        finally
        {
            lock (integrating)
            {
                integrating.Remove(mainId);
            }
        }
    }

    private async Task MergeNow(Guid id, CancellationToken cancellation)
    {
        StoredSideSession side = workspaces.GetSide(id) is { Title: not null } found ? found : throw new RequestException("This is not a change.");
        WorkspaceInfo main = await workspaces.Get(side.ParentId, cancellation);
        RequireManaged(main);

        if (side.State != SideSessionState.Ready)
        {
            throw new RequestException("The change is not ready to be merged.");
        }

        if (activity.Get(id) != WorkspaceState.Ready)
        {
            throw new RequestException("The change is still being worked on.");
        }

        string source = repository.Branch(id);

        // A merge the server was stopped in the middle of leaves the workspace in the middle of a rebase or merge, which is undone first.
        await git.Run(main.Folder, ["rebase", "--abort"], cancellation);
        await git.Run(main.Folder, ["merge", "--abort"], cancellation);

        string target = side.MergeTarget ?? (await git.Status(main.Folder, cancellation)).Branch ?? throw new RequestException("The workspace has no branch checked out to merge into.");

        if (side.MergeTarget is null)
        {
            await workspaces.UpdateSide(id, current => current with { MergeTarget = target });
        }
        else if ((await git.Status(main.Folder, cancellation)).Branch != target)
        {
            Check(await git.Run(main.Folder, ["checkout", "--quiet", target], cancellation));
        }

        await RequireCleanMain(main, cancellation);

        // The branch is gone when an earlier run got as far as deleting it, so there is nothing left to merge.
        if ((await git.Run(main.Folder, ["rev-parse", "--verify", "--quiet", $"refs/heads/{source}"], cancellation)).ExitCode != 0)
        {
            return;
        }

        // The squash is credited as recorded, whoever is named by the commits the change went through.
        using IDisposable? signed = credits?.Use((await credits.Automatic(id, cancellation)) with { IsWhole = true });

        // What the session left uncommitted belongs to the change.
        if (await git.HasChangesToCommit(side.Folder, cancellation))
        {
            await git.Commit(side.Folder, side.Title!, cancellation);
        }

        // Git rebases a branch only where it is checked out, and a branch checked out in the session's folder cannot be checked out in the workspace's.
        Check(await git.Run(side.Folder, ["checkout", "--detach", "--quiet"], cancellation));

        try
        {
            await versioning.Merge(main, source, target, side.Title, cancellation);

            // The workspace itself always shows the newest state of the main line.
            Check(await git.Run(main.Folder, ["checkout", "--quiet", target], cancellation));
        }
        catch
        {
            await git.Run(side.Folder, ["checkout", "--quiet", source], CancellationToken.None);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<GitHistory> History(Guid id, int skip, int limit, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);
        WorkspaceInfo main = workspace.Side is { } side ? await workspaces.Get(side.ParentId, cancellation) : workspace;
        return await git.MainLine(main.Folder, skip, limit, cancellation);
    }

    private async Task RequireCleanMain(WorkspaceInfo main, CancellationToken cancellation)
    {
        if (await git.HasChangesToCommit(main.Folder, cancellation))
        {
            throw new RequestException("The workspace has changes that are not part of a change. Discard them to merge.");
        }
    }

    private async Task WaitForMachine(Guid mainId)
    {
        for (int attempt = 0; attempt < 150 && isolation is not null && workspaces.GetIsolated(mainId) is not null && !isolation.IsReady(mainId); attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private void RequireManaged(WorkspaceInfo workspace)
    {
        if (workspace.Tracking != TrackingMode.Managed || workspace.Side is not null)
        {
            throw new RequestException("Changes are made in a workspace that is tracked in managed mode.");
        }
    }

    private async Task Prepare(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        string folder = workspace.Folder;

        if ((await git.Run(folder, ["rev-parse", "--show-toplevel"], cancellation)).ExitCode != 0)
        {
            Check(await git.Run(folder, ["init", "--quiet"], cancellation));
        }

        // Nobody sees git in managed mode to give it a name, so the repository gets one of its own where it has none.
        if ((await git.Run(folder, ["config", "user.name"], cancellation)).Output.Trim().Length == 0)
        {
            Check(await git.Run(folder, ["config", "--local", "user.name", name], cancellation));
        }

        if ((await git.Run(folder, ["config", "user.email"], cancellation)).Output.Trim().Length == 0)
        {
            Check(await git.Run(folder, ["config", "--local", "user.email", email], cancellation));
        }

        if ((await git.Run(folder, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellation)).ExitCode != 0)
        {
            await git.CommitAlways(folder, "Start tracking changes", cancellation);
        }

        await repository.RequireRepository(folder, cancellation);

        if ((await git.Status(folder, cancellation)).Branch is null)
        {
            throw new RequestException("Managed tracking needs a branch checked out in the workspace.");
        }
    }

    private void Check(GitOutput result)
    {
        if (result.ExitCode != 0)
        {
            string reason = (result.Error.Trim().Length > 0 ? result.Error : result.Output).Trim();
            throw new RequestException(reason.Length > 0 ? reason : "Git failed.");
        }
    }
}
