namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Owns the workspaces and the groups they are organized into, and keeps them stored.
/// </summary>
internal interface IWorkspaceManager
{
    /// <summary>
    /// Loads the stored workspaces and reads the folder and provider of each from its AI session; a workspace an older release stored without a usable session is given its first one. A stored workspace whose session cannot be found stays in the file but is not listed.
    /// </summary>
    /// <param name="path">The workspaces file.</param>
    /// <param name="cancellation">Cancels the load.</param>
    /// <exception cref="InvalidDataException">The workspaces file is not valid.</exception>
    Task Open(string path, CancellationToken cancellation);

    /// <summary>
    /// Lists the groups and the workspaces, each in its custom order.
    /// </summary>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The catalog.</returns>
    Task<WorkspaceCatalog> List(CancellationToken cancellation);

    /// <summary>
    /// Finds a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The workspace.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<WorkspaceInfo> Get(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Lists every workspace and side session as they are kept, without asking the AI tool when each was last used.
    /// </summary>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The workspaces and side sessions.</returns>
    Task<IReadOnlyList<WorkspaceInfo>> All(CancellationToken cancellation);

    /// <summary>
    /// Creates a workspace hosted by an existing folder, with the AI session that holds its folder, provider and configuration.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="service">The AI service the workspace's prompts run on for good.</param>
    /// <param name="apiKey">An API key for just the workspace's session, or <see langword="null" />.</param>
    /// <param name="groupId">The group to file the workspace in, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The new workspace.</returns>
    /// <exception cref="RequestException">The folder is missing or already hosts a workspace, the group no longer exists, or the session cannot be made.</exception>
    Task<WorkspaceInfo> Create(string folder, AiService service, string? apiKey, Guid? groupId, CancellationToken cancellation);

