namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Carries out the requests of an authenticated client.
/// </summary>
internal interface IRequestHandler
{
    /// <summary>
    /// Prepares the handler to serve requests.
    /// </summary>
    /// <param name="config">The server settings.</param>
    /// <param name="cancellation">Cancels the setup; once the handler is open, cancelling it also ends all AI work.</param>
    /// <exception cref="InvalidDataException">The stored workspaces are invalid.</exception>
    Task Open(ServerConfig config, CancellationToken cancellation);

    /// <summary>
    /// Carries out one request; failures are reported in the response instead of thrown.
    /// </summary>
    /// <param name="request">The client request.</param>
    /// <param name="owner">Identifies the connection the request came from, which owns the folder it watches.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The response to send back.</returns>
    Task<RemoteResponse> Handle(RemoteRequest request, object owner, CancellationToken cancellation);

    /// <summary>
    /// Makes a connection a guest, who from then on may only do what <see cref="IGuestPermissions" /> allows, about the one workspace its key opens.
    /// </summary>
    /// <param name="owner">The connection.</param>
    /// <param name="grant">What its key opens.</param>
    void Admit(object owner, GuestGrant grant);

    /// <summary>
    /// Releases what a connection holds once it ends.
    /// </summary>
    /// <param name="owner">Identifies the connection.</param>
    void Disconnect(object owner);
}

/// <inheritdoc />
internal sealed class RequestHandler(IWorkspaceManager workspaces, IFolderBrowser folders, IWorkspaceFileBrowser files, IGitService git, IWorkspaceVersioning versioning, ISavedInputs savedInputs, IErrorHistory errors, IWindowGuard guard, IPromptService prompts, IDiagramService diagrams, IScriptRunner scripts, IUsageService usage, IWorkspaceActivity activity, IWorkspaceControl control, ISpeechService speech, IPrompterHost host, IWorkspaceLoops loops, IWorkspaceWatcher watcher, IServerUpdater updater, ILog log, IWorkQueue queue, ISideSessions sideSessions, ISideIntegrations integrations, ISideSessionRepository sideRepository, IResourceMonitor resources, IFollowUps followUps, IActivityLog journal, IAgendaService agenda, IFinishedWork finishedWork, IUpdatePause? updates = null, IGuestKeys? guests = null, IGuestPermissions? permissions = null, IIsolation? isolation = null, IIsolationConfigurator? configurator = null, IChanges? changes = null, ICommitCredits? credits = null, ISenderScope? senders = null, IAgentCommits? agents = null, ISenderNames? names = null, IRequestRecords? records = null, IAttachmentCleanup? attachments = null, IDataRetention? retention = null, IWorkspaceTraces? traces = null, IChangeBoard? board = null, IAccounts? accounts = null, IChangeGate? changeGate = null, IChangeAutomation? changeMarks = null, IChangeCycles? changeCycles = null) : IRequestHandler
{
    private readonly ConcurrentDictionary<object, IReadOnlyList<IDisposable>> watches = new();

    private readonly ConcurrentDictionary<object, GuestGrant> admitted = new();

    private readonly HashSet<RemoteCommand> versioningCommands = [RemoteCommand.GitCreateTag, RemoteCommand.GitCheckout, RemoteCommand.GitSquash, RemoteCommand.GitRebase, RemoteCommand.GitMerge, RemoteCommand.GitFetch, RemoteCommand.GitSync];

    private readonly IGuestPermissions allowed = permissions ?? new GuestPermissions();

    private bool guestKeysWithoutIsolation;

    private string? publicAddress;

    // What would start work or git while an update waits for everything to pause.
    private readonly HashSet<RemoteCommand> refusedWhileUpdating =
    [
        RemoteCommand.Prompt, RemoteCommand.ContinueLimitPause, RemoteCommand.CreateSideSession, RemoteCommand.Speculate, RemoteCommand.StartChange, RemoteCommand.SendPreparedPrompt, RemoteCommand.MergeChange, RemoteCommand.IntegrateSideSession, RemoteCommand.GenerateCommitMessage, RemoteCommand.CloneWorkspace,
        RemoteCommand.GitCommit, RemoteCommand.GitReset, RemoteCommand.GitCreateBranch, RemoteCommand.GitCreateTag, RemoteCommand.GitSetRemote, RemoteCommand.GitCheckout, RemoteCommand.GitDeleteBranch, RemoteCommand.GitDeleteTag, RemoteCommand.GitSquash, RemoteCommand.GitRebase, RemoteCommand.GitMerge, RemoteCommand.GitFetch, RemoteCommand.GitSync
    ];

    // What gives a change work or ends its session, which waits its turn with the change being marked complete or merged.
    private readonly HashSet<RemoteCommand> givesWork = [RemoteCommand.Prompt, RemoteCommand.QueueInput, RemoteCommand.StartLoop, RemoteCommand.UpdateLoop, RemoteCommand.ResumeAutomation, RemoteCommand.ContinueLimitPause, RemoteCommand.PauseWorkspace, RemoteCommand.RunScript, RemoteCommand.DeleteSideSession];

    // What only a workspace itself takes, which a side session is not.
    private readonly HashSet<RemoteCommand> workspaceOnly = [RemoteCommand.RenameWorkspace, RemoteCommand.MoveWorkspaceToFolder, RemoteCommand.MoveWorkspace, RemoteCommand.DeleteWorkspace, RemoteCommand.CreateSideSession, RemoteCommand.Speculate, RemoteCommand.SetLinkName, RemoteCommand.SaveCycle, RemoteCommand.SetCycleEnabled, RemoteCommand.DeleteCycle,
        RemoteCommand.ListMembers, RemoteCommand.SetMemberLevel, RemoteCommand.SetMemberVerified, RemoteCommand.ApproveMember, RemoteCommand.SetMemberActive, RemoteCommand.DeleteMember, RemoteCommand.CreatePasswordReset, RemoteCommand.CreateInvite, RemoteCommand.UpdateInvite, RemoteCommand.RevokeInvite, RemoteCommand.SetAccountSettings, RemoteCommand.UpdateProfile, RemoteCommand.SignOut, RemoteCommand.BlockVisitor, RemoteCommand.UnblockVisitor];

    // A side session shares the main repository, where these would change branches, tags or remotes of the main workspace, or push the session's branch.
    private readonly HashSet<RemoteCommand> refusedInSideSessions =
    [
        RemoteCommand.GitCheckout, RemoteCommand.GitCreateBranch, RemoteCommand.GitCreateTag, RemoteCommand.GitSetRemote, RemoteCommand.GitDeleteBranch, RemoteCommand.GitDeleteTag, RemoteCommand.GitSquash, RemoteCommand.GitRebase, RemoteCommand.GitMerge, RemoteCommand.GitFetch
    ];

    private readonly HashSet<RemoteCommand> gitActions =
    [
        RemoteCommand.GitCommit, RemoteCommand.GitReset, RemoteCommand.GitCreateBranch, RemoteCommand.GitCreateTag, RemoteCommand.GitSetRemote, RemoteCommand.GitCheckout, RemoteCommand.GitDeleteBranch, RemoteCommand.GitDeleteTag, RemoteCommand.GitSquash, RemoteCommand.GitRebase, RemoteCommand.GitMerge, RemoteCommand.GitFetch, RemoteCommand.GitSync, RemoteCommand.GitSetIdentity, RemoteCommand.GenerateCommitMessage
    ];

    private readonly HashSet<RemoteCommand> gitReads = [RemoteCommand.GetGitChanges, RemoteCommand.GetGitHistory, RemoteCommand.GetGitCommitChanges, RemoteCommand.GetGitDiff, RemoteCommand.GetGitBranchState];

    private readonly HashSet<RemoteCommand> sideSessionCommands =
    [
        RemoteCommand.RenameSideSession, RemoteCommand.DeleteSideSession, RemoteCommand.MergeChange, RemoteCommand.SetChangeComplete, RemoteCommand.IntegrateSideSession, RemoteCommand.CancelIntegration, RemoteCommand.SetIntegrateWhenFinished, RemoteCommand.GetSessionChanges, RemoteCommand.GetSessionDiff
    ];

    private readonly HashSet<string> displayVariables = ["DISPLAY", "WAYLAND_DISPLAY", "XAUTHORITY", "XDG_SESSION_TYPE"];

    /// <inheritdoc />
    public async Task Open(ServerConfig config, CancellationToken cancellation)
    {
        guestKeysWithoutIsolation = config.GuestKeysWithoutIsolation;
        publicAddress = config.PublicAddress;
        isolation?.Open(config);
        agents?.Open(config.DataFolder);

        configurator?.Open(config);

        if (guests is not null)
        {
            await guests.Open(config.DataFolder, cancellation);
        }

        if (accounts is not null)
        {
            await accounts.Open(config.DataFolder, cancellation);
        }

        await host.Configure(config, cancellation);
        prompts.Configure(cancellation);
        scripts.Configure(config, cancellation);
        speech.Configure(config);
        folders.Configure(config.DefaultFolder);
        await workspaces.Open(Path.Combine(config.DataFolder, "workspaces.json"), cancellation);

        if (isolation is not null)
        {
            foreach ((Guid isolatedId, IsolatedWorkspace isolated) in workspaces.Isolations())
            {
                isolation.Attach(isolatedId, isolated);
            }
        }

        if (board is not null)
        {
            await board.Open(config.DataFolder, cancellation);
        }

        await errors.Open(cancellation);
        guard.Open(cancellation);
        await queue.Open(config.DataFolder, cancellation);

        // Before anything takes up its work, which leaves what an update paused to be resumed.
        if (updates is not null)
        {
            await updates.Open(config.DataFolder, cancellation);
        }

        await sideSessions.Open(config, cancellation);
        await integrations.Open(cancellation);
        journal.Open(config.DataFolder);
        // Before any restored work starts, so work that is to be committed is.
        await followUps.Open(config.DataFolder, cancellation);
        await loops.Open(config.DataFolder, cancellation);
        // Only now, so a request to integrate that was restored with the queue is taken out before it can be sent.
        queue.Resume();
        updates?.Resume();
        agenda.Open(cancellation);
        // Once the restored work is known, so nothing that is about to go on is taken for over.
        await finishedWork.Open(config.DataFolder, cancellation);
        resources.Open(cancellation);
        // Only now, so whatever still needs a file is known.
        retention?.Open(config, cancellation);
        attachments?.Open(cancellation);

        if (changes is not null)
        {
            await changes.Resume(cancellation);
        }

        changeMarks?.Open(cancellation);
        changeCycles?.Open(cancellation);
    }

    /// <inheritdoc />
    public void Admit(object owner, GuestGrant grant) => admitted[owner] = grant;

    public async Task<RemoteResponse> Handle(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        try
        {
            GuestAccess? access = null;

            if (admitted.TryGetValue(owner, out GuestGrant? guest))
            {
                access = Access(guest);

                if (allowed.Refusal(request, guest.WorkspaceId, access) is { } refusal)
                {
                    throw new RequestException(refusal);
                }
            }

            // What git itself commits while a guest works with it, such as a merge commit, is the guest's.
            using IDisposable? signed = guest is not null && versioningCommands.Contains(request.Command) && IsCredited(guest) ? credits?.Use(new CommitSignature { Author = Person(guest), Committer = Person(guest) }) : null;
            // What this request gives the AI to do is shown as whoever sent it.
            using IDisposable? from = senders?.As([Requester(owner)]);

            if (names is not null && request.WorkspaceId is { } asked)
            {
                await names.Prepare(asked, cancellation);
            }

            Action? record = records?.Prepare(request, Requester(owner));
            RemoteResponse answer = await Dispatch(request, owner, cancellation);

            if (answer.Error is null)
            {
                record?.Invoke();
            }

            if (names is not null && request.WorkspaceId is { } session)
            {
                answer = names.Name(session, answer);
            }

            return (guest is not null && answer.Catalog is { } catalog ? answer with { Catalog = allowed.Narrow(catalog, guest.WorkspaceId) } : answer) with { Id = request.Id };
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
            return new RemoteResponse { Id = request.Id, Error = exception.Message };
        }
    }

