namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a guest may do: a decision for every command, so that a command added later is refused until someone chooses.
/// </summary>
internal interface IGuestPermissions
{
    /// <summary>
    /// Gets the commands of the tracker that every level may send about the workspace.
    /// </summary>
    IReadOnlySet<RemoteCommand> Reporting { get; }

    /// <summary>
    /// Gets the commands of the tracker that change none of its content, which are all someone without an account may send where they may not write.
    /// </summary>
    IReadOnlySet<RemoteCommand> Viewing { get; }

    /// <summary>
    /// Gets the commands every account may send and nobody without one: about itself, what it tracks and the files of prompts it may edit.
    /// </summary>
    IReadOnlySet<RemoteCommand> Profile { get; }

    /// <summary>
    /// Gets the commands a guest from Developer up may send about the one workspace its key opens.
    /// </summary>
    IReadOnlySet<RemoteCommand> Scoped { get; }

    /// <summary>
    /// Gets the commands an Admin account may also send.
    /// </summary>
    IReadOnlySet<RemoteCommand> Administering { get; }

    /// <summary>
    /// Gets the commands an account from Manager up may also send, about invite links and accounts below its own level.
    /// </summary>
    IReadOnlySet<RemoteCommand> Managing { get; }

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
    /// <param name="workspaceId">The workspace the connection reaches.</param>
    /// <param name="access">What the connection may do, a Developer's when omitted.</param>
    /// <returns>The reason, or <see langword="null" /> when the request is allowed.</returns>
    string? Refusal(RemoteRequest request, Guid workspaceId, GuestAccess? access = null);