    /// <summary>
    /// Renames a workspace by renaming its folder.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The new folder name.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The renamed workspace.</returns>
    /// <exception cref="RequestException">The workspace is unknown, the name is unusable, or another workspace lives inside the folder.</exception>
    Task<WorkspaceInfo> Rename(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Finds the workspace that is opened by a link name.
    /// </summary>
    /// <param name="linkName">The name.</param>
    /// <param name="cancellation">Cancels the search.</param>
    /// <returns>The identifier of the workspace, or <see langword="null" /> when none has the name.</returns>
    Task<Guid?> FindLink(string linkName, CancellationToken cancellation);

    /// <summary>
    /// Changes the name a workspace is opened by, which ends every link that has the old one.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="linkName">The new name.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace as it is now.</returns>
    /// <exception cref="RequestException">The name is not one a link takes, another workspace has it, or the workspace is a side session.</exception>
    Task<WorkspaceInfo> SetLinkName(Guid id, string linkName, CancellationToken cancellation);

    /// <summary>
    /// Moves a workspace to another folder: tells the AI session that the workspace is there now, which is what tracks its place. No file is moved, so the folder must already exist.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="folder">The existing folder the workspace works in from now on.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The moved workspace.</returns>
    /// <exception cref="RequestException">The workspace is unknown, the folder does not exist or already hosts another workspace, or the session cannot be moved.</exception>
    Task<WorkspaceInfo> MoveToFolder(Guid id, string folder, CancellationToken cancellation);

    /// <summary>
    /// Attaches a live AI session to a workspace, replacing any earlier one.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="sessionId">The live AI session identifier.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <exception cref="RequestException">The workspace is unknown.</exception>
    Task AttachSession(Guid id, string sessionId, CancellationToken cancellation);

    /// <summary>
    /// Keeps what a workspace has of its own in place of the server's environment.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="savedPrompts">Its own saved prompts, as they are kept.</param>
    /// <param name="disabledPrompts">The saved prompts of the environment it turned off.</param>
    /// <param name="statusMinutes">Its status interval, or <see langword="null" /> to use the one of the environment.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The workspace as it is now.</returns>
    /// <exception cref="RequestException">The workspace no longer exists.</exception>
    Task<WorkspaceInfo> SetOverrides(Guid id, IReadOnlyList<SavedPrompt> savedPrompts, IReadOnlyList<Guid> disabledPrompts, int? statusMinutes, CancellationToken cancellation);

    /// <summary>
    /// Sets what new side sessions of a workspace are set up with.
    /// </summary>
    /// <param name="id">The main workspace.</param>
    /// <param name="files">The paths to copy, one per line, or <see langword="null" />.</param>
    /// <param name="script">The setup script, or <see langword="null" />.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace.</returns>
    Task<WorkspaceInfo> SetSessionSetup(Guid id, string? files, string? script, CancellationToken cancellation);

    /// <summary>
    /// Adds a side session as a workspace of its own, listed apart from the others.
    /// </summary>
    /// <param name="id">The identifier of the new workspace.</param>
    /// <param name="side">What is kept about it.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace.</returns>
    Task<WorkspaceInfo> AddSide(Guid id, StoredSideSession side, CancellationToken cancellation);

    /// <summary>
    /// Changes what is kept about a side session, and tells the clients when what they see of it changed.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="change">Makes the new record from the current one.</param>
    /// <returns>The new record, or <see langword="null" /> when there is no such side session any more.</returns>
    Task<StoredSideSession?> UpdateSide(Guid id, Func<StoredSideSession, StoredSideSession> change);

    /// <summary>
    /// Gets what is kept about a side session.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <returns>The record, or <see langword="null" /> when the workspace is not a side session.</returns>
    StoredSideSession? GetSide(Guid id);

    /// <summary>
    /// Lists side sessions in the order they were made.
    /// </summary>
    /// <param name="parentId">The main workspace whose sessions to list, or <see langword="null" /> for all.</param>
    /// <returns>The identifiers and records.</returns>
    IReadOnlyList<(Guid Id, StoredSideSession Side)> Sides(Guid? parentId = null);

    /// <summary>
    /// Sets whether the chat of a workspace shows the AI's work, keeps it and tells every client with <see cref="RemoteEventKind.ShowWorkChanged" />; does nothing when it already is so.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="show">Whether the chat shows the AI's work.</param>
    /// <param name="cancellation">Cancels the save.</param>
    /// <returns>The workspace as it now is.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<WorkspaceInfo> SetShowWork(Guid id, bool show, CancellationToken cancellation);

    /// <summary>
    /// Sets how the history of a workspace is tracked.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="tracking">The mode.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace as it now is.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<WorkspaceInfo> SetTracking(Guid id, TrackingMode tracking, CancellationToken cancellation);

    /// <summary>
    /// Sets which pending changes are marked to be merged as soon as they are complete.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="mode">Which ones.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace as it now is.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<WorkspaceInfo> SetAutoMerge(Guid id, AutoMergeMode mode, CancellationToken cancellation);

    /// <summary>
    /// Sets the name and email the owner's commits are made with.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The name; empty leaves both to git.</param>
    /// <param name="email">The email.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace as it now is.</returns>
    /// <exception cref="RequestException">No such workspace exists, only one of the two is given or one of them cannot be used.</exception>
    Task<WorkspaceInfo> SetCommitIdentity(Guid id, string name, string email, CancellationToken cancellation);

    /// <summary>
    /// Tells the name and email set for the owner's commits of a session; a side session has those of its workspace.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <returns>Them, or <see langword="null" /> when none are set.</returns>
    GitPerson? GetOwner(Guid id);

    /// <summary>
    /// Tells the name and email set for the owner's commits in a folder of a workspace or session.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Them, or <see langword="null" /> when none are set.</returns>
    GitPerson? OwnerAt(string folder);

    /// <summary>
    /// Gets who the next commit of a session is to be credited to.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <returns>The record, or <see langword="null" /> when nothing is recorded.</returns>
    StoredCredit? GetCredit(Guid id);

    /// <summary>
    /// Gets the capability and effort a workspace's settings say, while its session holds others that were chosen for one message.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>Them, or <see langword="null" /> when the session holds its own.</returns>
    RunChoice? GetOwnRun(Guid id);

    /// <summary>
    /// Gets the change cycles of a workspace.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <returns>The cycles, the oldest first.</returns>
    IReadOnlyList<StoredCycle> GetCycles(Guid id);

    /// <summary>
    /// Changes the change cycles of a workspace and tells the clients.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="change">Makes the new list from the one there is, or returns that one to leave it.</param>
    /// <returns>The workspace with its cycles.</returns>
    /// <exception cref="RequestException">The workspace does not exist.</exception>
    Task<WorkspaceInfo> UpdateCycles(Guid id, Func<IReadOnlyList<StoredCycle>, IReadOnlyList<StoredCycle>> change);

    /// <summary>
    /// Keeps or forgets what <see cref="GetOwnRun" /> tells.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="own">What the settings say, or <see langword="null" /> once the session holds it again.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>A task that completes once it is kept.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task SetOwnRun(Guid id, RunChoice? own, CancellationToken cancellation);

    /// <summary>
    /// Changes who the next commit of a session is to be credited to.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="change">Makes the new record from the one there is.</param>
    /// <returns>A task that completes once it is kept.</returns>
    Task UpdateCredit(Guid id, Func<StoredCredit?, StoredCredit?> change);

    /// <summary>
    /// Records that a workspace now lives in a virtual machine: its folder becomes the mount of the machine's files, the AI session is told, and the workspace is no longer sandboxed, since its commands run inside the machine.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="isolated">Where the workspace lives.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>The workspace as it now is.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<WorkspaceInfo> SetIsolated(Guid id, IsolatedWorkspace isolated, CancellationToken cancellation);

    /// <summary>
    /// Gets where an isolated workspace lives.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>Where it lives, or <see langword="null" /> when it is not isolated.</returns>
    IsolatedWorkspace? GetIsolated(Guid id);

    /// <summary>
    /// Lists the isolated workspaces.
    /// </summary>
    /// <returns>Each isolated workspace with where it lives.</returns>
    IReadOnlyList<(Guid Id, IsolatedWorkspace Isolated)> Isolations();

    /// <summary>
    /// Sets whether the AI of a workspace is sandboxed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="sandboxed">Whether it is.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The workspace.</returns>
    /// <exception cref="RequestException">No such workspace exists.</exception>
    Task<WorkspaceInfo> SetSandbox(Guid id, bool sandboxed, CancellationToken cancellation);

    /// <summary>
    /// Moves a workspace into a group, or out of any group; it goes to the end of that group.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="groupId">The group, or <see langword="null" /> for no group.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The updated workspace.</returns>
    /// <exception cref="RequestException">The workspace or group is unknown.</exception>
    Task<WorkspaceInfo> Move(Guid id, Guid? groupId, CancellationToken cancellation);

    /// <summary>
    /// Creates a group.
    /// </summary>
    /// <param name="name">The group's name.</param>
    /// <param name="parentId">The group to create it in, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The new group.</returns>
    /// <exception cref="RequestException">The parent is unknown, or the name is empty or already used by another group in the same place.</exception>
    Task<WorkspaceGroup> CreateGroup(string name, Guid? parentId, CancellationToken cancellation);

    /// <summary>
    /// Renames a group.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The renamed group.</returns>
    /// <exception cref="RequestException">The group is unknown, or the name is empty or already used by another group in the same place.</exception>
    Task<WorkspaceGroup> RenameGroup(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Moves a group, with everything in it, into another group or to the top level.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="parentId">The new parent group, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The moved group.</returns>
    /// <exception cref="RequestException">The group or parent is unknown, the parent is the group or inside it, or the name is already used in the new place.</exception>
    Task<WorkspaceGroup> MoveGroup(Guid id, Guid? parentId, CancellationToken cancellation);

    /// <summary>
    /// Moves a group up or down among the groups with the same parent.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="offset">How many places to move: negative is up, positive is down. It stops at the first or last place.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <exception cref="RequestException">The group is unknown.</exception>
    Task ShiftGroup(Guid id, int offset, CancellationToken cancellation);

    /// <summary>
    /// Deletes a group; the workspaces and groups in it are kept and move into its parent.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <exception cref="RequestException">The group is unknown.</exception>
    Task DeleteGroup(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Deletes a workspace, optionally with its folder.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="deleteFolder">Whether to delete the workspace's folder and its contents too.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <exception cref="RequestException">The workspace is unknown, or its folder is shared with another workspace or too important to delete.</exception>
    Task Delete(Guid id, bool deleteFolder, CancellationToken cancellation);

    /// <summary>
    /// Refuses a deletion that <see cref="Delete" /> would refuse, before anything else is removed for it.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="deleteFolder">Whether its folder is to be deleted.</param>
    /// <param name="cancellation">Cancels the check.</param>
    /// <returns>A task that completes when it may be deleted.</returns>
    /// <exception cref="RequestException">It may not.</exception>
    Task RequireDeletable(Guid id, bool deleteFolder, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class WorkspaceManager(IWorkspaceStore store, IFolderBrowser folders, IEventHub events, IPrompterHost host) : IWorkspaceManager
{
    private readonly SemaphoreSlim gate = new(1, 1);

    private readonly LinkNames linkNames = new();

    private readonly List<WorkspaceInfo> workspaces = [];

    private readonly List<WorkspaceGroup> groups = [];

    private readonly List<StoredWorkspace> unresolved = [];

    private readonly ConcurrentDictionary<Guid, StoredCredit> credits = new();

    private readonly ConcurrentDictionary<Guid, RunChoice> ownRuns = new();

    private readonly ConcurrentDictionary<Guid, IReadOnlyList<StoredCycle>> cycles = new();

    private volatile IReadOnlyList<(Guid Id, string Folder, GitPerson Person)> owners = [];

    // Read without the lock where the answer only has to be as new as the last change.
    private readonly ConcurrentDictionary<Guid, StoredSideSession> sides = new();

    private readonly ConcurrentDictionary<Guid, IsolatedWorkspace> isolations = new();

    private (Guid Id, StoredSideSession Side)[] ordered = [];

    private readonly HashSet<Guid> adopting = [];

    private readonly StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <inheritdoc />
    public async Task Open(string path, CancellationToken cancellation)
    {
        store.Open(path);
        StoredCatalog loaded = await store.Load(cancellation);
        List<StoredWorkspace> entries = [];
        bool changed = false;

        foreach (StoredWorkspace stored in loaded.Workspaces)
        {
            if (stored.SessionId is null && stored.Folder is { } folder)
            {
                try
                {
                    entries.Add(stored with { SessionId = await host.CreateSession(folder, stored.Service ?? AiService.ClaudeCode, null, cancellation), Folder = null, Service = null });
                    changed = true;
                    continue;
                }
                catch (RequestException)
                {
                }
            }

            if (stored is { Adopt: true, SessionId: { } adoptable })
            {
                try
                {
                    await host.Adopt(adoptable, cancellation);
                    entries.Add(stored with { Adopt = false });
                    changed = true;
                    continue;
                }
                catch (RequestException)
                {
                }
            }

            entries.Add(stored);
        }

        Dictionary<string, PromptSessionInfo> sessions = (await host.Prompter.List(cancellation)).ToDictionary(info => info.Id);

        using (await Lock(cancellation))
        {
            workspaces.Clear();
            unresolved.Clear();
            sides.Clear();
            isolations.Clear();
            adopting.Clear();
            credits.Clear();
            ownRuns.Clear();
            cycles.Clear();
            groups.Clear();
            groups.AddRange(loaded.Groups);

            foreach (StoredWorkspace stored in entries)
            {
                if (stored.Credit is { } credit)
                {
                    credits[stored.Id] = credit;
                }

                if (stored.OwnRun is { } own)
                {
                    ownRuns[stored.Id] = own;
                }

                if (stored.Cycles is { Count: > 0 } repeated)
                {
                    cycles[stored.Id] = repeated;
                }

                // A side session is known by its own records, also when its AI session is lost, so that it can still be removed.
                if (stored.Side is { } side)
                {
                    sides[stored.Id] = side;
                    workspaces.Add(new WorkspaceInfo { Id = stored.Id, Folder = side.Folder, Service = side.Service, SessionId = stored.SessionId, SavedPrompts = stored.SavedPrompts ?? [], DisabledPrompts = stored.DisabledPrompts ?? [], StatusMinutes = stored.StatusMinutes, ShowWork = stored.ShowWork, IsSandboxed = stored.IsSandboxed, Tracking = stored.Tracking, AutoMerge = stored.AutoMerge, CommitName = stored.CommitName, CommitEmail = stored.CommitEmail, LastUpdated = sessions.GetValueOrDefault(stored.SessionId ?? string.Empty)?.LastLoaded });
                }
                else if (stored.SessionId is { } sessionId && sessions.TryGetValue(sessionId, out PromptSessionInfo? info) && info.WorkspacePath is { } folder)
                {
                    workspaces.Add(new WorkspaceInfo { Id = stored.Id, LinkName = stored.LinkName, Folder = folder, Service = ServiceOf(info.Provider), SessionId = sessionId, GroupId = stored.GroupId, LastUpdated = info.LastLoaded, SavedPrompts = stored.SavedPrompts ?? [], DisabledPrompts = stored.DisabledPrompts ?? [], StatusMinutes = stored.StatusMinutes, ShowWork = stored.ShowWork, IsSandboxed = stored.IsSandboxed, Tracking = stored.Tracking, AutoMerge = stored.AutoMerge, CommitName = stored.CommitName, CommitEmail = stored.CommitEmail, IsIsolated = stored.Isolation is not null, SessionFiles = stored.SessionFiles, SessionSetupScript = stored.SessionSetupScript });

                    if (stored.Isolation is { } isolated)
                    {
                        isolations[stored.Id] = isolated;
                    }

                    if (stored.Adopt)
                    {
                        adopting.Add(stored.Id);
                    }
                }
                else
                {
                    unresolved.Add(stored);
                }
            }

            KeepOrphansAway(entries);
            changed = NameLinks() || changed;
            ReadOwners();
            Order();

            if (changed)
            {
                await Save(cancellation, false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceCatalog> List(CancellationToken cancellation)
    {
        Dictionary<string, PromptSessionInfo>? sessions = null;

        try
        {
            sessions = (await host.Prompter.List(cancellation)).ToDictionary(info => info.Id);
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException or InvalidOperationException)
        {
        }

        using (await Lock(cancellation))
        {
            if (sessions is not null)
            {
                for (int index = 0; index < workspaces.Count; index++)
                {
                    if (workspaces[index].SessionId is { } sessionId && sessions.TryGetValue(sessionId, out PromptSessionInfo? info) && workspaces[index].LastUpdated != info.LastLoaded)
                    {
                        workspaces[index] = workspaces[index] with { LastUpdated = info.LastLoaded };
                    }
                }
            }

            return Snapshot();
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> Get(Guid id, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            return Present(Find(id));
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkspaceInfo>> All(CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            return [.. workspaces.Select(Present)];
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> Create(string folder, AiService service, string? apiKey, Guid? groupId, CancellationToken cancellation)
    {
        if (!await folders.Exists(folder, cancellation))
        {
            throw new RequestException($"The folder '{folder}' does not exist.");
        }

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        using (await Lock(cancellation))
        {
            if (workspaces.Any(workspace => string.Equals(workspace.Folder, full, comparison)))
            {
                throw new RequestException("This folder already hosts a workspace.");
            }

            if (groupId is { } target && groups.All(group => group.Id != target))
            {
                throw new RequestException("The group no longer exists.");
            }

            string sessionId = await host.CreateSession(full, service, apiKey, cancellation);
            WorkspaceInfo created = new() { Id = Guid.NewGuid(), LinkName = linkNames.Suggest(full, TakenLinks(null)), Folder = full, Service = service, SessionId = sessionId, GroupId = groupId, LastUpdated = await Loaded(sessionId, cancellation), ShowWork = host.Get().NewWorkspaces.ShowWork, IsSandboxed = host.Get().NewWorkspaces.IsSandboxed, Tracking = host.Get().NewWorkspaces.Tracking };
            workspaces.Add(created);

            try
            {
                await Save(cancellation);
            }
            catch
            {
                workspaces.Remove(created);
                await Discard(sessionId);
                throw;
            }

            return created;
        }
    }

    /// <inheritdoc />
    public async Task<Guid?> FindLink(string linkName, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            return workspaces.FirstOrDefault(workspace => workspace.LinkName == linkName)?.Id;
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetLinkName(Guid id, string linkName, CancellationToken cancellation)
    {
        string name = linkName.Trim();

        if (!linkNames.IsValid(name))
        {
            throw new RequestException("A link name is lowercase letters, digits and hyphens, at most 64 of them.");
        }

        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (sides.ContainsKey(id))
            {
                throw new RequestException("A side session has no link name.");
            }

            if (workspace.LinkName == name)
            {
                return workspace;
            }

            if (TakenLinks(id).Contains(name))
            {
                throw new RequestException("Another workspace has this link name.");
            }

            return await Replace(workspace with { LinkName = name }, cancellation);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> Rename(Guid id, string name, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (workspaces.Any(other => other.Id != id && !sides.ContainsKey(other.Id) && IsInside(other.Folder, workspace.Folder)))
            {
                throw new RequestException("Another workspace lives inside this folder, so it cannot be renamed.");
            }

            string renamedFolder = await folders.Rename(workspace.Folder, name, cancellation);

            if (workspace.SessionId is { } sessionId)
            {
                try
                {
                    await host.MoveSession(sessionId, renamedFolder, cancellation);
                }
                catch (RequestException)
                {
                    await folders.Rename(renamedFolder, Path.GetFileName(Path.TrimEndingDirectorySeparator(workspace.Folder)), CancellationToken.None);
                    throw;
                }
            }

            WorkspaceInfo renamed = workspace with { Folder = renamedFolder };
            workspaces[workspaces.IndexOf(workspace)] = renamed;
            await Save(cancellation);
            return Present(renamed);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> MoveToFolder(Guid id, string folder, CancellationToken cancellation)
    {
        if (!await folders.Exists(folder, cancellation))
        {
            throw new RequestException($"The folder '{folder}' does not exist.");
        }

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (string.Equals(workspace.Folder, full, comparison))
            {
                return workspace;
            }

            if (workspaces.Any(other => string.Equals(other.Folder, full, comparison)))
            {
                throw new RequestException("This folder already hosts a workspace.");
            }

            if (workspace.SessionId is { } sessionId)
            {
                await host.MoveSession(sessionId, full, cancellation);
            }

            WorkspaceInfo moved = workspace with { Folder = full };
            workspaces[workspaces.IndexOf(workspace)] = moved;
            await Save(cancellation);
            return moved;
        }
    }

    /// <inheritdoc />
    public async Task AttachSession(Guid id, string sessionId, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            await Replace(Find(id) with { SessionId = sessionId }, cancellation, false);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetShowWork(Guid id, bool show, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (workspace.ShowWork == show)
            {
                return Present(workspace);
            }

            WorkspaceInfo updated = await Replace(workspace with { ShowWork = show }, cancellation, false);
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.ShowWorkChanged, WorkspaceId = id, ShowWork = show });
            return updated;
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetIsolated(Guid id, IsolatedWorkspace isolated, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (workspace.SessionId is { } sessionId)
            {
                await host.MoveSession(sessionId, isolated.MountFolder, cancellation);
            }

            isolations[id] = isolated;
            WorkspaceInfo moved = workspace with { Folder = isolated.MountFolder, IsIsolated = true, IsSandboxed = false };
            workspaces[workspaces.IndexOf(workspace)] = moved;
            await Save(cancellation);
            return Present(moved);
        }
    }

    /// <inheritdoc />
    public IsolatedWorkspace? GetIsolated(Guid id) => isolations.GetValueOrDefault(id);

    /// <inheritdoc />
    public IReadOnlyList<(Guid Id, IsolatedWorkspace Isolated)> Isolations() => [.. isolations.Select(pair => (pair.Key, pair.Value))];

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetSandbox(Guid id, bool sandboxed, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);
            return workspace.IsSandboxed == sandboxed ? Present(workspace) : await Replace(workspace with { IsSandboxed = sandboxed }, cancellation, false);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetTracking(Guid id, TrackingMode tracking, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);
            return workspace.Tracking == tracking ? Present(workspace) : await Replace(workspace with { Tracking = tracking }, cancellation);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetAutoMerge(Guid id, AutoMergeMode mode, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);
            return workspace.AutoMerge == mode ? Present(workspace) : await Replace(workspace with { AutoMerge = mode }, cancellation);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetCommitIdentity(Guid id, string name, string email, CancellationToken cancellation)
    {
        string trimmed = name.Trim();
        string mail = email.Trim();

        if (CommitIdentity.Problem(trimmed, mail) is { } problem)
        {
            throw new RequestException(problem);
        }

        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);
            WorkspaceInfo updated = workspace with { CommitName = trimmed.Length > 0 ? trimmed : null, CommitEmail = mail.Length > 0 ? mail : null };
            return updated == workspace ? Present(workspace) : await Replace(updated, cancellation);
        }
    }

    /// <inheritdoc />
    public GitPerson? GetOwner(Guid id)
    {
        Guid owner = sides.TryGetValue(id, out StoredSideSession? side) ? side.ParentId : id;
        return owners.FirstOrDefault(entry => entry.Id == owner).Person;
    }

    /// <inheritdoc />
    public GitPerson? OwnerAt(string folder) => owners.FirstOrDefault(entry => string.Equals(entry.Folder, folder, StringComparison.Ordinal)).Person;

    /// <inheritdoc />
    public StoredCredit? GetCredit(Guid id) => credits.GetValueOrDefault(id);

    /// <inheritdoc />
    public RunChoice? GetOwnRun(Guid id) => ownRuns.GetValueOrDefault(id);

    /// <inheritdoc />
    public IReadOnlyList<StoredCycle> GetCycles(Guid id) => cycles.GetValueOrDefault(id) ?? [];

    /// <inheritdoc />
    public async Task<WorkspaceInfo> UpdateCycles(Guid id, Func<IReadOnlyList<StoredCycle>, IReadOnlyList<StoredCycle>> change)
    {
        using (await Lock(CancellationToken.None))
        {
            WorkspaceInfo workspace = Find(id);
            IReadOnlyList<StoredCycle> before = GetCycles(id);
            IReadOnlyList<StoredCycle> after = change(before);

            if (ReferenceEquals(before, after))
            {
                return Present(workspace);
            }

            if (after.Count == 0)
            {
                cycles.TryRemove(id, out _);
            }
            else
            {
                cycles[id] = after;
            }

            await Save(CancellationToken.None);
            return Present(workspace);
        }
    }

    /// <inheritdoc />
    public async Task SetOwnRun(Guid id, RunChoice? own, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            Find(id);

            if (own is null)
            {
                ownRuns.TryRemove(id, out _);
            }
            else
            {
                ownRuns[id] = own;
            }

            await Save(cancellation, false);
        }
    }

    /// <inheritdoc />
    public async Task UpdateCredit(Guid id, Func<StoredCredit?, StoredCredit?> change)
    {
        using (await Lock(CancellationToken.None))
        {
            StoredCredit? before = credits.GetValueOrDefault(id);
            StoredCredit? after = change(before);

            if (ReferenceEquals(before, after) || workspaces.All(workspace => workspace.Id != id))
            {
                return;
            }

            if (after is null)
            {
                credits.TryRemove(id, out _);
            }
            else
            {
                credits[id] = after;
            }

            await Save(CancellationToken.None, false);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetOverrides(Guid id, IReadOnlyList<SavedPrompt> savedPrompts, IReadOnlyList<Guid> disabledPrompts, int? statusMinutes, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);
            return savedPrompts.SequenceEqual(workspace.SavedPrompts) && disabledPrompts.SequenceEqual(workspace.DisabledPrompts) && statusMinutes == workspace.StatusMinutes
                ? Present(workspace)
                : await Replace(workspace with { SavedPrompts = savedPrompts, DisabledPrompts = disabledPrompts, StatusMinutes = statusMinutes }, cancellation, false);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetSessionSetup(Guid id, string? files, string? script, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);
            string? list = string.IsNullOrWhiteSpace(files) ? null : files.Trim();
            string? setup = string.IsNullOrWhiteSpace(script) ? null : script.Trim();
            return list == workspace.SessionFiles && setup == workspace.SessionSetupScript ? workspace : await Replace(workspace with { SessionFiles = list, SessionSetupScript = setup }, cancellation, false);
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceInfo> AddSide(Guid id, StoredSideSession side, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo parent = Find(side.ParentId);

            if (sides.ContainsKey(side.ParentId))
            {
                throw new RequestException("A side session cannot have side sessions of its own.");
            }

            WorkspaceInfo created = new() { Id = id, Folder = side.Folder, Service = side.Service, LastUpdated = DateTimeOffset.UtcNow, ShowWork = parent.ShowWork, IsSandboxed = parent.IsSandboxed, IsIsolated = parent.IsIsolated, Tracking = parent.Tracking, SavedPrompts = parent.SavedPrompts, DisabledPrompts = parent.DisabledPrompts, StatusMinutes = parent.StatusMinutes };
            sides[id] = side;
            workspaces.Add(created);
            Order();

            try
            {
                await Save(cancellation);
            }
            catch
            {
                workspaces.Remove(created);
                sides.TryRemove(id, out _);
                Order();
                throw;
            }

            return Present(created);
        }
    }

    /// <inheritdoc />
    public async Task<StoredSideSession?> UpdateSide(Guid id, Func<StoredSideSession, StoredSideSession> change)
    {
        using (await Lock(CancellationToken.None))
        {
            if (!sides.TryGetValue(id, out StoredSideSession? current))
            {
                return null;
            }

            WorkspaceInfo workspace = Find(id);
            SideSession? before = Present(workspace).Side;
            StoredSideSession updated = change(current);

            if (updated == current)
            {
                return current;
            }

            sides[id] = updated;
            Order();

            try
            {
                await Save(CancellationToken.None, Present(workspace).Side != before);
            }
            catch
            {
                sides[id] = current;
                Order();
                throw;
            }

            return updated;
        }
    }

    /// <inheritdoc />
    public StoredSideSession? GetSide(Guid id) => sides.GetValueOrDefault(id);

    /// <inheritdoc />
    public IReadOnlyList<(Guid Id, StoredSideSession Side)> Sides(Guid? parentId = null) => [.. Volatile.Read(ref ordered).Where(entry => parentId is null || entry.Side.ParentId == parentId)];

    /// <inheritdoc />
    public async Task<WorkspaceInfo> Move(Guid id, Guid? groupId, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (groupId is { } target && groups.All(group => group.Id != target))
            {
                throw new RequestException("The group no longer exists.");
            }

            if (groupId == workspace.GroupId)
            {
                return workspace;
            }

            WorkspaceInfo moved = workspace with { GroupId = groupId };
            workspaces.Remove(workspace);
            workspaces.Add(moved);
            await Save(cancellation);
            return moved;
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceGroup> CreateGroup(string name, Guid? parentId, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            if (parentId is { } parent)
            {
                FindGroup(parent);
            }

            WorkspaceGroup created = new() { Id = Guid.NewGuid(), Name = ValidateGroupName(name, parentId, null), ParentId = parentId };
            groups.Add(created);
            await Save(cancellation);
            return created;
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceGroup> RenameGroup(Guid id, string name, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceGroup group = FindGroup(id);
            WorkspaceGroup renamed = group with { Name = ValidateGroupName(name, group.ParentId, id) };
            groups[groups.IndexOf(group)] = renamed;
            await Save(cancellation);
            return renamed;
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceGroup> MoveGroup(Guid id, Guid? parentId, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceGroup group = FindGroup(id);

            if (parentId is { } parent)
            {
                FindGroup(parent);

                for (Guid? ancestor = parent; ancestor is { } current; ancestor = groups.FirstOrDefault(other => other.Id == current)?.ParentId)
                {
                    if (current == id)
                    {
                        throw new RequestException("A group cannot be moved into itself.");
                    }
                }
            }

            ValidateGroupName(group.Name, parentId, id);
            WorkspaceGroup moved = group with { ParentId = parentId };

            if (parentId != group.ParentId)
            {
                groups.Remove(group);
                groups.Add(moved);
            }

            await Save(cancellation);
            return moved;
        }
    }

    /// <inheritdoc />
    public async Task ShiftGroup(Guid id, int offset, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceGroup group = FindGroup(id);
            Shift(groups, group, offset, other => other.ParentId == group.ParentId);
            await Save(cancellation);
        }
    }

    /// <inheritdoc />
    public async Task DeleteGroup(Guid id, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceGroup removed = FindGroup(id);
            groups.Remove(removed);

            for (int index = 0; index < groups.Count; index++)
            {
                if (groups[index].ParentId == id)
                {
                    groups[index] = groups[index] with { ParentId = removed.ParentId };
                }
            }

            for (int index = 0; index < workspaces.Count; index++)
            {
                if (workspaces[index].GroupId == id)
                {
                    workspaces[index] = workspaces[index] with { GroupId = removed.ParentId };
                }
            }

            await Save(cancellation);
        }
    }

    /// <inheritdoc />
    public async Task Delete(Guid id, bool deleteFolder, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (deleteFolder)
            {
                RequireUnshared(workspace);
                await folders.Delete(workspace.Folder, cancellation);
            }

            workspaces.Remove(workspace);
            sides.TryRemove(id, out _);
            isolations.TryRemove(id, out _);
            ownRuns.TryRemove(id, out _);
            cycles.TryRemove(id, out _);
            Order();
            await Save(cancellation);
            store.DeleteAttachments(id);
            store.DeleteMessages(id);
            store.DeleteInputs(id);
            store.DeleteErrors(id);
        }
    }

    /// <inheritdoc />
    public async Task RequireDeletable(Guid id, bool deleteFolder, CancellationToken cancellation)
    {
        using (await Lock(cancellation))
        {
            WorkspaceInfo workspace = Find(id);

            if (deleteFolder)
            {
                RequireUnshared(workspace);
                folders.RequireRemovable(workspace.Folder);
            }
        }
    }

    // Workspaces that cannot be listed for now keep their names, so no other takes them meanwhile.
    private HashSet<string> TakenLinks(Guid? except) => [.. workspaces.Where(workspace => workspace.Id != except).Select(workspace => workspace.LinkName).Concat(unresolved.Where(stored => stored.Id != except).Select(stored => stored.LinkName)).OfType<string>()];

    private bool NameLinks()
    {
        HashSet<string> taken = TakenLinks(null);
        bool named = false;

        for (int index = 0; index < workspaces.Count; index++)
        {
            if (workspaces[index].LinkName is null && !sides.ContainsKey(workspaces[index].Id))
            {
                string name = linkNames.Suggest(workspaces[index].Folder, taken);
                taken.Add(name);
                workspaces[index] = workspaces[index] with { LinkName = name };
                named = true;
            }
        }

        return named;
    }

    // Side sessions of the workspace itself are removed with it.
    private void RequireUnshared(WorkspaceInfo workspace)
    {
        if (workspaces.Any(other => other.Id != workspace.Id && sides.GetValueOrDefault(other.Id)?.ParentId != workspace.Id && (IsInside(other.Folder, workspace.Folder) || IsInside(workspace.Folder, other.Folder))))
        {
            throw new RequestException("Another workspace uses this folder, so it cannot be deleted.");
        }
    }

    private async Task<IDisposable> Lock(CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        return new Releaser(gate);
    }

    private AiService ServiceOf(PromptProvider provider)
        => provider switch
        {
            PromptProvider.Codex => AiService.Codex,
            PromptProvider.Local => AiService.Local,
            _ => AiService.ClaudeCode
        };

    private async Task Discard(string sessionId)
    {
        try
        {
            await host.Prompter.Delete(sessionId, CancellationToken.None);
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<DateTimeOffset> Loaded(string sessionId, CancellationToken cancellation)
    {
        try
        {
            return (await host.Prompter.List(cancellation)).FirstOrDefault(info => info.Id == sessionId)?.LastLoaded ?? DateTimeOffset.UtcNow;
        }
        catch (Exception exception) when (exception is PromptSessionException or IOException or InvalidOperationException)
        {
            return DateTimeOffset.UtcNow;
        }
    }

    // A side session whose workspace cannot be listed could not be reached either, so it waits with it until that one is back.
    private void KeepOrphansAway(IReadOnlyList<StoredWorkspace> entries)
    {
        HashSet<Guid> listed = [.. workspaces.Select(workspace => workspace.Id)];

        foreach ((Guid id, StoredSideSession side) in sides.Where(entry => !listed.Contains(entry.Value.ParentId)).ToList())
        {
            sides.TryRemove(id, out _);
            workspaces.RemoveAll(workspace => workspace.Id == id);
            unresolved.Add(entries.First(entry => entry.Id == id) with { Side = side });
        }
    }

    // Called with the lock held, so that listing the side sessions needs none.
    private void Order() => Volatile.Write(ref ordered, [.. workspaces.Where(workspace => sides.ContainsKey(workspace.Id)).Select(workspace => (workspace.Id, sides[workspace.Id]))]);

    private WorkspaceCatalog Snapshot() => new() { IsSandboxPartial = OperatingSystem.IsWindows(), Groups = [.. groups], Workspaces = [.. workspaces.Where(workspace => !sides.ContainsKey(workspace.Id)).Select(Present)], Sessions = [.. workspaces.Where(workspace => sides.ContainsKey(workspace.Id)).Select(Present)] };

    private WorkspaceInfo Present(WorkspaceInfo workspace)
        => sides.TryGetValue(workspace.Id, out StoredSideSession? side)
            ? workspace with { Side = new SideSession { ParentId = side.ParentId, ParentName = workspaces.FirstOrDefault(parent => parent.Id == side.ParentId)?.Name ?? string.Empty, Name = side.Name, State = side.State, StartedFrom = side.StartedFrom, IntegrateWhenFinished = side.IntegrateWhenFinished, CommitBringIn = side.CommitBringIn, Error = side.Error, UnsentTask = side.UnsentTask, Title = side.Title, IsSpeculation = side.IsSpeculation, IsComplete = side.IsComplete, IsClosed = side.IsClosed, IsMerging = side.IsMerging, AutoComplete = side.AutoComplete, AutoMerge = side.AutoMerge, CycleId = side.CycleId }, Tracking = workspaces.FirstOrDefault(parent => parent.Id == side.ParentId)?.Tracking ?? workspace.Tracking, IsIsolated = workspaces.FirstOrDefault(parent => parent.Id == side.ParentId)?.IsIsolated ?? workspace.IsIsolated }
            : cycles.TryGetValue(workspace.Id, out IReadOnlyList<StoredCycle>? kept) ? workspace with { Cycles = [.. kept.Select(cycle => cycle.Cycle)] } : workspace;

    private void Shift<T>(List<T> items, T item, int offset, Func<T, bool> isSibling)
    {
        int step = Math.Sign(offset);
        int position = items.IndexOf(item);

        for (int remaining = Math.Abs(offset); remaining > 0; remaining--)
        {
            int next = position + step;

            while (next >= 0 && next < items.Count && !isSibling(items[next]))
            {
                next += step;
            }

            if (next < 0 || next >= items.Count)
            {
                return;
            }

            (items[position], items[next]) = (items[next], items[position]);
            position = next;
        }
    }

    private async Task<WorkspaceInfo> Replace(WorkspaceInfo updated, CancellationToken cancellation, bool announce = true)
    {
        workspaces[workspaces.FindIndex(workspace => workspace.Id == updated.Id)] = updated;
        await Save(cancellation, announce);
        return Present(updated);
    }

    private async Task Save(CancellationToken cancellation, bool announce = true)
    {
        ReadOwners();
        await store.Save(new StoredCatalog { Groups = [.. groups], Workspaces = [.. workspaces.Select(workspace => new StoredWorkspace { Side = sides.GetValueOrDefault(workspace.Id), LinkName = workspace.LinkName, SessionFiles = workspace.SessionFiles, SessionSetupScript = workspace.SessionSetupScript, Id = workspace.Id, SessionId = workspace.SessionId, GroupId = workspace.GroupId, SavedPrompts = workspace.SavedPrompts.Count > 0 ? workspace.SavedPrompts : null, DisabledPrompts = workspace.DisabledPrompts.Count > 0 ? workspace.DisabledPrompts : null, StatusMinutes = workspace.StatusMinutes, ShowWork = workspace.ShowWork, IsSandboxed = workspace.IsSandboxed, Tracking = workspace.Tracking, AutoMerge = workspace.AutoMerge, CommitName = workspace.CommitName, CommitEmail = workspace.CommitEmail, Credit = credits.GetValueOrDefault(workspace.Id), OwnRun = ownRuns.GetValueOrDefault(workspace.Id), Cycles = cycles.GetValueOrDefault(workspace.Id), Isolation = isolations.GetValueOrDefault(workspace.Id), Adopt = adopting.Contains(workspace.Id) }), .. unresolved] }, cancellation);

        if (announce)
        {
            events.Publish(new RemoteEvent { Kind = RemoteEventKind.WorkspacesChanged, WorkspaceId = Guid.Empty });
        }
    }

    // Git asks for the owner of a folder while other work holds the lock, so the names are read from a copy.
    private void ReadOwners()
    {
        Dictionary<Guid, GitPerson> set = workspaces.Where(workspace => workspace is { CommitName: not null, CommitEmail: not null }).ToDictionary(workspace => workspace.Id, workspace => new GitPerson(workspace.CommitName!, workspace.CommitEmail!));
        owners = [.. workspaces.Select(workspace => (workspace.Id, workspace.Folder, Person: set.GetValueOrDefault(sides.TryGetValue(workspace.Id, out StoredSideSession? side) ? side.ParentId : workspace.Id))).Where(entry => entry.Person is not null).Select(entry => (entry.Id, entry.Folder, entry.Person!))];
    }

    private string ValidateGroupName(string name, Guid? parentId, Guid? ignore)
    {
        string trimmed = name.Trim();

        if (trimmed.Length == 0)
        {
            throw new RequestException("The group name is empty.");
        }

        if (groups.Any(group => group.Id != ignore && group.ParentId == parentId && string.Equals(group.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            throw new RequestException($"A group named '{trimmed}' already exists here.");
        }

        return trimmed;
    }

    private WorkspaceGroup FindGroup(Guid id) => groups.FirstOrDefault(group => group.Id == id) ?? throw new RequestException("The group no longer exists.");

    private WorkspaceInfo Find(Guid id) => workspaces.FirstOrDefault(workspace => workspace.Id == id) ?? throw new RequestException("The workspace no longer exists.");

    private bool IsInside(string child, string parent) => string.Equals(child, parent, comparison) || child.StartsWith(parent.TrimEnd('/', '\\') + Path.DirectorySeparatorChar, comparison);

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
