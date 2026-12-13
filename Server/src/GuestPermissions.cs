namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a guest may do: a decision for every command, so that a command added later is refused until someone chooses.
/// </summary>
internal interface IGuestPermissions
{
    /// <summary>
    /// Gets the commands a guest may send about the one workspace its key opens.
    /// </summary>
    IReadOnlySet<RemoteCommand> Scoped { get; }

    /// <summary>
    /// Gets the commands a guest may send without naming a workspace; their answers hold nothing of other workspaces.
    /// </summary>
    IReadOnlySet<RemoteCommand> Unscoped { get; }

    /// <summary>
    /// Gets the commands only the owner may send.
    /// </summary>
    IReadOnlySet<RemoteCommand> Denied { get; }

    /// <summary>
    /// Tells why a guest may not send a request.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="workspaceId">The workspace the guest's key opens.</param>
    /// <param name="canMerge">Whether the guest's key may merge pending changes.</param>
    /// <returns>The reason, or <see langword="null" /> when the request is allowed.</returns>
    string? Refusal(RemoteRequest request, Guid workspaceId, bool canMerge = false);

    /// <summary>
    /// Tells whether a guest is told of an event.
    /// </summary>
    /// <param name="remoteEvent">The event.</param>
    /// <param name="workspaceId">The workspace the guest's key opens.</param>
    /// <returns><see langword="true" /> if the event is about that workspace.</returns>
    bool Sees(RemoteEvent remoteEvent, Guid workspaceId);

    /// <summary>
    /// Narrows the list of workspaces to the one a guest may reach.
    /// </summary>
    /// <param name="catalog">The whole catalog.</param>
    /// <param name="workspaceId">The workspace the guest's key opens.</param>
    /// <returns>A catalog holding only that workspace and what is known of it.</returns>
    WorkspaceCatalog Narrow(WorkspaceCatalog catalog, Guid workspaceId);
}

/// <inheritdoc />
internal sealed class GuestPermissions(Func<Guid, Guid?>? sessionOf = null) : IGuestPermissions
{
    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Scoped { get; } = new HashSet<RemoteCommand>
    {
        RemoteCommand.GetWorkspaceState, RemoteCommand.GetHistory, RemoteCommand.GetLoop, RemoteCommand.Prompt, RemoteCommand.QueueInput, RemoteCommand.MoveQueuedInput, RemoteCommand.EditQueuedInput, RemoteCommand.GetQueuedWork, RemoteCommand.CancelQueuedWork,
        RemoteCommand.StopWorkspace, RemoteCommand.CancelWorkspace, RemoteCommand.PauseWorkspace, RemoteCommand.ResumeAutomation, RemoteCommand.CancelLimitPause, RemoteCommand.ContinueLimitPause, RemoteCommand.SetAutoCommit,
        RemoteCommand.GetSavedInputs, RemoteCommand.GetSavedPrompts, RemoteCommand.SaveInput, RemoteCommand.TakeSavedInput, RemoteCommand.DiscardSavedInput, RemoteCommand.SetSavedInputAutoCommit, RemoteCommand.TranscribeSavedInput, RemoteCommand.UploadAttachment,
        RemoteCommand.ListFiles, RemoteCommand.SearchFiles, RemoteCommand.ReadFile, RemoteCommand.WatchWorkspace, RemoteCommand.GetGitStatus, RemoteCommand.GetGitChanges,
        RemoteCommand.GetScripts, RemoteCommand.RunScript, RemoteCommand.StopScript, RemoteCommand.SendScriptInput, RemoteCommand.RemoveScript,
        RemoteCommand.GetErrors, RemoteCommand.GetActivity, RemoteCommand.GetAgenda, RemoteCommand.MarkOpened,
        RemoteCommand.GetGitHistory, RemoteCommand.GetGitCommitChanges, RemoteCommand.GetGitDiff, RemoteCommand.GetGitBranchState, RemoteCommand.GitCommit, RemoteCommand.GenerateCommitMessage, RemoteCommand.GitReset, RemoteCommand.GitCreateBranch, RemoteCommand.GitCreateTag, RemoteCommand.GitSetRemote, RemoteCommand.GitCheckout, RemoteCommand.GitDeleteBranch, RemoteCommand.GitDeleteTag,
        RemoteCommand.GitSquash, RemoteCommand.GitRebase, RemoteCommand.GitMerge, RemoteCommand.GitFetch, RemoteCommand.GitSync, RemoteCommand.GitCancel,
        RemoteCommand.StartLoop, RemoteCommand.CancelLoop, RemoteCommand.UpdateLoop,
        RemoteCommand.CreateSideSession, RemoteCommand.RenameSideSession, RemoteCommand.DeleteSideSession, RemoteCommand.IntegrateSideSession, RemoteCommand.CancelIntegration, RemoteCommand.SetIntegrateWhenFinished, RemoteCommand.GetSessionChanges, RemoteCommand.GetSessionDiff,
        RemoteCommand.StartChange, RemoteCommand.SetChangeComplete, RemoteCommand.MergeChange
    };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Unscoped { get; } = new HashSet<RemoteCommand> { RemoteCommand.ListWorkspaces, RemoteCommand.GetUsage, RemoteCommand.RenderDiagram };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Denied { get; } = new HashSet<RemoteCommand>
    {
        RemoteCommand.CreateWorkspace, RemoteCommand.RenameWorkspace, RemoteCommand.MoveWorkspaceToFolder, RemoteCommand.GetWorkspaceSettings, RemoteCommand.SetWorkspaceSettings, RemoteCommand.GetAiEnvironment, RemoteCommand.SetAiEnvironment, RemoteCommand.ListLocalModels, RemoteCommand.ListImageModels,
        RemoteCommand.MoveWorkspace, RemoteCommand.CreateGroup, RemoteCommand.MoveGroup, RemoteCommand.RenameGroup, RemoteCommand.DeleteGroup, RemoteCommand.ShiftGroup, RemoteCommand.DeleteWorkspace, RemoteCommand.ListFolders, RemoteCommand.CreateFolder,
        RemoteCommand.CloneWorkspace,
        RemoteCommand.SetGuestKeyMerge, RemoteCommand.UpdateGuestKey, RemoteCommand.GitSetIdentity,
        RemoteCommand.UpdateServer, RemoteCommand.SetShowWork, RemoteCommand.GetResources,
        RemoteCommand.GetSwarm, RemoteCommand.SetSwarm, RemoteCommand.SetSwarmPeer, RemoteCommand.RevokeSwarmPeer, RemoteCommand.CreatePairingCode, RemoteCommand.PairWithCode, RemoteCommand.WriteDriveInvitation, RemoteCommand.ConfirmDrivePairing, RemoteCommand.SyncDrive, RemoteCommand.DelegateTask, RemoteCommand.GetSwarmTask, RemoteCommand.CancelSwarmTask, RemoteCommand.RetrySwarmTask, RemoteCommand.BringInSwarmTask, RemoteCommand.DiscardSwarmTask, RemoteCommand.SetSwarmTaskBringIn, RemoteCommand.ContinueSwarmTask, RemoteCommand.SetBringInCommit,
        RemoteCommand.SetTracking,
        RemoteCommand.CreateGuestKey, RemoteCommand.ListGuestKeys, RemoteCommand.RevokeGuestKey,
        RemoteCommand.GetIsolation, RemoteCommand.MakeIsolated, RemoteCommand.CreateSnapshot, RemoteCommand.ResetToSnapshot, RemoteCommand.DeleteSnapshot, RemoteCommand.SetGitCredential, RemoteCommand.GetIsolationSetup, RemoteCommand.ConfigureIsolation, RemoteCommand.GetIsolationInstructions
    };