    private async Task<WorkspaceInfo> CreateWorkspace(string folder, RemoteRequest request, CancellationToken cancellation)
    {
        if (request.Isolated == true)
        {
            await RequireIsolation(cancellation);
        }

        AiService service = request.Service ?? host.DefaultService;

        if (request.Isolated == true)
        {
            RequireIsolatable(service);
        }

        WorkspaceInfo created = await workspaces.Create(folder, service, request.ApiKey, request.GroupId, cancellation);

        if (request.Isolated != true)
        {
            return created;
        }

        try
        {
            return await Isolate(created.Id, cancellation);
        }
        catch
        {
            // Asked for isolated, so no workspace without isolation is left behind.
            await workspaces.Delete(created.Id, false, CancellationToken.None);
            throw;
        }
    }

    // Only these engines can be started so that nothing on the server's computer is within reach of them but what the machine holds.
    private void RequireIsolatable(AiService service)
    {
        if (service is not (AiService.ClaudeCode or AiService.Codex))
        {
            throw new RequestException("Isolated workspaces work with Claude Code and OpenAI Codex only.");
        }
    }

    private async Task<WorkspaceInfo> CloneIsolated(RemoteRequest request, CancellationToken cancellation)
    {
        await RequireIsolation(cancellation);
        RequireIsolatable(request.Service ?? host.DefaultService);
        string target = Path.Combine(Require(request.Path, "path"), git.FolderName(Require(request.Url, "URL"), request.Name));

        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new RequestException($"'{Path.GetFileName(target)}' already exists in '{request.Path}'.");
        }

        Directory.CreateDirectory(target);
        WorkspaceInfo? created = null;