    /// <summary>
    /// Tells whether a guest is told of an event.
    /// </summary>
    /// <param name="remoteEvent">The event.</param>
    /// <param name="workspaceId">The workspace the guest's key opens.</param>
    /// <param name="level">The guest's level; a Reporter is told only of the tracker.</param>
    /// <returns><see langword="true" /> if the guest may be told of it.</returns>
    bool Sees(RemoteEvent remoteEvent, Guid workspaceId, GuestLevel level = GuestLevel.Developer);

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
    public IReadOnlySet<RemoteCommand> Reporting { get; } = new HashSet<RemoteCommand> { RemoteCommand.ListChanges, RemoteCommand.GetChange, RemoteCommand.CreateChange, RemoteCommand.CommentChange, RemoteCommand.EditPreparedPrompt, RemoteCommand.SeeChange, RemoteCommand.GetChangeFile, RemoteCommand.SearchChanges };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Viewing { get; } = new HashSet<RemoteCommand> { RemoteCommand.ListChanges, RemoteCommand.GetChange, RemoteCommand.SeeChange, RemoteCommand.GetChangeFile, RemoteCommand.SearchChanges };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Profile { get; } = new HashSet<RemoteCommand> { RemoteCommand.UpdateProfile, RemoteCommand.SignOut, RemoteCommand.TrackChange, RemoteCommand.SetPromptFile };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Administering { get; } = new HashSet<RemoteCommand> { RemoteCommand.GetWorkspaceSettings, RemoteCommand.SetWorkspaceSettings, RemoteCommand.SetAccountSettings };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Managing { get; } = new HashSet<RemoteCommand>
    {
        RemoteCommand.ListMembers, RemoteCommand.SetMemberLevel, RemoteCommand.SetMemberVerified, RemoteCommand.ApproveMember, RemoteCommand.SetMemberActive, RemoteCommand.DeleteMember, RemoteCommand.CreatePasswordReset,
        RemoteCommand.CreateInvite, RemoteCommand.UpdateInvite, RemoteCommand.RevokeInvite, RemoteCommand.BlockVisitor, RemoteCommand.UnblockVisitor
    };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Scoped { get; } = new HashSet<RemoteCommand>
    {
        RemoteCommand.GetWorkspaceState, RemoteCommand.GetHistory, RemoteCommand.GetLoop, RemoteCommand.Prompt, RemoteCommand.QueueInput, RemoteCommand.MoveQueuedInput, RemoteCommand.GetQueuedWork, RemoteCommand.CancelQueuedWork,
        RemoteCommand.StopWorkspace, RemoteCommand.CancelWorkspace, RemoteCommand.PauseWorkspace, RemoteCommand.ResumeAutomation, RemoteCommand.CancelLimitPause, RemoteCommand.ContinueLimitPause, RemoteCommand.SetAutoCommit,
        RemoteCommand.GetSavedInputs, RemoteCommand.GetSavedPrompts, RemoteCommand.SaveInput, RemoteCommand.DiscardSavedInput, RemoteCommand.TranscribeSavedInput, RemoteCommand.UploadAttachment,
        RemoteCommand.ListFiles, RemoteCommand.SearchFiles, RemoteCommand.ReadFile, RemoteCommand.WatchWorkspace, RemoteCommand.GetGitStatus, RemoteCommand.GetGitChanges,
        RemoteCommand.GetScripts, RemoteCommand.RunScript, RemoteCommand.StopScript, RemoteCommand.SendScriptInput, RemoteCommand.RemoveScript,
        RemoteCommand.GetErrors, RemoteCommand.GetActivity, RemoteCommand.GetAgenda, RemoteCommand.MarkOpened,
        RemoteCommand.GetGitHistory, RemoteCommand.GetGitCommitChanges, RemoteCommand.GetGitDiff, RemoteCommand.GetGitBranchState, RemoteCommand.GitCommit, RemoteCommand.GenerateCommitMessage, RemoteCommand.GitReset, RemoteCommand.GitCreateBranch, RemoteCommand.GitCreateTag, RemoteCommand.GitSetRemote, RemoteCommand.GitCheckout, RemoteCommand.GitDeleteBranch, RemoteCommand.GitDeleteTag,
        RemoteCommand.GitSquash, RemoteCommand.GitRebase, RemoteCommand.GitMerge, RemoteCommand.GitFetch, RemoteCommand.GitSync, RemoteCommand.GitCancel,
        RemoteCommand.StartLoop, RemoteCommand.CancelLoop, RemoteCommand.UpdateLoop, RemoteCommand.ListModels,
        RemoteCommand.CreateSideSession, RemoteCommand.Speculate, RemoteCommand.RenameSideSession, RemoteCommand.DeleteSideSession, RemoteCommand.IntegrateSideSession, RemoteCommand.CancelIntegration, RemoteCommand.SetIntegrateWhenFinished, RemoteCommand.GetSessionChanges, RemoteCommand.GetSessionDiff,
        RemoteCommand.StartChange, RemoteCommand.SetChangeComplete, RemoteCommand.MergeChange, RemoteCommand.SetChangeAutoComplete, RemoteCommand.SetChangeAutoMerge, RemoteCommand.SaveCycle, RemoteCommand.SetCycleEnabled, RemoteCommand.DeleteCycle,
        RemoteCommand.SetCommentsLocked, RemoteCommand.AddPreparedPrompt, RemoteCommand.RemovePreparedPrompt, RemoteCommand.SendPreparedPrompt, RemoteCommand.SetPromptAccess, RemoteCommand.DeleteChange,
        RemoteCommand.CloseChange, RemoteCommand.ReopenChange, RemoteCommand.DeleteComment
    };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Unscoped { get; } = new HashSet<RemoteCommand> { RemoteCommand.ListWorkspaces, RemoteCommand.GetUsage, RemoteCommand.RenderDiagram };