    /// <inheritdoc />
    public string? Refusal(RemoteRequest request, Guid workspaceId, bool canMerge = false)
    {
        if (Unscoped.Contains(request.Command))
        {
            return null;
        }

        if (!Scoped.Contains(request.Command))
        {
            return "A guest may not do this.";
        }

        // A session of the workspace counts as the workspace itself.
        if (request.WorkspaceId != workspaceId && (request.WorkspaceId is not { } target || sessionOf?.Invoke(target) != workspaceId))
        {
            return "A guest key opens one workspace only.";
        }

        return request.Command == RemoteCommand.MergeChange && !canMerge ? "This guest key may not merge changes." : null;
    }

    /// <inheritdoc />
    public bool Sees(RemoteEvent remoteEvent, Guid workspaceId)
        // That the list changed names no workspace and tells nothing; the list a guest then reads is narrowed.
        => remoteEvent.Kind == RemoteEventKind.WorkspacesChanged || remoteEvent.WorkspaceId == workspaceId || sessionOf?.Invoke(remoteEvent.WorkspaceId) == workspaceId;

    /// <inheritdoc />
    public WorkspaceCatalog Narrow(WorkspaceCatalog catalog, Guid workspaceId)
    {
        List<WorkspaceInfo> sessions = [.. catalog.Sessions.Where(session => session.Side?.ParentId == workspaceId)];
        HashSet<Guid> visible = [workspaceId, .. sessions.Select(session => session.Id)];

        return new()
        {
            IsSandboxPartial = catalog.IsSandboxPartial,
            Groups = [],
            Workspaces = [.. catalog.Workspaces.Where(workspace => workspace.Id == workspaceId).Select(workspace => workspace with { GroupId = null })],
            Sessions = sessions,
            Looping = [.. catalog.Looping.Where(visible.Contains)],
            Busy = [.. catalog.Busy.Where(visible.Contains)],
            Queued = [.. catalog.Queued.Where(visible.Contains)],
            Finished = [.. catalog.Finished.Where(finished => visible.Contains(finished.WorkspaceId))],
            Delegations = []
        };
    }
}