        try
        {
            created = await workspaces.Create(target, request.Service ?? host.DefaultService, request.ApiKey, request.GroupId, cancellation);
            WorkspaceInfo isolated = await Isolate(created.Id, cancellation);
            string inside = workspaces.GetIsolated(created.Id)?.Inside ?? "/work";
            (int exitCode, string output) = await RequiredIsolation().Run(created.Id, "/", $"mkdir -p '{inside}' && cd '{inside}' && git clone -- '{request.Url!.Replace("'", "'\\''")}' .", cancellation);

            if (exitCode != 0)
            {
                throw new RequestException(output.Trim());
            }

            return isolated;
        }
        catch
        {
            if (created is not null)
            {
                await workspaces.Delete(created.Id, false, CancellationToken.None);
                await RequiredIsolation().Delete(created.Id, CancellationToken.None);
            }

            try
            {
                Directory.Delete(target, true);
            }
            catch (IOException)
            {
            }

            throw;
        }
    }

    private IIsolation RequiredIsolation() => isolation ?? throw new RequestException("This server does not offer isolated workspaces.");

    private async Task RequireIsolation(CancellationToken cancellation)
    {
        if ((await RequiredIsolation().Status(null, cancellation)).Notice is { } notice)
        {
            throw new RequestException(notice);
        }
    }

    private async Task<WorkspaceInfo> Isolate(Guid id, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(id, cancellation);

        if (workspaces.GetSide(id) is not null || workspaces.Sides(id).Count > 0)
        {
            throw new RequestException("A workspace with side sessions cannot be isolated, and a side session cannot be.");
        }

        if (workspace.IsIsolated)
        {
            return workspace;
        }

        RequireIsolatable(workspace.Service);
        await RequireIdle(new RemoteRequest { Id = 0, Command = RemoteCommand.MakeIsolated, WorkspaceId = id });
        return await WhileBusy(id, async () =>
        {
            // A session that stayed open would go on working in the server's folder.
            await prompts.Reopen(id);
            watcher.Forget(id);
            IsolatedWorkspace made = await RequiredIsolation().Make(id, workspace.Folder, cancellation);
            return await workspaces.SetIsolated(id, made, cancellation);
        });
    }

    // Keeps work from starting while the files move or are set back, which takes minutes.
    private async Task<T> WhileBusy<T>(Guid id, Func<Task<T>> action)
    {
        if (!activity.TryEnter(id, WorkspaceState.Managing))
        {
            throw new RequestException(activity.Describe(id));
        }

        try
        {
            return await action();
        }
        finally
        {
            activity.Leave(id, WorkspaceState.Managing);
        }
    }

    private IChanges RequireChanges() => changes ?? throw new RequestException("Changes are not available.");

    private async Task<RemoteResponse> Dispatch(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        if (updates?.IsHolding == true && refusedWhileUpdating.Contains(request.Command))
        {
            throw new RequestException("The server is updating.");
        }

        // Work is given to a change only in turn with its being marked complete or merged, so it cannot arrive in between.
        using IDisposable? turn = changeGate is not null && givesWork.Contains(request.Command) && request.WorkspaceId is { } changeId && workspaces.GetSide(changeId) is { Title: not null }
            ? await changeGate.Enter(changeId, cancellation)
            : null;

        if (request.WorkspaceId is { } sessionId && workspaces.GetSide(sessionId) is { } side)
        {
            // A session that is being set up, integrated or removed is closed to everything but getting out of that.
            if (side.State != SideSessionState.Ready && !(request.Command == RemoteCommand.CancelIntegration && side.State == SideSessionState.Integrating) && !(request.Command == RemoteCommand.DeleteSideSession && side.State == SideSessionState.Creating))
            {
                throw new RequestException(side.State switch
                {
                    SideSessionState.Integrating => "The side session is being brought into main. Cancel Bring In to use it again.",
                    SideSessionState.Creating => "The side session is still being set up.",
                    _ => "The side session is being removed."
                });
            }

            if (side.IsSpeculation && request.Command != RemoteCommand.DeleteSideSession)
            {
                throw new RequestException("A speculation only answers its question. It cannot be used.");
            }

            if (workspaceOnly.Contains(request.Command))
            {
                throw new RequestException("This is a side session. Do this with its workspace instead.");
            }

            if (refusedInSideSessions.Contains(request.Command))
            {
                throw new RequestException("Side sessions cannot switch or change branches, tags or remotes. Bring the session into main and do this there.");
            }

            // The clients sync on their own now and then; a side session's branch is never pulled or pushed.
            if (request.Command == RemoteCommand.GitSync)
            {
                return new RemoteResponse { Id = 0 };
            }

            if (side.Refusal(request.Command) is { } refusal)
            {
                throw new RequestException(refusal);
            }

            if (request.Command is RemoteCommand.Prompt or RemoteCommand.QueueInput or RemoteCommand.StartLoop)
            {
                await integrations.Reopen(sessionId);
            }
        }
        else if (sideSessionCommands.Contains(request.Command))
        {
            throw new RequestException("The side session no longer exists.");
        }

        if (request.WorkspaceId is { } trackedId && (gitActions.Contains(request.Command) || gitReads.Contains(request.Command) || request.Command is RemoteCommand.GetGitStatus or RemoteCommand.Prompt or RemoteCommand.QueueInput or RemoteCommand.StartLoop or RemoteCommand.CreateSideSession or RemoteCommand.Speculate or RemoteCommand.IntegrateSideSession))
        {
            WorkspaceInfo tracked = await workspaces.Get(trackedId, cancellation);

            if (tracked.Tracking == TrackingMode.None)
            {
                if (request.Command == RemoteCommand.GetGitStatus)
                {
                    return new RemoteResponse { Id = 0, Git = new GitStatus { IsRepo = false } };
                }

                if (gitActions.Contains(request.Command) || gitReads.Contains(request.Command))
                {
                    throw new RequestException("This workspace does not track changes.");
                }
            }
            else if (tracked.Tracking == TrackingMode.Managed)
            {
                if ((gitActions.Contains(request.Command) && !(request.Command == RemoteCommand.GitReset && tracked.Side is null)) || (gitReads.Contains(request.Command) && request.Command == RemoteCommand.GetGitBranchState))
                {
                    throw new RequestException("Changes are managed by Auto Remote in this workspace.");
                }

                // Every client reads them along with the status, which it would drop were this refused.
                if (request.Command == RemoteCommand.GetGitChanges)
                {
                    return new RemoteResponse { Id = 0, GitChanges = new GitChanges { Changes = [] } };
                }

                if (request.Command == RemoteCommand.GetGitHistory && changes is not null)
                {
                    return new RemoteResponse { Id = 0, GitHistory = await changes.History(trackedId, request.Skip ?? 0, Math.Clamp(request.Limit ?? 30, 1, 200), cancellation) };
                }

                if (request.Command is RemoteCommand.Prompt or RemoteCommand.QueueInput or RemoteCommand.StartLoop && tracked.Side is null)
                {
                    throw new RequestException("Start a change to give the AI work in this workspace.");
                }

                if (request.Command is RemoteCommand.CreateSideSession or RemoteCommand.Speculate or RemoteCommand.IntegrateSideSession or RemoteCommand.SetIntegrateWhenFinished)
                {
                    throw new RequestException("Changes take the place of side sessions in this workspace.");
                }

                if (request.Command == RemoteCommand.GitReset && tracked.Side is null && workspaces.Sides(trackedId).Any(entry => entry.Side.IsMerging))
                {
                    throw new RequestException("Changes are being merged, so the workspace cannot be reset now.");
                }
            }
        }

        RequireOwnBranch(request);

        switch (request.Command)
        {
            case RemoteCommand.SetTracking:
                if (request.Tracking == TrackingMode.Managed)
                {
                    await RequireIdle(request);

                    // Queued prompts would go on to change the main line, which only changes do once it is managed.
                    if ((await savedInputs.List(RequireWorkspace(request), cancellation)).Any(input => input.IsQueued))
                    {
                        throw new RequestException("Send or remove the queued prompts before tracking this workspace in managed mode.");
                    }
                }

                WorkspaceInfo tracking = await RequireChanges().SetTracking(RequireWorkspace(request), request.Tracking ?? throw new RequestException("The request needs a tracking mode."), cancellation);
                await Reconsider(tracking.Id, cancellation);
                return new RemoteResponse { Id = 0, Workspace = tracking };
            case RemoteCommand.StartChange:
                string described = Require(request.Text, "text");

                if (request.Loop is { } repeated)
                {
                    await loops.Check(RequireWorkspace(request), repeated with { Prompt = described }, cancellation);
                }

                ChangeMarks marks = new() { AutoComplete = request.AutoComplete == true, AutoCompleteByOwner = !admitted.ContainsKey(owner), AutoMerge = request.AutoMerge == true };
                WorkspaceInfo startedChange = await RequireChanges().Start(RequireWorkspace(request), described, Requester(owner), cancellation, null, request.Loop, marks);
                await CreditMerger(startedChange.Id, owner, marks.AutoComplete || marks.AutoMerge);
                return new RemoteResponse { Id = 0, Workspace = startedChange };
            case RemoteCommand.SetChangeAutoComplete:
            case RemoteCommand.SetChangeAutoMerge:
                return await Mark(request, owner, cancellation);
            case RemoteCommand.SaveCycle:
                CycleSettings cycled = request.Cycle ?? throw new RequestException("The request needs what the cycle does.");
                RequireFiles(cycled.Repeat.Prompt);
                return new RemoteResponse { Id = 0, Workspace = await RequireCycles().Save(RequireWorkspace(request), request.CycleId, cycled, Requester(owner), !admitted.ContainsKey(owner), cancellation) };
            case RemoteCommand.SetCycleEnabled:
                return new RemoteResponse { Id = 0, Workspace = await RequireCycles().SetEnabled(RequireWorkspace(request), RequireCycle(request), RequireEnabled(request)) };
            case RemoteCommand.DeleteCycle:
                return new RemoteResponse { Id = 0, Workspace = await RequireCycles().Delete(RequireWorkspace(request), RequireCycle(request)) };
            case RemoteCommand.MergeChange:
                await AsMerger(request, owner, () => RequireChanges().Merge(RequireWorkspace(request), cancellation));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.SetChangeComplete:
                bool complete = request.Enabled ?? throw new RequestException("The request needs enabled.");
                WorkspaceInfo? marked = null;
                // With auto merge, whoever marks a change complete is who has it merged.
                await AsMerger(request, complete ? owner : null, async () => marked = await RequireChanges().SetComplete(RequireWorkspace(request), complete, !admitted.ContainsKey(owner), cancellation, request.Force == true));
                return new RemoteResponse { Id = 0, Workspace = marked };
            case RemoteCommand.CreateSideSession:
                bool bringIn = request.BringIn ?? !string.IsNullOrWhiteSpace(request.Text);
                Contributor? asked = string.IsNullOrWhiteSpace(request.Text) ? null : Requester(owner);
                WorkspaceInfo created = await sideSessions.Create(RequireWorkspace(request), Require(request.Name, "name"), request.Start ?? throw new RequestException("The request needs what the session starts from."), request.Text, bringIn, asked, cancellation);
                return new RemoteResponse { Id = 0, Workspace = created };
            case RemoteCommand.Speculate:
                await sideSessions.Speculate(RequireWorkspace(request), Require(request.Text, "text"), request.Start ?? throw new RequestException("The request needs what the session starts from."), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.RenameSideSession:
                return new RemoteResponse { Id = 0, Workspace = await sideSessions.Rename(RequireWorkspace(request), Require(request.Name, "name"), cancellation) };
            case RemoteCommand.DeleteSideSession:
                Guid removed = RequireWorkspace(request);
                await sideSessions.Delete(removed);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.IntegrateSideSession:
                await AsMerger(request, owner, () => integrations.Integrate(RequireWorkspace(request)));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.CancelIntegration:
                await integrations.Cancel(RequireWorkspace(request));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.SetIntegrateWhenFinished:
                bool whenFinished = request.Enabled ?? throw new RequestException("The request needs enabled.");
                await AsMerger(request, whenFinished ? owner : null, () => integrations.SetWhenFinished(RequireWorkspace(request), whenFinished));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GetSessionChanges:
                return new RemoteResponse { Id = 0, GitChanges = await sideSessions.Changes(RequireWorkspace(request), cancellation) };
            case RemoteCommand.GetSessionDiff:
                return new RemoteResponse { Id = 0, GitDiff = await sideSessions.Diff(RequireWorkspace(request), Require(request.Path, "path"), cancellation) };
            case RemoteCommand.ListWorkspaces:
                return new RemoteResponse { Id = 0, Catalog = await Catalog(cancellation), PublicAddress = admitted.ContainsKey(owner) ? null : publicAddress };
            case RemoteCommand.CreateWorkspace:
                return new RemoteResponse { Id = 0, Workspace = await CreateWorkspace(Require(request.Path, "path"), request, cancellation) };
            case RemoteCommand.RenameWorkspace:
                RequireNotIsolated(RequireWorkspace(request));
                RequireNoIntegration(RequireWorkspace(request));
                await RequireIdle(request);
                watcher.Forget(RequireWorkspace(request));
                WorkspaceInfo renamed = await workspaces.Rename(RequireWorkspace(request), Require(request.Name, "name"), cancellation);
                await FollowMove(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0, Workspace = renamed };
            case RemoteCommand.MoveWorkspaceToFolder:
                RequireNotIsolated(RequireWorkspace(request));
                RequireNoIntegration(RequireWorkspace(request));
                await RequireIdle(request);
                await sideSessions.RequireSameRepository(RequireWorkspace(request), Require(request.Path, "path"), cancellation);
                watcher.Forget(RequireWorkspace(request));
                WorkspaceInfo moved = await workspaces.MoveToFolder(RequireWorkspace(request), Require(request.Path, "path"), cancellation);
                await FollowMove(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0, Workspace = moved };
            case RemoteCommand.SetLinkName:
                return new RemoteResponse { Id = 0, Workspace = await workspaces.SetLinkName(RequireWorkspace(request), Require(request.Name, "name"), cancellation) };
            case RemoteCommand.StartLoop:
                // A commit that follows work ends by itself, so a loop can be started while it is made.
                if (!followUps.IsCommitting(RequireWorkspace(request)))
                {
                    RequireAiInput(request);
                }

                RequireFiles(request.Loop?.Prompt);
                await WithLoop(RequireWorkspace(request), Requester(owner), true, () => loops.Start(RequireWorkspace(request), request.Loop ?? throw new RequestException("The request needs a loop."), cancellation));

                return new RemoteResponse { Id = 0 };
            case RemoteCommand.UpdateLoop:
                // It only changes what the loop does from its next run on, so it is taken whatever the workspace does.
                string? sent = loops.Get(RequireWorkspace(request))?.Settings.Prompt;
                RequireFiles(request.Loop?.Prompt);
                await WithLoop(RequireWorkspace(request), Requester(owner), false, () => loops.Update(RequireWorkspace(request), request.Loop ?? throw new RequestException("The request needs a loop."), request.LoopStartedAt, cancellation));
                await Release(sent);

                return new RemoteResponse { Id = 0 };
            case RemoteCommand.CancelLoop:
                await Interrupt(RequireWorkspace(request));
                await loops.CancelShown(RequireWorkspace(request), request.LoopStartedAt);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GetLoop:
                return new RemoteResponse { Id = 0, Loop = loops.Get(RequireWorkspace(request)) };
            case RemoteCommand.GetWorkspaceSettings:
                return new RemoteResponse { Id = 0, Settings = ShownTo(owner, await prompts.GetSettings(RequireWorkspace(request), cancellation)) };
            case RemoteCommand.SetWorkspaceSettings:
                RemoteRequest setting = admitted.ContainsKey(owner) ? await Administered(request, cancellation) : request;
                return new RemoteResponse { Id = 0, Settings = ShownTo(owner, await SetSettings(setting, owner, cancellation)) };
            case RemoteCommand.GetAiEnvironment:
                return new RemoteResponse { Id = 0, AiEnvironment = host.Get() };
            case RemoteCommand.SetAiEnvironment:
                AiEnvironment changed = await host.Set(request.AiEnvironment ?? throw new RequestException("The request needs an environment."), cancellation);
                await prompts.RefreshInstructions(cancellation);
                await loops.FollowSavedPrompts();
                queue.Pump();
                return new RemoteResponse { Id = 0, AiEnvironment = changed };
            case RemoteCommand.GetUsage:
                return new RemoteResponse { Id = 0, Usage = await usage.Get(request.Service ?? throw new RequestException("The request needs a service."), cancellation) };
            case RemoteCommand.GetResources:
                return new RemoteResponse { Id = 0, Resources = await resources.Read(cancellation) };
            case RemoteCommand.ListLocalModels:
                return new RemoteResponse { Id = 0, Names = await host.ListLocalModels(request.Url, cancellation) };
            case RemoteCommand.ListModels:
                return new RemoteResponse { Id = 0, Models = await ListModels(request, admitted.ContainsKey(owner), cancellation) };
            case RemoteCommand.ListImageModels:
                return new RemoteResponse { Id = 0, Names = await host.ListImageModels(request.Url, cancellation) };
            case RemoteCommand.MoveWorkspace:
                return new RemoteResponse { Id = 0, Workspace = await workspaces.Move(RequireWorkspace(request), request.GroupId, cancellation) };
            case RemoteCommand.CreateGroup:
                return new RemoteResponse { Id = 0, Group = await workspaces.CreateGroup(Require(request.Name, "name"), request.ParentId, cancellation) };
            case RemoteCommand.MoveGroup:
                return new RemoteResponse { Id = 0, Group = await workspaces.MoveGroup(RequireGroup(request), request.ParentId, cancellation) };
            case RemoteCommand.RenameGroup:
                return new RemoteResponse { Id = 0, Group = await workspaces.RenameGroup(RequireGroup(request), Require(request.Name, "name"), cancellation) };
            case RemoteCommand.DeleteGroup:
                await workspaces.DeleteGroup(RequireGroup(request), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.ShiftGroup:
                await workspaces.ShiftGroup(RequireGroup(request), request.Offset ?? throw new RequestException("The request needs an offset."), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GetIsolation:
                IsolationStatus state = await RequiredIsolation().Status(request.WorkspaceId, cancellation);
                return new RemoteResponse { Id = 0, Isolation = state with { AllowsGuestKeys = state.IsIsolated || guestKeysWithoutIsolation } };
            case RemoteCommand.GetIsolationSetup:
                return new RemoteResponse { Id = 0, IsolationSetup = await (configurator ?? throw new RequestException("This server does not offer isolated workspaces.")).Diagnose(cancellation) };
            case RemoteCommand.ConfigureIsolation:
                return new RemoteResponse { Id = 0, IsolationSetup = await (configurator ?? throw new RequestException("This server does not offer isolated workspaces.")).Configure(cancellation) };
            case RemoteCommand.GetIsolationInstructions:
                return new RemoteResponse { Id = 0, IsolationSetup = await (configurator ?? throw new RequestException("This server does not offer isolated workspaces.")).Instructions(cancellation) };
            case RemoteCommand.MakeIsolated:
                await RequireIsolation(cancellation);
                return new RemoteResponse { Id = 0, Workspace = await Isolate(RequireWorkspace(request), cancellation) };
            case RemoteCommand.CreateSnapshot:
                await RequireIsolatedWorkspace(request);
                await RequiredIsolation().Snapshot(RequireWorkspace(request), Require(request.Name, "name"), cancellation);
                return new RemoteResponse { Id = 0, Isolation = await RequiredIsolation().Status(request.WorkspaceId, cancellation) };
            case RemoteCommand.ResetToSnapshot:
                await RequireIsolatedWorkspace(request);
                await RequireIdle(request);
                string snapshot = Require(request.Name, "name");
                await WhileBusy(RequireWorkspace(request), async () =>
                {
                    await sideSessions.DeleteAll(RequireWorkspace(request));
                    await RequiredIsolation().Reset(RequireWorkspace(request), snapshot, cancellation);
                    return true;
                });
                return new RemoteResponse { Id = 0, Isolation = await RequiredIsolation().Status(request.WorkspaceId, cancellation) };
            case RemoteCommand.DeleteSnapshot:
                await RequireIsolatedWorkspace(request);
                await RequiredIsolation().DeleteSnapshot(RequireWorkspace(request), Require(request.Name, "name"), cancellation);
                return new RemoteResponse { Id = 0, Isolation = await RequiredIsolation().Status(request.WorkspaceId, cancellation) };
            case RemoteCommand.SetGitCredential:
                await RequireIsolatedWorkspace(request);
                await RequiredIsolation().SetGitCredential(RequireWorkspace(request), Require(request.Url, "host"), Require(request.Name, "user"), Require(request.Text, "secret"), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.DeleteWorkspace:
                await RequireIdle(request);
                WorkspaceInfo deleting = await workspaces.Get(RequireWorkspace(request), cancellation);
                bool wasIsolated = deleting.IsIsolated;
                // Checked before any side session goes, so a deletion that is refused removes nothing.
                await workspaces.RequireDeletable(deleting.Id, request.DeleteFolder && !wasIsolated, cancellation);
                await integrations.Forget(deleting.Id);

                await sideSessions.DeleteAll(deleting.Id);
                watcher.Forget(deleting.Id);
                await queue.Cancel(deleting.Id);
                await loops.Cancel(deleting.Id);
                // The machine goes first: when it cannot be deleted the workspace stays, rather than leaving a machine nothing knows of.
                if (wasIsolated)
                {
                    await RequiredIsolation().Delete(deleting.Id, cancellation);
                }

                // Its files stay, but not what the server added to them.
                if (traces is not null && (wasIsolated || !request.DeleteFolder))
                {
                    await traces.Remove(deleting, cancellation);
                }

                await workspaces.Delete(deleting.Id, request.DeleteFolder && !wasIsolated, cancellation);


                if (guests is not null)
                {
                    await guests.Forget(deleting.Id, cancellation);
                }

                board?.Forget(deleting.Id);

                if (accounts is not null)
                {
                    await accounts.Forget(deleting.Id, cancellation);
                }

                journal.Delete(deleting.Id);
                followUps.Forget(deleting.Id);
                await prompts.Forget(deleting);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.ListFolders:
                return new RemoteResponse { Id = 0, Listing = await folders.List(request.Path, cancellation) };
            case RemoteCommand.CreateFolder:
                return new RemoteResponse { Id = 0, Listing = await folders.Create(Require(request.Path, "path"), Require(request.Name, "name"), cancellation) };
            case RemoteCommand.GetHistory:
                return new RemoteResponse { Id = 0, History = (await prompts.History(RequireWorkspace(request), request.Before, request.Limit, request.Characters, cancellation)) with { LimitPause = guard.Get(RequireWorkspace(request)), AutoCommit = followUps.Get(RequireWorkspace(request)) } };
            case RemoteCommand.QueueInput:
                return new RemoteResponse { Id = 0, SavedInputs = await QueueInput(request, owner, cancellation) };
            case RemoteCommand.PauseWorkspace:
                RequireAiInput(request);
                await workspaces.Get(RequireWorkspace(request), cancellation);
                await followUps.PauseByUser(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.ResumeAutomation:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                await followUps.ResumeByUser(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GetActivity:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0, Activity = await journal.Read(RequireWorkspace(request), request.Before, request.Limit, cancellation) };
            case RemoteCommand.MarkOpened:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                finishedWork.Opened(RequireWorkspace(request));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GetAgenda:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0, Agenda = await agenda.Get(RequireWorkspace(request), cancellation) };
            case RemoteCommand.SetAutoCommit:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                followUps.SetAutoCommit(RequireWorkspace(request), request.Enabled ?? throw new RequestException("The request needs enabled."));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.Prompt:
                RequireAiInput(request);
                RequireFiles(request.Text);
                return await Credited(RequireWorkspace(request), Requester(owner), () => Prompt(RequireWorkspace(request), Require(request.Text, "text"), request.IgnoreLimit == true, request.AutoCommit == true, cancellation));
            case RemoteCommand.UploadAttachment:
                // An upload only keeps a file aside, which an input that is queued may need while git works.
                return new RemoteResponse { Id = 0, AttachmentPath = await prompts.Attach(RequireWorkspace(request), Require(request.Name, "name"), Require(request.Data, "data"), cancellation) };
            case RemoteCommand.TranscribeSavedInput:
                return new RemoteResponse { Id = 0, SavedInputs = await savedInputs.Transcribe(RequireWorkspace(request), Require(request.Data, "data"), cancellation) };
            case RemoteCommand.DiscardSavedInput:
                Guid discarded = request.InputId ?? throw new RequestException("The request needs a saved input.");
                string? gone = await TextOf(RequireWorkspace(request), discarded, cancellation);
                IReadOnlyList<SavedInput> remaining;

                if (await IsNextRun(RequireWorkspace(request), discarded, cancellation))
                {
                    await CancelLoop(RequireWorkspace(request), owner);
                    remaining = await savedInputs.List(RequireWorkspace(request), cancellation);
                }
                else
                {
                    remaining = await savedInputs.Discard(RequireWorkspace(request), discarded, cancellation);
                }

                followUps.Reconsider(RequireWorkspace(request));
                await Release(gone);
                return new RemoteResponse { Id = 0, SavedInputs = remaining };
            case RemoteCommand.UpdateServer:
                await updater.Update(cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.ListFiles:
                return new RemoteResponse { Id = 0, Files = await files.List(await workspaces.Get(RequireWorkspace(request), cancellation), request.Path ?? string.Empty, request.ShowHidden == true, cancellation) };
            case RemoteCommand.SearchFiles:
                return new RemoteResponse { Id = 0, SearchResults = await files.Search(await workspaces.Get(RequireWorkspace(request), cancellation), Require(request.Text, "text"), request.SearchContent == true, request.ShowHidden == true, cancellation) };
            case RemoteCommand.ReadFile:
                return new RemoteResponse { Id = 0, Content = await files.Read(await workspaces.Get(RequireWorkspace(request), cancellation), Require(request.Path, "path"), request.KnownVersion, cancellation) };
            case RemoteCommand.WatchWorkspace:
                Watch(owner, await workspaces.Get(RequireWorkspace(request), cancellation));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.CloneWorkspace:
                return new RemoteResponse { Id = 0, Workspace = request.Isolated == true ? await CloneIsolated(request, cancellation) : await CreateWorkspace(await git.Clone(Require(request.Path, "path"), Require(request.Url, "URL"), request.Name, cancellation), request, cancellation) };
            case RemoteCommand.GetGitStatus:
                GitStatus status = NameSession(RequireWorkspace(request), await git.Status(await FolderOf(request, cancellation), cancellation)) with { Busy = versioning.IsBusy(RequireWorkspace(request)) };
                // A guest commits under the name and email of its key, so it is never asked for them.
                return new RemoteResponse { Id = 0, Git = admitted.ContainsKey(owner) ? status with { HasIdentity = true } : status };
            case RemoteCommand.GetGitChanges:
                return new RemoteResponse { Id = 0, GitChanges = new GitChanges { Changes = await git.Changes(await FolderOf(request, cancellation), cancellation) } };
            case RemoteCommand.GetGitHistory:
                return new RemoteResponse { Id = 0, GitHistory = NameSessions(RequireWorkspace(request), await git.History(await FolderOf(request, cancellation), request.Skip ?? 0, Math.Clamp(request.Limit ?? 30, 1, 200), cancellation)) };
            case RemoteCommand.GetGitCommitChanges:
                return new RemoteResponse { Id = 0, GitChanges = new GitChanges { Changes = await git.CommitChanges(await FolderOf(request, cancellation), Require(request.Commit, "commit"), cancellation) } };
            case RemoteCommand.GetGitDiff:
                return new RemoteResponse { Id = 0, GitDiff = await git.Diff(await FolderOf(request, cancellation), Require(request.Path, "path"), request.Commit, cancellation) };
            case RemoteCommand.GetGitBranchState:
                return new RemoteResponse { Id = 0, GitBranch = await versioning.BranchState(await WorkspaceOf(request, cancellation), Require(request.Name, "name"), Require(request.Base, "base"), cancellation) };
            case RemoteCommand.GitCommit:
                RequireReady(request);
                await Commit(request, owner, cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.SetShowWork:
                return new RemoteResponse { Id = 0, Workspace = await workspaces.SetShowWork(RequireWorkspace(request), request.ShowWork ?? throw new RequestException("The request needs ShowWork."), cancellation) };
            case RemoteCommand.RenderDiagram:
                return new RemoteResponse { Id = 0, Diagram = await diagrams.Render(Require(request.Text, "text"), cancellation) };
            case RemoteCommand.CancelLimitPause:
                // Work that is not resumed does not end, so nothing follows it, and what runs by itself waits for the user.
                await followUps.Abandon(RequireWorkspace(request));
                guard.Cancel(RequireWorkspace(request));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.ContinueLimitPause:
                await guard.Continue(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.CreateGuestKey:
                return await CreateKey(request, cancellation);
            case RemoteCommand.ListGuestKeys:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                return Keys(request);
            case RemoteCommand.RevokeGuestKey:
                if (!await Guests().Revoke(RequireWorkspace(request), RequireKey(request), cancellation))
                {
                    throw new RequestException("The guest key no longer exists.");
                }

                return Keys(request);
            case RemoteCommand.UpdateGuestKey:
                if (!await Guests().Update(RequireWorkspace(request), RequireKey(request), Require(request.Name, "name"), Require(request.Email, "email"), cancellation))
                {
                    throw new RequestException("The guest key no longer exists.");
                }

                return Keys(request);
            case RemoteCommand.ListMembers:
                return await Members(request, owner, cancellation);
            case RemoteCommand.SetMemberLevel:
                await SetMemberLevel(request, owner, cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.SetMemberVerified:
                Account verified = RequireBelow(request, owner);
                await Accounts().SetVerified(verified.WorkspaceId, verified.Id, RequireEnabled(request), cancellation);
                await Note(owner, verified, request.Enabled == true ? MemberAction.Verified : MemberAction.Unverified, cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.ApproveMember:
                Account approved = RequireBelow(request, owner);
                await Accounts().Approve(approved.WorkspaceId, approved.Id, request.Enabled == true, cancellation);
                await Note(owner, approved, MemberAction.Approved, cancellation);

                if (request.Enabled == true)
                {
                    await Note(owner, approved, MemberAction.Verified, cancellation);
                }

                return await Members(request, owner, cancellation);
            case RemoteCommand.SetMemberActive:
                Account switched = RequireBelow(request, owner);
                await Accounts().SetActive(switched.WorkspaceId, switched.Id, RequireEnabled(request), cancellation);
                await Note(owner, switched, request.Enabled == true ? MemberAction.Reactivated : MemberAction.Deactivated, cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.DeleteMember:
                Account deleted = RequireBelow(request, owner);
                await Accounts().Delete(deleted.WorkspaceId, deleted.Id, cancellation);
                await Note(owner, deleted, MemberAction.Deleted, cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.CreatePasswordReset:
                Account locked = RequireBelow(request, owner);
                string reset = await Accounts().CreateReset(locked.WorkspaceId, locked.Id, cancellation);
                await Note(owner, locked, MemberAction.ResetPassword, cancellation);
                return await Members(request, owner, cancellation) with { ResetToken = reset };
            case RemoteCommand.CreateInvite:
                await RequireManaged(request, cancellation);
                await Accounts().CreateInvite(RequireWorkspace(request), request.Invite ?? throw new RequestException("The request needs an invite."), cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.UpdateInvite:
                await Accounts().UpdateInvite(RequireWorkspace(request), RequireInvite(request), request.Invite ?? throw new RequestException("The request needs an invite."), cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.RevokeInvite:
                await Accounts().RevokeInvite(RequireWorkspace(request), RequireInvite(request), cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.SetAccountSettings:
                await SetAccountSettings(request, cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.UpdateProfile:
                GuestGrant editing = RequireAccount(owner);
                await Accounts().Update(editing.WorkspaceId, editing.KeyId, Require(request.Name, "name"), Require(request.Email, "email"), request.Password, request.CurrentPassword, editing.Session, cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.SignOut:
                GuestGrant leaving = RequireAccount(owner);
                await Accounts().SignOut(leaving.KeyId, leaving.Session!, cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.ListChanges:
                return new RemoteResponse { Id = 0, Board = await Tracker().List(RequireWorkspace(request), Actor(owner, request), cancellation), PublicAddress = admitted.ContainsKey(owner) ? null : publicAddress };
            case RemoteCommand.GetChange:
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.CreateChange:
                Guid reported = await Tracker().Create(RequireWorkspace(request), Require(request.Name, "name"), request.Text ?? string.Empty, request.Files ?? [], Actor(owner, request), cancellation);
                return await Change(request, owner, reported, cancellation);
            case RemoteCommand.CommentChange:
                await Tracker().Comment(RequireWorkspace(request), RequireChange(request), request.Text ?? string.Empty, request.Files ?? [], Actor(owner, request), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.SetCommentsLocked:
                await Tracker().SetLocked(RequireWorkspace(request), RequireChange(request), request.Enabled ?? throw new RequestException("The request needs enabled."), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.AddPreparedPrompt:
                await Tracker().AddPrompt(RequireWorkspace(request), RequireChange(request), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.EditPreparedPrompt:
                await Tracker().Edit(RequireWorkspace(request), RequireChange(request), RequirePrompt(request), RequireRevision(request), request.Splice ?? throw new RequestException("The request needs an edit."), request.EditId, Actor(owner, request), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.RemovePreparedPrompt:
                await Tracker().RemovePrompt(RequireWorkspace(request), RequireChange(request), RequirePrompt(request), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.SetPromptAccess:
                await Tracker().SetAccess(RequireWorkspace(request), RequireChange(request), request.PromptId, Require(request.CollaboratorId, "collaborator"), request.Enabled ?? throw new RequestException("The request needs enabled."), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.SendPreparedPrompt:
                await SendPrepared(request, owner, cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.DeleteChange:
                await DeleteChange(request, owner, cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.DeleteComment:
                await Tracker().DeleteComment(RequireWorkspace(request), RequireChange(request), RequireComment(request), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.TrackChange:
                await Tracker().Track(RequireWorkspace(request), RequireChange(request), RequireEnabled(request), Actor(owner, request), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.SeeChange:
                await Tracker().See(RequireWorkspace(request), RequireChange(request), Actor(owner, request), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.CloseChange:
                Guid? closing = await Tracker().SessionOf(RequireWorkspace(request), RequireChange(request), cancellation);

                using (closing is { } session && changeGate is not null ? await changeGate.Enter(session, cancellation) : null)
                {
                    if (await Tracker().Close(RequireWorkspace(request), RequireChange(request), request.Text, request.DuplicateOf, Actor(owner, request), cancellation) is { } waiting)
                    {
                        // Held as a pause by the user holds it, which nothing but a user ends.
                        await followUps.PauseByUser(waiting, cancellation);
                    }
                }

                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.ReopenChange:
                await Tracker().Reopen(RequireWorkspace(request), RequireChange(request), Actor(owner, request), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.SetPromptFile:
                await Tracker().SetPromptFile(RequireWorkspace(request), RequireChange(request), RequirePrompt(request), RequireFile(request), RequireEnabled(request), Actor(owner, request), cancellation);
                return await Change(request, owner, RequireChange(request), cancellation);
            case RemoteCommand.GetChangeFile:
                return new RemoteResponse { Id = 0, File = await Tracker().ReadFile(RequireWorkspace(request), RequireChange(request), RequireFile(request), cancellation) };
            case RemoteCommand.SearchChanges:
                return new RemoteResponse { Id = 0, ChangeIds = await Tracker().Search(RequireWorkspace(request), Require(request.Text, "text"), cancellation) };
            case RemoteCommand.BlockVisitor:
                ChangePerson blocked = await Tracker().Block(RequireWorkspace(request), RequireChange(request), request.CommentId, cancellation);
                await Note(RequireWorkspace(request), owner, new StoredMemberEvent(default, null, string.Empty, MemberAction.Blocked, null, blocked.Name) { TargetLook = blocked.Look }, cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.UnblockVisitor:
                ChangePerson unblocked = await Tracker().Unblock(RequireWorkspace(request), request.BlockId ?? throw new RequestException("The request needs a block."), cancellation);
                await Note(RequireWorkspace(request), owner, new StoredMemberEvent(default, null, string.Empty, MemberAction.Unblocked, null, unblocked.Name) { TargetLook = unblocked.Look }, cancellation);
                return await Members(request, owner, cancellation);
            case RemoteCommand.GetErrors:
                return new RemoteResponse { Id = 0, Errors = await errors.List(RequireWorkspace(request), cancellation) };
            case RemoteCommand.SetBringInCommit:
                await SetBringInCommit(RequireWorkspace(request), request.InputId ?? throw new RequestException("The request needs what is brought in."), request.Enabled ?? throw new RequestException("The request needs enabled."), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GetQueuedWork:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0, Queue = queue.Get(RequireWorkspace(request)) };
            case RemoteCommand.CancelQueuedWork:
                return new RemoteResponse { Id = 0, Queue = await CancelQueued(RequireWorkspace(request), request.Keep == true, cancellation) };
            case RemoteCommand.GetSavedPrompts:
                return new RemoteResponse { Id = 0, SavedPrompts = await prompts.OfferedPrompts(RequireWorkspace(request), cancellation) };
            case RemoteCommand.GetSavedInputs:
                return new RemoteResponse { Id = 0, SavedInputs = await savedInputs.List(RequireWorkspace(request), cancellation) };
            case RemoteCommand.SaveInput:
                InputOptions drafted = Options(request, request.Text ?? string.Empty);
                RequireFiles(drafted.Text);
                string? rewritten = await TextOf(RequireWorkspace(request), request.InputId, cancellation);
                bool wasNextRun = await IsNextRun(RequireWorkspace(request), request.InputId, cancellation);
                IReadOnlyList<SavedInput> drafts = await savedInputs.Save(RequireWorkspace(request), drafted, request.InputId, cancellation);

                // Kept as a draft, it is no longer the next run of anything.
                if (wasNextRun)
                {
                    await CancelLoop(RequireWorkspace(request), owner);
                    drafts = await savedInputs.List(RequireWorkspace(request), cancellation);
                }

                followUps.Reconsider(RequireWorkspace(request));
                await Release(rewritten);
                return new RemoteResponse { Id = 0, SavedInputs = drafts };
            case RemoteCommand.MoveQueuedInput:
                return new RemoteResponse { Id = 0, SavedInputs = await savedInputs.Move(RequireWorkspace(request), request.InputId ?? throw new RequestException("The request needs a saved input."), request.Offset ?? throw new RequestException("The request needs an offset."), cancellation) };
            case RemoteCommand.GenerateCommitMessage:
                RequireReady(request);
                return new RemoteResponse { Id = 0, CommitMessage = await versioning.CommitMessage(await WorkspaceOf(request, cancellation), cancellation) };
            case RemoteCommand.GitReset:
                RequireReady(request);
                await Act(request, true, (folder, token) => git.Reset(folder, token), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitCreateBranch:
                RequireReady(request);
                await Act(request, true, (folder, token) => git.CreateBranch(folder, Require(request.Name, "name").Trim(), token), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitCreateTag:
                RequireReady(request);
                await Act(request, true, (folder, token) => git.CreateTag(folder, Require(request.Name, "name").Trim(), token), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitSetRemote:
                RequireReady(request);
                await Act(request, false, (folder, token) => git.SetRemote(folder, Require(request.Url, "URL").Trim(), token), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitCheckout:
                RequireReady(request);
                await versioning.Checkout(await WorkspaceOf(request, cancellation), Require(request.Name, "name").Trim(), request.Force == true, cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitDeleteBranch:
                RequireReady(request);
                await versioning.DeleteBranch(await WorkspaceOf(request, cancellation), Require(request.Name, "name").Trim(), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitDeleteTag:
                RequireReady(request);
                await versioning.DeleteTag(await WorkspaceOf(request, cancellation), Require(request.Name, "name").Trim(), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitSquash:
                RequireReady(request);
                await versioning.Squash(await WorkspaceOf(request, cancellation), Require(request.Name, "name").Trim(), Require(request.Base, "base").Trim(), Require(request.Text, "message"), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitRebase:
                RequireReady(request);
                await versioning.Rebase(await WorkspaceOf(request, cancellation), Require(request.Name, "name").Trim(), Require(request.Base, "base").Trim(), string.IsNullOrWhiteSpace(request.Text) ? null : request.Text.Trim(), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitMerge:
                RequireReady(request);
                await versioning.Merge(await WorkspaceOf(request, cancellation), Require(request.Name, "name").Trim(), Require(request.Base, "base").Trim(), string.IsNullOrWhiteSpace(request.Text) ? null : request.Text.Trim(), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitFetch:
                RequireReady(request);
                await versioning.Fetch(await WorkspaceOf(request, cancellation), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitSync:
                await versioning.Sync(await WorkspaceOf(request, cancellation), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitSetIdentity:
                // A guest may not set what every repository of the server commits with.
                await git.SetIdentity(await FolderOf(request, cancellation), Require(request.Name, "name"), Require(request.Email, "email"), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GitCancel:
                await (activity.Get(RequireWorkspace(request)) == WorkspaceState.Managing ? control.Stop(RequireWorkspace(request)) : versioning.Cancel(RequireWorkspace(request)));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.StopWorkspace:
                // With nothing under way, stopping is about work that waits to be tried again, which nothing else could end.
                if (activity.Get(RequireWorkspace(request)) == WorkspaceState.Ready && followUps.StopRetries(RequireWorkspace(request)))
                {
                    records?.StoppedRetrying(RequireWorkspace(request), Requester(owner));
                    return new RemoteResponse { Id = 0 };
                }

                await Interrupt(RequireWorkspace(request));
                await control.Stop(RequireWorkspace(request));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.CancelWorkspace:
                await Interrupt(RequireWorkspace(request));
                await control.Cancel(RequireWorkspace(request));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.GetWorkspaceState:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0, State = activity.Get(RequireWorkspace(request)) };
            case RemoteCommand.GetScripts:
                await workspaces.Get(RequireWorkspace(request), cancellation);
                return new RemoteResponse { Id = 0, Scripts = scripts.List(RequireWorkspace(request)) };
            case RemoteCommand.RunScript:
                WorkspaceInfo scripted = await WorkspaceOf(request, cancellation);

                if (credits is not null)
                {
                    await credits.Ran(scripted.Id, Requester(owner));
                }

                await scripts.Run(scripted, Require(request.Path, "path"), DisplayOf(request, owner), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.StopScript:
                scripts.Stop(RequireWorkspace(request), Require(request.Path, "path"));
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.SendScriptInput:
                await scripts.SendInput(RequireWorkspace(request), Require(request.Path, "path"), Require(request.Text, "text"), cancellation);
                return new RemoteResponse { Id = 0 };
            case RemoteCommand.RemoveScript:
                scripts.Remove(RequireWorkspace(request), Require(request.Path, "path"));
                return new RemoteResponse { Id = 0 };
            default:
                throw new RequestException("Unknown command.");
        }
    }

    /// <inheritdoc />
    public void Disconnect(object owner)
    {
        admitted.TryRemove(owner, out _);

        if (watches.TryRemove(owner, out IReadOnlyList<IDisposable>? watching))
        {
            Stop(watching);
        }
    }

    private Dictionary<string, string> DisplayOf(RemoteRequest request, object owner)
    {
        Dictionary<string, string> display = [];

        if (request.Environment is null || !IsLocal(owner))
        {
            return display;
        }

        foreach ((string name, string value) in request.Environment)
        {
            if (displayVariables.Contains(name) && value.Length is > 0 and <= 4096 && !value.Contains('\0', StringComparison.Ordinal))
            {
                display[name] = value;
            }
        }

        return display;
    }

    private bool IsLocal(object owner) => owner is TcpClient { Client: { RemoteEndPoint: IPEndPoint remote, LocalEndPoint: IPEndPoint local } } && (IPAddress.IsLoopback(remote.Address) || remote.Address.Equals(local.Address));

    private void RequireReady(RemoteRequest request)
    {
        if (request.WorkspaceId is { } id && activity.Get(id) != WorkspaceState.Ready)
        {
            throw new RequestException(activity.Describe(id));
        }
    }

    // The branches of side sessions belong to their sessions: no git action of a workspace may check them out, merge, rewrite or delete them.
    private void RequireOwnBranch(RemoteRequest request)
    {
        if (request.Command is RemoteCommand.GitCheckout or RemoteCommand.GitDeleteBranch or RemoteCommand.GitSquash or RemoteCommand.GitRebase or RemoteCommand.GitMerge or RemoteCommand.GitCreateBranch or RemoteCommand.GetGitBranchState
            && new[] { request.Name, request.Base }.Any(name => name?.Trim().Replace("refs/heads/", string.Empty, StringComparison.Ordinal).StartsWith(sideRepository.BranchPrefix, StringComparison.Ordinal) == true))
        {
            throw new RequestException("That branch belongs to a side session. Use the session itself, or bring it into main.");
        }
    }

    // A request to integrate names the folder of the workspace, and the access it gives is to folders recorded as they are.
    private void RequireNoIntegration(Guid id)
    {
        if (workspaces.Sides(id).Any(entry => entry.Side.State == SideSessionState.Integrating))
        {
            throw new RequestException("A side session is being brought in. Wait for it to finish or cancel it first.");
        }
    }

    // The side sessions' links with the repository, and what their AI is told about the folder of the workspace.
    private async Task FollowMove(Guid id, CancellationToken cancellation)
    {
        if (workspaces.Sides(id).Count > 0)
        {
            await sideSessions.Repair(id);
            await prompts.RefreshInstructions(cancellation);
        }
    }

    // A side session is on a branch of the server's own making, which is shown by the session's name.
    private GitStatus NameSession(Guid id, GitStatus status) => status.Branch == sideRepository.Branch(id) && workspaces.GetSide(id) is { } side ? status with { Branch = side.Name } : status;

    // The history shows the branch of a side session under the session's name, apart from the branches git actions work on.
    private GitHistory NameSessions(Guid id, GitHistory history)
    {
        Guid mainId = workspaces.GetSide(id)?.ParentId ?? id;
        Dictionary<string, (Guid Id, string Name)> branches = workspaces.Sides(mainId).ToDictionary(entry => sideRepository.Branch(entry.Id), entry => (entry.Id, entry.Side.Name));

        if (!history.Commits.Any(commit => commit.Refs.Any(reference => reference.Name.Contains(sideRepository.BranchPrefix, StringComparison.Ordinal))))
        {
            return history;
        }

        return history with
        {
            Commits =
            [
                .. history.Commits.Select(commit => commit with
                {
                    Refs =
                    [
                        .. commit.Refs
                            .Where(reference => !reference.Name.Contains(sideRepository.BranchPrefix, StringComparison.Ordinal) || branches.ContainsKey(reference.Name))
                            .Select(reference => branches.TryGetValue(reference.Name, out (Guid Id, string Name) session) ? new GitRef { Name = session.Name, Kind = GitRefKind.Session, IsCurrent = session.Id == id } : reference)
                    ]
                })
            ]
        };
    }

    private async Task<RemoteResponse> Prompt(Guid id, string text, bool ignoreLimit, bool autoCommit, CancellationToken cancellation)
    {
        if (ignoreLimit)
        {
            guard.Exempt(id);
        }
        else if (await guard.Over(id, (await workspaces.Get(id, cancellation)).Service, text, cancellation) is { } over)
        {
            return new RemoteResponse { Id = 0, Error = $"The {over.Window} usage window is at {over.PercentUsed:0.#}%, at or past the maximum of {over.MaxPercent:0.#}%. Confirm to start the work anyway.", OverLimit = over };
        }

        WorkTicket ticket;

        try
        {
            Task<WorkTicket> Submit() => queue.Submit(id, text, WorkSource.Direct, cancellation);
            ticket = autoCommit ? await followUps.SendToCommit(id, Submit) : await Submit();
        }
        catch (RequestException) when (ignoreLimit)
        {
            guard.Unexempt(id);
            throw;
        }

        return new RemoteResponse { Id = 0, Queue = ticket.Queued ? queue.Get(id) : null };
    }

    private async Task SetBringInCommit(Guid workspaceId, Guid id, bool commit, CancellationToken cancellation)
    {
        await workspaces.Get(workspaceId, cancellation);

        if (!workspaces.Sides(workspaceId).Any(entry => entry.Id == id))
        {
            throw new RequestException("Nothing with that identifier waits to be brought in.");
        }

        await integrations.SetCommit(id, commit);
    }

    private async Task<QueueStatus?> CancelQueued(Guid id, bool keep, CancellationToken cancellation)
    {
        await workspaces.Get(id, cancellation);

        // Given up first, so no queued input is sent in the place of the work that is cancelled.
        if (queue.Get(id) is not null)
        {
            await followUps.Abandon(id);
        }

        QueueStatus? removed = await queue.Cancel(id);

        if (keep && removed is { Text.Length: > 0 })
        {
            await savedInputs.Keep(id, removed.Text, cancellation);
        }
        else if (removed is not null)
        {
            // It goes back into the message box of the client, which may send it again.
            attachments?.Keep(removed.Text);
        }

        return removed;
    }

    private void RequireAiInput(RemoteRequest request)
    {
        if (request.WorkspaceId is { } id && activity.Get(id) is not (WorkspaceState.Ready or WorkspaceState.Working))
        {
            throw new RequestException(activity.Describe(id));
        }
    }

    private async Task RequireIdle(RemoteRequest request)
    {
        if (request.WorkspaceId is { } id)
        {
            RequireReady(request);
            await loops.Cancel(id);
            await prompts.Release(id);
            await scripts.StopAll(id);
        }
    }

    private void Stop(IEnumerable<IDisposable> watching)
    {
        foreach (IDisposable watch in watching)
        {
            watch.Dispose();
        }
    }

    private void Watch(object owner, WorkspaceInfo workspace)
    {
        IReadOnlyList<IDisposable> leased = [watcher.Watch(workspace)];
        IReadOnlyList<IDisposable>? previous = null;
        watches.AddOrUpdate(owner, leased, (_, existing) =>
        {
            previous = existing;
            return leased;
        });

        if (previous is not null)
        {
            Stop(previous);
        }
    }

    // The key or account is asked, since its name and email may have changed since it connected.
    private GitPerson Person(GuestGrant guest) => guest.IsAccount
        ? accounts?.Get(guest.KeyId) is { } account ? new(account.Name, account.Email) { Account = account.Id } : new(guest.Label, guest.Email) { Account = guest.KeyId }
        : guests?.Person(guest.KeyId) ?? new(guest.Label, guest.Email);

    // An account nobody verified is left out of commits.
    private bool IsCredited(GuestGrant guest) => !guest.IsAccount || accounts?.Get(guest.KeyId) is { IsVerified: true };

    private Contributor Requester(object owner) => new() { Guest = admitted.TryGetValue(owner, out GuestGrant? guest) ? Person(guest) : null };

    private async Task<RemoteResponse> Credited(Guid id, Contributor who, Func<Task<RemoteResponse>> send)
    {
        if (credits is null)
        {
            return await send();
        }

        // Recorded before the work is sent, so that it cannot end before its author is known.
        Guid ticket = await credits.Record(id, who);
        bool sent = false;

        try
        {
            RemoteResponse response = await send();
            sent = response.Error is null;
            return response;
        }
        finally
        {
            if (!sent)
            {
                await credits.Withdraw(id, [ticket]);
            }
        }
    }

    private InputOptions Options(RemoteRequest request, string text) => new() { Text = text, AutoCommit = request.AutoCommit ?? true, Parts = request.Parts, Repeat = request.Loop };

    private async Task<IReadOnlyList<SavedInput>> QueueInput(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        Guid id = RequireWorkspace(request);
        InputOptions input = Options(request, Require(request.Text, "text"));
        RequireFiles(input.Text);

        // Said now rather than when its turn comes, which nobody may be watching.
        if (input.Repeat is { } repeat)
        {
            await loops.Check(id, repeat with { Prompt = input.Text }, cancellation);
        }

        string? old = await TextOf(id, request.InputId, cancellation);
        bool wasNextRun = await IsNextRun(id, request.InputId, cancellation);

        // The next run of a loop that is still repeated is changed by changing the loop, which keeps its place.
        if (wasNextRun && input.Repeat is { } changed)
        {
            IReadOnlyList<PromptPart>? parts = PromptPart.Kept(input.Text, input.Parts);
            LoopSettings settings = changed with { Prompt = input.Text, Parts = parts, AutoCommit = input.AutoCommit, CommitAtEnd = input.AutoCommit && changed.CommitAtEnd };
            await WithLoop(id, Requester(owner), false, () => loops.Update(id, settings, null, cancellation));
            await Release(old);
            return await savedInputs.List(id, cancellation);
        }

        IReadOnlyList<SavedInput> waiting = await followUps.Queue(id, input, request.InputId, cancellation);
        await Release(old);

        // Sent once, it is no longer the next run of anything.
        if (wasNextRun)
        {
            await CancelLoop(id, owner);
            waiting = await savedInputs.List(id, cancellation);
        }

        if (request.InputId is { } replaced && credits is not null)
        {
            await credits.RecordQueued(id, replaced, Requester(owner));
        }

        return waiting;
    }

    private void RequireFiles(string? prompt)
    {
        if (prompt is not null)
        {
            attachments?.Require(prompt);
        }
    }

    // Whether a stored input is the next run of the loop that runs, which changes and goes with the loop.
    private async Task<bool> IsNextRun(Guid id, Guid? inputId, CancellationToken cancellation)
        => inputId is not null && loops.Get(id) is not null && (await savedInputs.List(id, cancellation)).Any(input => input.Id == inputId && input.IsLoop);

    // What removing the next run or making it something else does to its loop, recorded as cancelling it.
    private async Task CancelLoop(Guid id, object owner)
    {
        Action? record = records?.Prepare(new RemoteRequest { Id = 0, Command = RemoteCommand.CancelLoop, WorkspaceId = id }, Requester(owner));
        await Interrupt(id);
        await loops.CancelShown(id, null);
        record?.Invoke();
    }

    // What a stored input says before it is changed or removed, which tells what files it may give up.
    private async Task<string?> TextOf(Guid id, Guid? inputId, CancellationToken cancellation)
        => attachments is null || inputId is null ? null : (await savedInputs.List(id, cancellation)).FirstOrDefault(input => input.Id == inputId)?.Text;

    // The change is made by now, however the client's request ends.
    private Task Release(string? prompt) => attachments is null || prompt is null ? Task.CompletedTask : attachments.Release(prompt, CancellationToken.None);

    // Recorded before the loop is told, since it may run at once.
    private async Task WithLoop(Guid id, Contributor who, bool anew, Func<Task> action)
    {
        if (credits is null)
        {
            await action();
            return;
        }

        IReadOnlyList<Contributor> previous = await credits.RecordLoop(id, who, anew);

        try
        {
            await action();
        }
        catch
        {
            await credits.SetLoop(id, previous);
            throw;
        }
    }

    // A side session and a change are merged in their own time, so who asked is kept until then.
    private async Task AsMerger(RemoteRequest request, object? owner, Func<Task> action)
    {
        Guid id = RequireWorkspace(request);

        if (credits is null || owner is null || workspaces.GetSide(id) is { IsMerging: true })
        {
            await action();
            return;
        }

        Contributor? previous = await credits.SetMerger(id, Requester(owner));

        try
        {
            await action();
        }
        catch
        {
            await credits.SetMerger(id, previous);
            throw;
        }
    }

    private async Task<WorkspaceInfo> WorkspaceOf(RemoteRequest request, CancellationToken cancellation) => await workspaces.Get(RequireWorkspace(request), cancellation);

    private Task Commit(RemoteRequest request, object owner, CancellationToken cancellation) => Act(
        request,
        true,
        async (folder, token) =>
        {
            string message = Require(request.Text, "message").Trim() is { Length: > 0 } given ? given : throw new RequestException("Enter a commit message.");

            Guid id = RequireWorkspace(request);
            CommitSignature? signature = credits is null ? null : await credits.By(id, Requester(owner), token);

            using (signature is null ? null : credits!.Use(signature))
            {
                if (!await git.Commit(folder, signature?.Message(message) ?? message, token))
                {
                    throw new RequestException("There is nothing to commit.");
                }
            }

            if (credits is not null)
            {
                await credits.Committed(id);
            }


            if (request.AutoCommit == true)
            {
                prompts.NoteCommit(RequireWorkspace(request), message);
            }
        },
        cancellation);

    private async Task Act(RemoteRequest request, bool revert, Func<string, CancellationToken, Task> action, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await WorkspaceOf(request, cancellation);
        await versioning.Perform(workspace, revert, token => action(workspace.Folder, token), cancellation);
    }

    private async Task<string> FolderOf(RemoteRequest request, CancellationToken cancellation) => (await workspaces.Get(RequireWorkspace(request), cancellation)).Folder;

    private Guid RequireGroup(RemoteRequest request) => request.GroupId ?? throw new RequestException("The request needs a group.");

    private async Task<WorkspaceSettings> SetSettings(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        Guid id = RequireWorkspace(request);
        WorkspaceSettings wanted = request.Settings ?? throw new RequestException("The request needs settings.");
        WorkspaceSettings before = await prompts.GetSettings(id, cancellation);

        if (wanted.Tracking != before.Tracking)
        {
            if (wanted.Tracking == TrackingMode.Managed)
            {
                await RequireIdle(request);
            }

            await RequireChanges().SetTracking(id, wanted.Tracking, cancellation);
            await Reconsider(id, cancellation);
        }

        if (wanted.AutoMerge != before.AutoMerge)
        {
            await workspaces.SetAutoMerge(id, wanted.AutoMerge, cancellation);
        }

        if ((wanted.CommitName ?? string.Empty) != (before.CommitName ?? string.Empty) || (wanted.CommitEmail ?? string.Empty) != (before.CommitEmail ?? string.Empty))
        {
            await workspaces.SetCommitIdentity(id, wanted.CommitName ?? string.Empty, wanted.CommitEmail ?? string.Empty, cancellation);
        }

        WorkspaceSettings after = await prompts.SetSettings(id, wanted, cancellation);
        await loops.FollowSavedPrompts();
        List<string> changes = [];

        void Note<T>(string name, T was, T now)
        {
            if (!EqualityComparer<T>.Default.Equals(was, now))
            {
                changes.Add($"{name} {was} -> {now}");
            }
        }

        Note("model", before.Model, after.Model);
        Note("model version", before.ModelVersion ?? "latest", after.ModelVersion ?? "latest");
        Note("effort", before.Effort, after.Effort);
        Note("tracking", before.Tracking, after.Tracking);
        Note("auto merge", before.AutoMerge, after.AutoMerge);
        Note("commit name", before.CommitName ?? string.Empty, after.CommitName ?? string.Empty);
        Note("commit email", before.CommitEmail ?? string.Empty, after.CommitEmail ?? string.Empty);
        Note("sandbox", before.IsSandboxed, after.IsSandboxed);
        Note("web", before.IsWebAllowed, after.IsWebAllowed);
        Note("images", before.IsImageGenerationAllowed, after.IsImageGenerationAllowed);
        Note("instructions", before.Instructions ?? string.Empty, after.Instructions ?? string.Empty);
        Note("status interval", before.StatusMinutes, after.StatusMinutes);
        // Their texts can be long, so the log names them.
        if (!before.SavedPrompts.SequenceEqual(after.SavedPrompts))
        {
            changes.Add($"saved prompts [{string.Join(", ", before.SavedPrompts.Select(prompt => prompt.Name))}] -> [{string.Join(", ", after.SavedPrompts.Select(prompt => prompt.Name))}]");
        }

        if (!before.DisabledPrompts.SequenceEqual(after.DisabledPrompts))
        {
            changes.Add($"global saved prompts turned off {before.DisabledPrompts.Count} -> {after.DisabledPrompts.Count}");
        }

        Note("files of new side sessions", before.SessionFiles ?? string.Empty, after.SessionFiles ?? string.Empty);
        Note("setup script of new side sessions", before.SessionSetupScript ?? string.Empty, after.SessionSetupScript ?? string.Empty);

        if (changes.Count > 0)
        {
            string from = owner is TcpClient { Client.RemoteEndPoint: { } endpoint } ? endpoint.ToString()! : "a client";
            log.Write($"Settings of {(await workspaces.Get(id, cancellation)).Name} changed by {from}: {string.Join(", ", changes)}");
        }

        return after;
    }

    private async Task<WorkspaceCatalog> Catalog(CancellationToken cancellation)
    {
        WorkspaceCatalog catalog = await workspaces.List(cancellation);
        List<WorkspaceInfo> all = [.. catalog.Workspaces, .. catalog.Sessions];
        IReadOnlyList<FinishedWorkspace> done = [.. finishedWork.List().Where(entry => catalog.Workspaces.Any(workspace => workspace.Id == entry.WorkspaceId))];
        return catalog with { Finished = done, Looping = [.. all.Where(workspace => loops.Get(workspace.Id) is not null).Select(workspace => workspace.Id)], Busy = [.. all.Where(workspace => activity.Get(workspace.Id) != WorkspaceState.Ready).Select(workspace => workspace.Id)], Queued = queue.Waiting };
    }

    private Guid RequireWorkspace(RemoteRequest request) => request.WorkspaceId ?? throw new RequestException("The request needs a workspace.");

    private void RequireNotIsolated(Guid id)
    {
        if (workspaces.GetIsolated(id) is not null)
        {
            throw new RequestException("An isolated workspace cannot be renamed or moved.");
        }
    }

    private async Task RequireIsolatedWorkspace(RemoteRequest request)
    {
        if (!(await workspaces.Get(RequireWorkspace(request), CancellationToken.None)).IsIsolated)
        {
            throw new RequestException("The workspace is not isolated.");
        }
    }

    private IGuestKeys Guests() => guests ?? throw new RequestException("This server does not offer guest keys.");

    private IAccounts Accounts() => accounts ?? throw new RequestException("This server does not offer accounts.");

    private IChangeBoard Tracker() => board ?? throw new RequestException("This server has no tracker.");

    private bool RequireEnabled(RemoteRequest request) => request.Enabled ?? throw new RequestException("The request needs enabled.");

    private Guid RequireInvite(RemoteRequest request) => request.InviteId ?? throw new RequestException("The request needs an invite link.");

    private GuestGrant RequireAccount(object owner) => admitted.TryGetValue(owner, out GuestGrant? guest) && guest.IsAccount ? guest : throw new RequestException("Sign in to do this.");

    private Guid RequireKey(RemoteRequest request) => request.KeyId ?? throw new RequestException("The request needs a key.");

    private Guid RequireChange(RemoteRequest request) => request.ChangeId ?? throw new RequestException("The request needs a change.");

    private Guid RequirePrompt(RemoteRequest request) => request.PromptId ?? throw new RequestException("The request needs a prompt.");

    private Guid RequireComment(RemoteRequest request) => request.CommentId ?? throw new RequestException("The request needs a comment.");

    private Guid RequireFile(RemoteRequest request) => request.FileId ?? throw new RequestException("The request needs a file.");

    private Task Note(object owner, Account target, MemberAction action, CancellationToken cancellation, GuestLevel? level = null)
        => Note(target.WorkspaceId, owner, new StoredMemberEvent(default, null, string.Empty, action, target.Id, target.Name) { Level = level }, cancellation);

    // Who did it is whoever the connection is signed in as, or the owner.
    private Task Note(Guid workspaceId, object owner, StoredMemberEvent entry, CancellationToken cancellation)
    {
        GuestGrant? guest = admitted.GetValueOrDefault(owner);
        string name = guest is null ? workspaces.GetOwner(workspaceId)?.Name ?? "Owner" : Accounts().Get(guest.KeyId)?.Name ?? guest.Label;
        return Accounts().Note(workspaceId, entry with { ActorId = guest?.KeyId, ActorName = name }, cancellation);
    }

    private int RequireRevision(RemoteRequest request) => request.Revision ?? throw new RequestException("The request needs a revision.");

    private GuestLevel LevelOf(GuestGrant guest) => guest switch
    {
        { Visitor: not null } => GuestLevel.Reporter,
        { IsAccount: true } => accounts?.Get(guest.KeyId)?.Level ?? GuestLevel.Reporter,
        _ => GuestLevel.Developer
    };

    private GuestAccess Access(GuestGrant guest) => new(LevelOf(guest), guest.IsAccount, guest.Visitor is not null, guest.CanWrite);

    // Guest keys are for the other tracking modes, and accounts and the tracker for the managed one.
    private async Task Reconsider(Guid id, CancellationToken cancellation)
    {
        if ((await workspaces.Get(id, cancellation)).Tracking == TrackingMode.Managed)
        {
            guests?.Disconnect(id);
        }
        else
        {
            accounts?.Disconnect(id);
            board?.DropAnonymous(id);
        }
    }

    private BoardActor Actor(object owner, RemoteRequest request)
    {
        if (!admitted.TryGetValue(owner, out GuestGrant? guest))
        {
            return new(GuestLevel.Admin, workspaces.GetOwner(RequireWorkspace(request))?.Name ?? "Owner");
        }

        return guest.Visitor is { } visitor ? new(GuestLevel.Reporter, guest.Label, Visitor: visitor, Address: guest.Address) : new(LevelOf(guest), Person(guest).Name, guest.KeyId);
    }

    private async Task<RemoteResponse> Change(RemoteRequest request, object owner, Guid changeId, CancellationToken cancellation)
        => new() { Id = 0, Change = await Tracker().Read(RequireWorkspace(request), changeId, Actor(owner, request), cancellation) };

    private async Task SendPrepared(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        Guid main = RequireWorkspace(request);
        Guid change = RequireChange(request);
        Guid prompt = RequirePrompt(request);
        PreparedSend send = await Tracker().Take(main, change, prompt, RequireRevision(request), cancellation);

        try
        {
            Guid session;
            // A session that is yet to be made copies what is attached to its workspace.
            List<string> lines = [];

            foreach (PromptFile file in send.Files)
            {
                lines.Add($"Attached file: {await prompts.Attach(send.SessionId ?? main, file.Name, Convert.ToBase64String(await File.ReadAllBytesAsync(file.Path, cancellation)), cancellation)}");
            }

            string text = PromptPart.Attach(send.Text, string.Join('\n', lines));

            if (request.Loop is { } repeated)
            {
                await loops.Check(send.SessionId ?? main, repeated with { Prompt = text }, cancellation);
            }

            if (send.SessionId is { } existing)
            {
                session = existing;
                // As a message typed in the chat would be, which waits its turn while the AI works.
                await Dispatch(new() { Id = request.Id, Command = RemoteCommand.QueueInput, WorkspaceId = existing, Text = text, Loop = request.Loop, AutoCommit = request.Loop is null ? null : false }, owner, cancellation);
            }
            else
            {
                session = (await RequireChanges().Start(main, text, Requester(owner), cancellation, send.Title, request.Loop, send.Marks)).Id;
                await CreditMerger(session, owner, send.Marks is { AutoComplete: true } or { AutoMerge: true });
            }

            if (credits is not null && send.Contributors.Count > 0)
            {
                await credits.CoAuthor(session, send.Contributors);
            }

            Tracker().Sent(main, change, prompt, session);
        }
        catch
        {
            Tracker().Release(main, change, prompt);
            throw;
        }
    }

    private async Task DeleteChange(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        Guid main = RequireWorkspace(request);
        Guid change = RequireChange(request);

        if (await Tracker().SessionOf(main, change, cancellation) is { } session)
        {
            RemoteRequest deletion = new() { Id = request.Id, Command = RemoteCommand.DeleteSideSession, WorkspaceId = session };
            Action? record = records?.Prepare(deletion, Requester(owner));
            await Dispatch(deletion, owner, cancellation);
            record?.Invoke();
        }

        await Tracker().Remove(main, change);
    }

    // Marks the change of a session, or one of the tracker that has none yet.
    private async Task<RemoteResponse> Mark(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        bool enabled = RequireEnabled(request);
        bool completes = request.Command == RemoteCommand.SetChangeAutoComplete;
        bool byOwner = !admitted.ContainsKey(owner);
        Guid? session = request.ChangeId is { } change
            ? await Tracker().SetMarks(RequireWorkspace(request), change, completes ? enabled : null, completes ? null : enabled, byOwner, cancellation)
            : RequireWorkspace(request);

        if (session is { } marked)
        {
            IChangeAutomation automatic = changeMarks ?? throw new RequestException("Changes are not available.");

            // Taken in turn with the change being marked complete or merged.
            using IDisposable? turn = changeGate is null ? null : await changeGate.Enter(marked, cancellation);
            await (completes ? automatic.SetAutoComplete(marked, enabled, byOwner, cancellation) : automatic.SetAutoMerge(marked, enabled, cancellation));
            await CreditMerger(marked, owner, enabled);
        }

        return request.ChangeId is { } tracked ? await Change(request, owner, tracked, cancellation) : new RemoteResponse { Id = 0, Workspace = await workspaces.Get(RequireWorkspace(request), cancellation) };
    }

    // What happens by itself later is done for whoever asked for it now.
    private async Task CreditMerger(Guid id, object owner, bool asked)
    {
        if (asked && credits is not null && workspaces.GetSide(id) is { IsMerging: false })
        {
            await credits.SetMerger(id, Requester(owner));
        }
    }

    private Task Interrupt(Guid id) => changeMarks?.Interrupt(id) ?? Task.CompletedTask;

    private IChangeCycles RequireCycles() => changeCycles ?? throw new RequestException("Change cycles are not available.");

    private Guid RequireCycle(RemoteRequest request) => request.CycleId ?? throw new RequestException("The request needs a cycle.");

    private RemoteResponse Keys(RemoteRequest request, string? secret = null)
        => new() { Id = 0, GuestKey = secret, GuestKeys = Guests().List(RequireWorkspace(request)), PublicAddress = secret is null ? null : publicAddress };

    // Anything from Developer up can run commands, which the workspace has to be fit for.
    private void RequireExposable(WorkspaceInfo workspace, bool confirmed)
    {
        if (!workspace.IsIsolated && !guestKeysWithoutIsolation)
        {
            throw new RequestException("Letting others run commands needs an isolated workspace. Make the workspace isolated first.");
        }

        if (!workspace.IsIsolated && !confirmed)
        {
            throw new RequestException("Guests of this workspace can run commands as the user the server runs as, with access to the whole machine, and use the server's AI account. Confirm to allow it anyway.");
        }
    }

    private async Task<RemoteResponse> CreateKey(RemoteRequest request, CancellationToken cancellation)
    {
        IGuestKeys store = Guests();
        Guid shared = RequireWorkspace(request);
        WorkspaceInfo workspace = await workspaces.Get(shared, cancellation);

        if (workspaces.GetSide(shared) is not null)
        {
            throw new RequestException("A side session cannot have guest keys. Create the key for its workspace.");
        }

        if (workspace.Tracking == TrackingMode.Managed)
        {
            throw new RequestException("A workspace tracked in managed mode takes accounts instead of guest keys.");
        }

        if (request.Isolated == true)
        {
            await RequireIsolation(cancellation);
            await Isolate(shared, cancellation);
        }

        RequireExposable(await workspaces.Get(shared, cancellation), request.Force == true);
        (GuestKeyInfo _, string secret) = await store.Create(shared, Require(request.Name, "name"), Require(request.Email, "email"), request.ExpiresAt, cancellation);
        return Keys(request, secret) with { LinkName = workspace.LinkName };
    }

    private async Task<WorkspaceInfo> RequireManaged(RemoteRequest request, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await workspaces.Get(RequireWorkspace(request), cancellation);
        return workspace.Side is null && workspace.Tracking == TrackingMode.Managed ? workspace : throw new RequestException("Accounts are for a workspace that is tracked in managed mode.");
    }

    // The owner is above every account; an account only above those of a lower level than its own.
    private Account RequireBelow(RemoteRequest request, object owner)
    {
        Guid id = request.MemberId ?? throw new RequestException("The request needs an account.");
        Account target = Accounts().Get(id) is { } found && found.WorkspaceId == RequireWorkspace(request) ? found : throw new RequestException("The account no longer exists.");

        if (admitted.TryGetValue(owner, out GuestGrant? guest) && target.Level >= LevelOf(guest))
        {
            throw new RequestException("Only accounts below your own level are yours to change.");
        }

        return target;
    }

    private async Task<RemoteResponse> Members(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await RequireManaged(request, cancellation);
        bool isOwner = !admitted.TryGetValue(owner, out GuestGrant? guest);
        AccountDirectory directory = Accounts().Directory(workspace.Id, isOwner ? null : LevelOf(guest!)) with { Blocked = board?.Blocked(workspace.Id) ?? [] };
        return new() { Id = 0, Accounts = directory, LinkName = workspace.LinkName, PublicAddress = isOwner ? publicAddress : null };
    }

    private async Task SetMemberLevel(RemoteRequest request, object owner, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await RequireManaged(request, cancellation);
        GuestLevel level = request.Level ?? throw new RequestException("The request needs a level.");
        Account target = RequireBelow(request, owner);

        if (!Enum.IsDefined(level))
        {
            throw new RequestException("Choose a level.");
        }

        if (admitted.TryGetValue(owner, out GuestGrant? guest) && level >= LevelOf(guest))
        {
            throw new RequestException("You can only give levels below your own.");
        }

        if (target.Level == GuestLevel.Reporter && level > GuestLevel.Reporter)
        {
            RequireExposable(workspace, request.Force == true);
        }

        await Accounts().SetLevel(workspace.Id, target.Id, level, cancellation);

        if (level != target.Level)
        {
            await Note(owner, target, MemberAction.ChangedLevel, cancellation, level);
        }
    }

    private async Task SetAccountSettings(RemoteRequest request, CancellationToken cancellation)
    {
        WorkspaceInfo workspace = await RequireManaged(request, cancellation);
        AccountSettings wanted = request.Accounts ?? throw new RequestException("The request needs settings.");
        AnonymousAccess before = Accounts().Settings(workspace.Id).Anonymous;
        await Accounts().SetSettings(workspace.Id, wanted, cancellation);

        if (before != wanted.Anonymous)
        {
            board?.DropAnonymous(workspace.Id);
        }
    }

    // A guest is told what the workspace's provider offers, and not what is installed on the server.
    private async Task<ModelCatalog> ListModels(RemoteRequest request, bool guest, CancellationToken cancellation)
    {
        AiService service = request.WorkspaceId is { } id ? (await workspaces.Get(id, cancellation)).Service : request.Service ?? throw new RequestException("The request needs a service or a workspace.");
        ModelCatalog catalog = await host.ListModels(service, cancellation);
        RunChoice? current = null;

        if (request.WorkspaceId is { } workspace)
        {
            try
            {
                WorkspaceSettings settings = await prompts.GetSettings(workspace, cancellation);
                current = new RunChoice { Model = settings.Model, Version = settings.ModelVersion, Effort = settings.Effort };
            }
            catch (RequestException)
            {
            }
        }

        return catalog with { Workspace = current, ToolVersion = guest ? null : catalog.ToolVersion };
    }

    private WorkspaceSettings ShownTo(object owner, WorkspaceSettings settings) => admitted.ContainsKey(owner) ? settings with { GlobalCommitName = null, GlobalCommitEmail = null } : settings;

    // An Admin edits what stays within the workspace. What reaches beyond it, or decides how it is tracked, is the owner's.
    private async Task<RemoteRequest> Administered(RemoteRequest request, CancellationToken cancellation)
    {
        WorkspaceSettings wanted = request.Settings ?? throw new RequestException("The request needs settings.");
        WorkspaceSettings current = await prompts.GetSettings(RequireWorkspace(request), cancellation);

        return request with
        {
            Settings = current with
            {
                Model = wanted.Model,
                ModelVersion = wanted.ModelVersion,
                Effort = wanted.Effort,
                StatusMinutes = wanted.StatusMinutes,
                Instructions = wanted.Instructions,
                SavedPrompts = wanted.SavedPrompts,
                DisabledPrompts = wanted.DisabledPrompts,
                AutoMerge = wanted.AutoMerge,
                CommitName = wanted.CommitName,
                CommitEmail = wanted.CommitEmail,
                SessionFiles = wanted.SessionFiles,
                SessionSetupScript = wanted.SessionSetupScript
            }
        };
    }

    private string Require(string? value, string field) => value ?? throw new RequestException($"The request needs a {field}.");
}