    /// <inheritdoc />
    public IReadOnlySet<RemoteCommand> Denied { get; } = new HashSet<RemoteCommand>
    {
        RemoteCommand.CreateWorkspace, RemoteCommand.RenameWorkspace, RemoteCommand.MoveWorkspaceToFolder, RemoteCommand.GetAiEnvironment, RemoteCommand.SetAiEnvironment, RemoteCommand.ListLocalModels, RemoteCommand.ListImageModels,
        RemoteCommand.MoveWorkspace, RemoteCommand.CreateGroup, RemoteCommand.MoveGroup, RemoteCommand.RenameGroup, RemoteCommand.DeleteGroup, RemoteCommand.ShiftGroup, RemoteCommand.DeleteWorkspace, RemoteCommand.ListFolders, RemoteCommand.CreateFolder,
        RemoteCommand.CloneWorkspace,
        RemoteCommand.CreateGuestKey, RemoteCommand.ListGuestKeys, RemoteCommand.RevokeGuestKey, RemoteCommand.UpdateGuestKey, RemoteCommand.SetLinkName, RemoteCommand.GitSetIdentity,
        RemoteCommand.UpdateServer, RemoteCommand.SetShowWork, RemoteCommand.GetResources,
        RemoteCommand.SetBringInCommit,
        RemoteCommand.SetTracking,
        RemoteCommand.GetIsolation, RemoteCommand.MakeIsolated, RemoteCommand.CreateSnapshot, RemoteCommand.ResetToSnapshot, RemoteCommand.DeleteSnapshot, RemoteCommand.SetGitCredential, RemoteCommand.GetIsolationSetup, RemoteCommand.ConfigureIsolation, RemoteCommand.GetIsolationInstructions
    };

    /// <inheritdoc />
    public string? Refusal(RemoteRequest request, Guid workspaceId, GuestAccess? access = null)
    {
        access ??= new();
        string refused = "A guest may not do this.";

        if (access.IsAnonymous)
        {
            if (!(access.CanWrite ? Reporting : Viewing).Contains(request.Command))
            {
                return "Sign in to do this.";
            }
        }
        else if (Profile.Contains(request.Command))
        {
            if (!access.IsAccount)
            {
                return refused;
            }
        }
        else if (access.Level == GuestLevel.Reporter)
        {
            if (!Reporting.Contains(request.Command))
            {
                return "A Reporter only reports changes and comments on them, in the web page.";
            }
        }
        else if (Unscoped.Contains(request.Command))
        {
            return null;
        }
        else if (Administering.Contains(request.Command) || Managing.Contains(request.Command))
        {
            bool allowed = access.IsAccount && access.Level >= (Administering.Contains(request.Command) ? GuestLevel.Admin : GuestLevel.Manager);
            return !allowed ? refused : request.WorkspaceId == workspaceId ? null : "You can only reach one workspace.";
        }
        else if (!Scoped.Contains(request.Command) && !Reporting.Contains(request.Command))
        {
            return refused;
        }

        // A session of the workspace counts as the workspace itself.
        if (request.WorkspaceId != workspaceId && (request.WorkspaceId is not { } target || sessionOf?.Invoke(target) != workspaceId))
        {
            return "You can only reach one workspace.";
        }

        return null;
    }

    /// <inheritdoc />
    public bool Sees(RemoteEvent remoteEvent, Guid workspaceId, GuestLevel level = GuestLevel.Developer)
    {
        if (remoteEvent.Kind == RemoteEventKind.MembersChanged && level < GuestLevel.Manager)
        {
            return false;
        }

        // The chat, files and output of the workspace are not a Reporter's to see.
        if (level == GuestLevel.Reporter)
        {
            return remoteEvent.Kind is RemoteEventKind.TrackerChanged or RemoteEventKind.PreparedPromptEdited && remoteEvent.WorkspaceId == workspaceId;
        }

        // That the list changed names no workspace and tells nothing; the list a guest then reads is narrowed.
        return remoteEvent.Kind == RemoteEventKind.WorkspacesChanged || remoteEvent.WorkspaceId == workspaceId || sessionOf?.Invoke(remoteEvent.WorkspaceId) == workspaceId;
    }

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
            Finished = [.. catalog.Finished.Where(finished => visible.Contains(finished.WorkspaceId))]
        };
    }
}
