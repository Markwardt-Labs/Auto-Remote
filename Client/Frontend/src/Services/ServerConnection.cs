namespace Markwardt.AutoRemote.Client;

/// <summary>
/// An authenticated connection to a server. Requests may overlap; each call completes when its own response arrives.
/// </summary>
internal interface IServerConnection : IAsyncDisposable
{
    /// <summary>
    /// Raised when the server pushes an event; on the thread the connection was opened on when it has a synchronization context.
    /// </summary>
    event Action<RemoteEvent>? EventReceived;

    /// <summary>
    /// Raised when the connection to the server is lost. It keeps trying to reopen by itself, so <see cref="Reconnected" /> follows once it succeeds.
    /// </summary>
    event Action? Lost;

    /// <summary>
    /// Raised once the connection was reopened after it was lost, which means events were missed meanwhile and whatever follows them must be read again; on the thread the connection was opened on when it has a synchronization context.
    /// </summary>
    event Action? Reconnected;

    /// <summary>
    /// Gets the version the server reported when the connection was opened, or <see langword="null" /> from a server that predates the update system; it is read again whenever the connection is reopened.
    /// </summary>
    string? ServerVersion { get; }

    /// <summary>
    /// Gets who the server took this connection for when it was made with a guest key, which may only reach one workspace, or <see langword="null" /> for the owner.
    /// </summary>
    GuestIdentity? Guest { get; }

    /// <summary>
    /// Gets the address the connection reaches the server at, as <c>host:port</c>.
    /// </summary>
    string? Address { get; }

    /// <summary>
    /// Drops the connection and opens a new one, for a connection that may have died silently, such as when the app was in the background; <see cref="Reconnected" /> is raised once it is open.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="IOException">The server cannot be reached.</exception>
    Task Reconnect(CancellationToken cancellation);

    /// <summary>
    /// Lists the server's workspaces and the groups they are organized into.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The groups and workspaces, each in its custom order.</returns>
    Task<WorkspaceCatalog> ListWorkspaces(CancellationToken cancellation);

    /// <summary>
    /// Creates a workspace in an existing folder on the server.
    /// </summary>
    /// <param name="folder">The folder's absolute path on the server.</param>
    /// <param name="service">The AI service the workspace runs on for good, or <see langword="null" /> for the default of the server's environment.</param>
    /// <param name="apiKey">An API key for just this workspace's session, or <see langword="null" /> to sign in the way the tool is signed in on the server.</param>
    /// <param name="groupId">The group to file the workspace in, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The new workspace.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceInfo> CreateWorkspace(string folder, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation);

    /// <summary>
    /// Makes a side session of a workspace.
    /// </summary>
    /// <param name="id">The main workspace.</param>
    /// <param name="name">The name of the session.</param>
    /// <param name="start">What its files start from.</param>
    /// <param name="firstTask">Its first prompt, or <see langword="null" />.</param>
    /// <param name="bringIn">Whether it is brought into the main workspace by itself once its work is done.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The session, which is still being set up.</returns>
    Task<WorkspaceInfo> CreateSideSession(Guid id, string name, SideSessionStart start, string? firstTask, bool bringIn, CancellationToken cancellation);

    /// <summary>
    /// Renames a side session.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The session.</returns>
    Task<WorkspaceInfo> RenameSideSession(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Sets how a workspace is tracked.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="tracking">The mode.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The workspace as it now is.</returns>
    Task<WorkspaceInfo> SetTracking(Guid id, TrackingMode tracking, CancellationToken cancellation);

    /// <summary>
    /// Starts a change in a workspace that is tracked in simple mode.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="request">What the change should do, which is also its first task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The session of the pending change.</returns>
    Task<WorkspaceInfo> StartChange(Guid id, string request, CancellationToken cancellation);

    /// <summary>
    /// Marks a complete pending change to be merged into the history of the workspace, which the integration does in turn and then removes its session.
    /// </summary>
    /// <param name="id">The session of the change.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>A task that completes once the change is merged.</returns>
    Task MergeChange(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Marks a pending change complete or incomplete.
    /// </summary>
    /// <param name="id">The session of the change.</param>
    /// <param name="complete">Whether it is complete.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The session as it now is.</returns>
    Task<WorkspaceInfo> SetChangeComplete(Guid id, bool complete, CancellationToken cancellation);

    /// <summary>
    /// Removes a side session for good.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>A task that completes once it is gone.</returns>
    Task DeleteSideSession(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Has the main workspace's AI bring a side session into it.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>A task that completes once the session is locked.</returns>
    Task IntegrateSideSession(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Cancels bringing a side session into its main workspace.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>A task that completes once the session is unlocked.</returns>
    Task CancelIntegration(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Sets whether a side session is brought into its main workspace by itself once its work is done.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="enabled">Whether it is.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>A task that completes once set.</returns>
    Task SetIntegrateWhenFinished(Guid id, bool enabled, CancellationToken cancellation);

    /// <summary>
    /// Lists what changed in a side session since it started.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The changed files.</returns>
    Task<IReadOnlyList<GitChange>> GetSessionChanges(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Compares a file of a side session with how it was when the session started.
    /// </summary>
    /// <param name="id">The side session.</param>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The comparison.</returns>
    Task<GitDiff> GetSessionDiff(Guid id, string path, CancellationToken cancellation);

    /// <summary>
    /// Renames a workspace by renaming its folder.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The new folder name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The renamed workspace.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceInfo> RenameWorkspace(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Moves a workspace to another existing folder on the server: the AI session is told that the workspace is there now, and no file is moved.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="folder">The existing folder on the server the workspace works in from now on.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The moved workspace.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceInfo> MoveWorkspaceToFolder(Guid id, string folder, CancellationToken cancellation);

    /// <summary>
    /// Moves a workspace into a group, or out of any.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="groupId">The group, or <see langword="null" /> for none.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The updated workspace.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceInfo> MoveWorkspace(Guid id, Guid? groupId, CancellationToken cancellation);

    /// <summary>
    /// Creates a group.
    /// </summary>
    /// <param name="name">The group's name.</param>
    /// <param name="parentId">The group to create it in, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The new group.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceGroup> CreateGroup(string name, Guid? parentId, CancellationToken cancellation);

    /// <summary>
    /// Renames a group.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The renamed group.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceGroup> RenameGroup(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Moves a group, with everything in it, into another group or to the top level.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="parentId">The new parent group, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The moved group.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceGroup> MoveGroup(Guid id, Guid? parentId, CancellationToken cancellation);

    /// <summary>
    /// Deletes a group; the workspaces and groups in it are kept and move into its parent.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task DeleteGroup(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Moves a group up or down among the groups with the same parent.
    /// </summary>
    /// <param name="id">The group identifier.</param>
    /// <param name="offset">How many places to move: negative is up, positive is down.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task ShiftGroup(Guid id, int offset, CancellationToken cancellation);

    /// <summary>
    /// Deletes a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="deleteFolder">Whether to delete the workspace's folder too.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task DeleteWorkspace(Guid id, bool deleteFolder, CancellationToken cancellation);

    /// <summary>
    /// Lists the sub-folders of a folder on the server.
    /// </summary>
    /// <param name="path">The folder; <see langword="null" /> for the server's default folder.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The listing.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<FolderListing> ListFolders(string? path, CancellationToken cancellation);

    /// <summary>
    /// Creates a folder on the server.
    /// </summary>
    /// <param name="parent">The folder to create it in.</param>
    /// <param name="name">The new folder's name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The listing of the new folder.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<FolderListing> CreateFolder(string parent, string name, CancellationToken cancellation);

    /// <summary>
    /// Reads a chunk of a workspace's conversation.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="before">The cursor of <see cref="ChatHistory.Older" /> to read before, or <see langword="null" /> for the newest messages.</param>
    /// <param name="limit">The most messages to read, or <see langword="null" /> for the server's default.</param>
    /// <param name="characters">The most characters of text to read (at least one message is always read), or <see langword="null" /> for the server\'s default.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The chunk in order and whether the AI is working.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<ChatHistory> GetHistory(Guid id, string? before, int? limit, int? characters, CancellationToken cancellation);

    /// <summary>
    /// Sends a prompt to the AI in a workspace. It is accepted at once, also while the AI works, and the conversation arrives as events.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused; <see cref="RemoteException.OverLimit" /> is set when it did because a usage window is at or past the maximum, in which case <see cref="PromptOverLimit" /> sends the prompt once the user confirmed.</exception>
    Task Prompt(Guid id, string text, CancellationToken cancellation);

    /// <summary>
    /// Sends a prompt that goes ahead although a usage window is at or past the maximum, which the user confirmed: the workspace ignores the maximum until the work the prompt starts is done.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task PromptOverLimit(Guid id, string text, CancellationToken cancellation);

    /// <summary>
    /// Sends a prompt whose changes are committed once its work is done; one that joins work under way has that work committed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The prompt.</param>
    /// <param name="ignoreLimit">Whether the user confirmed that the work starts although a usage window is at or past the maximum.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused, as <see cref="Prompt" /> says.</exception>
    Task PromptWithCommit(Guid id, string text, bool ignoreLimit, CancellationToken cancellation);

    /// <summary>
    /// Has the server draw a Mermaid diagram.
    /// </summary>
    /// <param name="source">The Mermaid text.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The diagram as SVG.</returns>
    /// <exception cref="RemoteException">The server could not draw the diagram.</exception>
    Task<string> RenderDiagram(string source, CancellationToken cancellation);

    /// <summary>
    /// Ends the automatic pause of a workspace without telling the AI to resume; what the chat runs by itself, a loop included, is then held until it is resumed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task CancelLimitPause(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Lets a workspace that is paused at the usage limit go on, while no usage window is used up.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused, for example because the workspace is not paused or a usage window is used up.</exception>
    Task ContinueLimitPause(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads the work of a workspace that waits for the local AI.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The waiting work, or <see langword="null" /> when nothing waits.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<QueueStatus?> GetQueuedWork(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Removes the work of a workspace that waits for the local AI.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="keep">Whether the server keeps the text of the removed prompt as a saved input.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>What was removed, or <see langword="null" /> when nothing waited.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<QueueStatus?> CancelQueuedWork(Guid id, bool keep, CancellationToken cancellation);

    /// <summary>
    /// Reads the swarm of the server.
    /// </summary>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> GetSwarm(CancellationToken cancellation);

    /// <summary>
    /// Changes the swarm settings of the server.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> SetSwarm(SwarmServer settings, CancellationToken cancellation);

    /// <summary>
    /// Changes the settings of a paired server.
    /// </summary>
    /// <param name="peer">The settings.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> SetSwarmPeer(SwarmPeer peer, CancellationToken cancellation);

    /// <summary>
    /// Forgets a paired server.
    /// </summary>
    /// <param name="peerId">The server.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> RevokeSwarmPeer(string peerId, CancellationToken cancellation);

    /// <summary>
    /// Makes a pairing code another server can pair with.
    /// </summary>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> CreatePairingCode(CancellationToken cancellation);

    /// <summary>
    /// Pairs with the server that made a code.
    /// </summary>
    /// <param name="address">Its host and port.</param>
    /// <param name="code">The code.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> PairWithCode(string address, string code, CancellationToken cancellation);

    /// <summary>
    /// Writes a pairing invitation to the drive of the server.
    /// </summary>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> WriteDriveInvitation(CancellationToken cancellation);

    /// <summary>
    /// Pairs with the server of a pairing on the drive.
    /// </summary>
    /// <param name="peerId">The server.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> ConfirmDrivePairing(string peerId, CancellationToken cancellation);

    /// <summary>
    /// Reads from and writes to the drive of the server.
    /// </summary>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> SyncDrive(CancellationToken cancellation);

    /// <summary>
    /// Delegates a task from a workspace by hand.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="task">The task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> DelegateTask(Guid id, SwarmTaskRequest task, CancellationToken cancellation);

    /// <summary>
    /// Cancels a delegated task.
    /// </summary>
    /// <param name="taskId">The task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> CancelSwarmTask(Guid taskId, CancellationToken cancellation);

    /// <summary>
    /// Delegates an ended task again.
    /// </summary>
    /// <param name="taskId">The task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> RetrySwarmTask(Guid taskId, CancellationToken cancellation);

    /// <summary>
    /// Has the AI of the task's workspace bring the result of a finished task into it.
    /// </summary>
    /// <param name="taskId">The task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> BringInSwarmTask(Guid taskId, CancellationToken cancellation);

    /// <summary>
    /// Sets whether the result of a delegated task is brought into its workspace by itself once it is done; turning it off also cancels bringing it in that has not started.
    /// </summary>
    /// <param name="taskId">The task.</param>
    /// <param name="enabled">Whether it is.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> SetSwarmTaskBringIn(Guid taskId, bool enabled, CancellationToken cancellation);

    /// <summary>
    /// Makes a side session that starts from the result of a finished delegated task, to go on with it by hand.
    /// </summary>
    /// <param name="taskId">The task.</param>
    /// <param name="name">The name of the session, or <see langword="null" /> to name it after the task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The session.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceInfo> ContinueSwarmTask(Guid taskId, string? name, CancellationToken cancellation);

    /// <summary>
    /// Removes an ended task.
    /// </summary>
    /// <param name="taskId">The task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The swarm as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmStatus> DiscardSwarmTask(Guid taskId, CancellationToken cancellation);

    /// <summary>
    /// Reads everything about a delegated task.
    /// </summary>
    /// <param name="taskId">The task.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The task.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<SwarmTaskDetail> GetSwarmTask(Guid taskId, CancellationToken cancellation);

    /// <summary>
    /// Stores a file on the server so that a prompt can refer to it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The file name.</param>
    /// <param name="data">The file content.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The path of the file on the server.</returns>
    /// <exception cref="RemoteException">The server refused, for example because the file is too large.</exception>
    Task<string> UploadAttachment(Guid id, string name, ReadOnlyMemory<byte> data, CancellationToken cancellation);

    /// <summary>
    /// Has the server turn recorded speech into text as a saved input of the workspace: the entry exists at once, marked as being converted, and fills with the text when it is ready, which every client is told with an event.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="audio">The WAV recording, 16 kHz, mono, 16 bit.</param>
    /// <param name="cancellation">Cancels the request, not the conversion.</param>
    /// <returns>The saved inputs now, including the one being converted.</returns>
    /// <exception cref="RemoteException">The recording was refused.</exception>
    Task<IReadOnlyList<SavedInput>> TranscribeSavedInput(Guid id, ReadOnlyMemory<byte> audio, CancellationToken cancellation);

    /// <summary>
    /// Removes a saved input without taking it, which stops a conversion of speech that is running and dismisses one that failed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputId">The saved input.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<SavedInput>> DiscardSavedInput(Guid id, Guid inputId, CancellationToken cancellation);

    /// <summary>
    /// Tells the server that this connection has a workspace open, in place of the one it had open before: the server then reports every change in the workspace's folder, whoever makes it, as events to all connections.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task WatchWorkspace(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Lists a folder inside a workspace's folder.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The folder relative to the workspace folder; empty for the workspace folder.</param>
    /// <param name="showHidden">Whether to include the entries that a <c>.filehide</c> file hides.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The folder's entries.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceFiles> ListFiles(Guid id, string path, bool showHidden, CancellationToken cancellation);

    /// <summary>
    /// Searches a workspace's files by name or by content.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The text to find.</param>
    /// <param name="content">Whether to search the contents of the files instead of their names.</param>
    /// <param name="showHidden">Whether to include the files that a <c>.filehide</c> file hides.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The hits.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<FileSearchResult>> SearchFiles(Guid id, string text, bool content, bool showHidden, CancellationToken cancellation);

    /// <summary>
    /// Reads a text or image file inside a workspace's folder.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The file relative to the workspace folder.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The file text or picture.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<FileContent> ReadFile(Guid id, string path, CancellationToken cancellation);

    /// <summary>
    /// Reads a file again that is shown as an image, without having its bytes sent again while they are the same.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The file relative to the workspace folder.</param>
    /// <param name="knownVersion">The <see cref="FileImage.Version" /> of what is shown.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The file as it is now; the picture of one that has not changed comes without its <see cref="FileImage.Data" />.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<FileContent> ReadFileAgain(Guid id, string path, string knownVersion, CancellationToken cancellation);

    /// <summary>
    /// Asks the server to clone a repository into a new folder and create a workspace in it.
    /// </summary>
    /// <param name="url">The repository URL.</param>
    /// <param name="parent">The existing folder on the server to create the clone's folder in.</param>
    /// <param name="name">The new folder's name, or <see langword="null" /> to name it after the repository.</param>
    /// <param name="service">The AI service the workspace runs on for good, or <see langword="null" /> for the default of the server's environment.</param>
    /// <param name="apiKey">An API key for just this workspace's session, or <see langword="null" />.</param>
    /// <param name="groupId">The group to file the workspace in, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The new workspace.</returns>
    /// <exception cref="RemoteException">The server refused or the clone failed.</exception>
    Task<WorkspaceInfo> CloneWorkspace(string url, string parent, string? name, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation);

    /// <summary>
    /// Reads the git state of a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The state; not a repository when the workspace has none.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<GitStatus> GetGitStatus(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Lists the paths of a workspace that differ from the head commit, and the ones git ignores.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The paths.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<GitChange>> GetGitChanges(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads a chunk of a workspace's git history, newest commit first.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="skip">How many of the newest commits to skip.</param>
    /// <param name="limit">The most commits to read, or <see langword="null" /> for the server's default.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The chunk.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<GitHistory> GetGitHistory(Guid id, int skip, int? limit, CancellationToken cancellation);

    /// <summary>
    /// Lists the paths a commit changed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="commit">The commit hash.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The paths.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<GitChange>> GetGitCommitChanges(Guid id, string commit, CancellationToken cancellation);

    /// <summary>
    /// Reads the diff of one file.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The file relative to the workspace folder.</param>
    /// <param name="commit">The commit to diff against its parent, or <see langword="null" /> to diff the working tree against the head.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The diff.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<GitDiff> GetGitDiff(Guid id, string path, string? commit, CancellationToken cancellation);

    /// <summary>
    /// Commits every change of a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="message">The commit message.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitCommit(Guid id, string message, CancellationToken cancellation);

    /// <summary>
    /// Lists the saved prompts a workspace offers.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>Those of the server's environment the workspace has not turned off, then its own.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<SavedPrompt>> GetSavedPrompts(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Commits every change of a workspace as the Auto Commit action, which the chat notes with the message.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="message">The commit message the AI wrote.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitAutoCommit(Guid id, string message, CancellationToken cancellation);

    /// <summary>
    /// Asks the AI for a commit message of eight words or less for the changes that are not committed yet.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The message.</returns>
    /// <exception cref="RemoteException">There is nothing to commit, or the AI could not answer.</exception>
    Task<string> GenerateCommitMessage(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Lists the chat inputs saved in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The saved inputs: the queued ones first, in the order they are sent, then the others, the last saved first.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<SavedInput>> GetSavedInputs(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Saves a chat input in a workspace as its newest saved input.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The chat input.</param>
    /// <param name="autoCommit">Whether the changes are committed after the work it starts.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RemoteException">The text is empty or too long, or the server refused.</exception>
    Task<IReadOnlyList<SavedInput>> SaveInput(Guid id, string text, bool autoCommit, CancellationToken cancellation);

    /// <summary>
    /// Sets whether the changes are committed after the work a saved input starts.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputId">The saved input.</param>
    /// <param name="autoCommit">Whether they are.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RemoteException">The saved input is gone, or the server refused.</exception>
    Task<IReadOnlyList<SavedInput>> SetSavedInputAutoCommit(Guid id, Guid inputId, bool autoCommit, CancellationToken cancellation);

    /// <summary>
    /// Moves a queued input among the queued ones.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputId">The queued input.</param>
    /// <param name="offset">How many places: negative is sooner, positive later.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RemoteException">The input is no longer queued, or the server refused.</exception>
    Task<IReadOnlyList<SavedInput>> MoveQueuedInput(Guid id, Guid inputId, int offset, CancellationToken cancellation);

    /// <summary>
    /// Replaces the text of a queued input, which stays queued where it is.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputId">The queued input.</param>
    /// <param name="text">The new text.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RemoteException">The input is no longer queued, or the server refused.</exception>
    Task<IReadOnlyList<SavedInput>> EditQueuedInput(Guid id, Guid inputId, string text, CancellationToken cancellation);

    /// <summary>
    /// Lists the errors the AI of a workspace ended with in the last 30 days.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The errors, the newest first.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<ErrorEntry>> GetErrors(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Sets whether the chat of a workspace shows the AI's work, for every client of the server.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="show">Whether the chat shows the tool calls and results of the AI, dimmed.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task SetShowWork(Guid id, bool show, CancellationToken cancellation);

    /// <summary>
    /// Removes a saved input from a workspace and returns it, so the caller can put it into the chat input.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputId">The saved input.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The saved input that was removed.</returns>
    /// <exception cref="RemoteException">The saved input was already taken, or the server refused.</exception>
    Task<SavedInput> TakeSavedInput(Guid id, Guid inputId, CancellationToken cancellation);

    /// <summary>
    /// Discards every change of a workspace that is not committed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitReset(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Creates a branch at the head of a workspace and checks it out.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The branch name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitCreateBranch(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Creates a tag at the head of a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The tag name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitCreateTag(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Sets the remote of a workspace, making it a repository first when it is not one.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="url">The repository URL.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitSetRemote(Guid id, string url, CancellationToken cancellation);

    /// <summary>
    /// Checks out a branch, tag or commit of a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The branch, tag or commit.</param>
    /// <param name="force">Whether to discard changes that are not committed first.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitCheckout(Guid id, string name, bool force, CancellationToken cancellation);

    /// <summary>
    /// Deletes a branch locally and on the remote.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The branch.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitDeleteBranch(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Deletes a tag locally and on the remote.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The tag.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitDeleteTag(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Compares a branch with another.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="baseBranch">The branch it is compared with.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>How they stand.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<GitBranchState> GetGitBranchState(Guid id, string branch, string baseBranch, CancellationToken cancellation);

    /// <summary>
    /// Collapses the commits of a branch that another lacks into one, then force-pushes it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="branch">The branch to squash.</param>
    /// <param name="baseBranch">The branch it is squashed against.</param>
    /// <param name="message">The message of the one commit.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitSquash(Guid id, string branch, string baseBranch, string message, CancellationToken cancellation);

    /// <summary>
    /// Rebases a branch onto another, with the AI resolving conflicts, then force-pushes it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="branch">The branch to rebase.</param>
    /// <param name="onto">The branch to rebase it onto.</param>
    /// <param name="squashMessage">The message to squash the branch's own commits into first, or <see langword="null" /> not to.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused or the conflicts could not be resolved.</exception>
    Task GitRebase(Guid id, string branch, string onto, string? squashMessage, CancellationToken cancellation);

    /// <summary>
    /// Brings a branch into another as a fast-forward and deletes the merged branch everywhere.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="source">The branch to merge.</param>
    /// <param name="target">The branch it is merged into.</param>
    /// <param name="squashMessage">The message to squash the source into first, or <see langword="null" /> not to.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused or the conflicts could not be resolved.</exception>
    Task GitMerge(Guid id, string source, string target, string? squashMessage, CancellationToken cancellation);

    /// <summary>
    /// Fetches the remote of a workspace with pruning.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitFetch(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Tells the server that a workspace is on screen here, so that no client shows it as finished any longer.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    Task MarkOpened(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Fetches and pulls the checked out branch of a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitSync(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Sets the git user name and email on the server.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The user name.</param>
    /// <param name="email">The email.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitSetIdentity(Guid id, string name, string email, CancellationToken cancellation);

    /// <summary>
    /// Cancels the git action running in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task GitCancel(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Stops the work running in a workspace at once, keeping what it did.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused: nothing runs, or the workspace is already stopping or canceling.</exception>
    Task StopWorkspace(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads the state a workspace is in.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The state.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceState> GetWorkspaceState(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads the usage limits of an AI service, as the server last read them (at most a minute old).
    /// </summary>
    /// <param name="service">The AI service.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The limits; with no windows when the service reports none.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<UsageStatus> GetUsage(AiService service, CancellationToken cancellation);

    /// <summary>
    /// Reads what the server's computer has and what the workspaces take of it.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The report.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<ResourceReport> GetResources(CancellationToken cancellation);

    /// <summary>
    /// Queues an input, which the server sends once the work of the workspace is over, at once when there is none, ahead of further runs of a loop.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The input.</param>
    /// <param name="autoCommit">Whether the changes are committed after its work.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The saved inputs now.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<SavedInput>> QueueInput(Guid id, string text, bool autoCommit, CancellationToken cancellation);

    /// <summary>
    /// Pauses a workspace: the AI is told to pause its work and what runs by itself waits until it is resumed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task PauseWorkspace(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Lets the work of a workspace that runs by itself go on after it was paused or stopped, and an AI told to pause resume its work.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task ResumeAutomation(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads what is up next in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The agenda.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<Agenda> GetAgenda(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Lists the guest keys of a workspace, the newest first. Only the owner may.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The keys.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<GuestKeyInfo>> ListGuestKeys(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Creates a guest key for a workspace. Only the owner may.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The name of who the key is for.</param>
    /// <param name="email">Their email.</param>
    /// <param name="expiresAt">When the key stops working, or <see langword="null" /> for never.</param>
    /// <param name="maxUses">How many connections the key allows in all, or <see langword="null" /> for any number.</param>
    /// <param name="confirmed">Whether the owner confirmed the warning that a guest of a workspace that is not isolated can run commands on the whole machine.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The secret of the new key, which cannot be asked for again, and the keys of the workspace.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<(string Secret, IReadOnlyList<GuestKeyInfo> Keys)> CreateGuestKey(Guid id, string name, string email, DateTimeOffset? expiresAt, int? maxUses, bool confirmed, CancellationToken cancellation);

    /// <summary>
    /// Revokes a guest key, which drops the guests connected with it. Only the owner may.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The keys of the workspace.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<GuestKeyInfo>> RevokeGuestKey(Guid id, Guid keyId, CancellationToken cancellation);

    /// <summary>
    /// Changes the name and email of a guest key.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="name">The new name.</param>
    /// <param name="email">The new email.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The keys of the workspace.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IReadOnlyList<GuestKeyInfo>> UpdateGuestKey(Guid id, Guid keyId, string name, string email, CancellationToken cancellation);

    /// <summary>
    /// Gives a guest key merge access to pending changes, or takes it away.
    /// </summary>
    /// <param name="id">The workspace the key opens.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="canMerge">Whether it may merge.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The keys of the workspace.</returns>
    Task<IReadOnlyList<GuestKeyInfo>> SetGuestKeyMerge(Guid id, Guid keyId, bool canMerge, CancellationToken cancellation);

    /// <summary>
    /// Asks what the server can do about isolated workspaces and, for a workspace, the state of its machine.
    /// </summary>
    /// <param name="id">The workspace, or <see langword="null" /> to ask only what the server offers.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The status, whose notice says what is missing when the server cannot isolate.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IsolationStatus> GetIsolation(Guid? id, CancellationToken cancellation);

    /// <summary>
    /// Moves a workspace into its own virtual machine.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The workspace as it is now.</returns>
    /// <exception cref="RemoteException">The server refused, for instance because it cannot run machines.</exception>
    Task<WorkspaceInfo> MakeIsolated(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Adds a folder as a workspace that runs in its own virtual machine; when the machine cannot be made, no workspace is added.
    /// </summary>
    /// <param name="folder">The folder on the server.</param>
    /// <param name="service">The AI service the workspace runs on for good, or <see langword="null" /> for the default of the server's environment.</param>
    /// <param name="apiKey">An API key for just this workspace's session, or <see langword="null" />.</param>
    /// <param name="groupId">The group to file the workspace in, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The new workspace.</returns>
    /// <exception cref="RemoteException">The server refused or the machine could not be made.</exception>
    Task<WorkspaceInfo> CreateIsolatedWorkspace(string folder, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation);

    /// <summary>
    /// Clones a repository straight into a new isolated workspace, so the clone never touches the server's own disk.
    /// </summary>
    /// <param name="url">The repository URL.</param>
    /// <param name="parent">The existing folder on the server to create the clone's folder in.</param>
    /// <param name="name">The new folder's name, or <see langword="null" /> to name it after the repository.</param>
    /// <param name="service">The AI service the workspace runs on for good, or <see langword="null" /> for the default of the server's environment.</param>
    /// <param name="apiKey">An API key for just this workspace's session, or <see langword="null" />.</param>
    /// <param name="groupId">The group to file the workspace in, or <see langword="null" /> for the top level.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The new workspace.</returns>
    /// <exception cref="RemoteException">The server refused or the clone failed.</exception>
    Task<WorkspaceInfo> CloneIsolatedWorkspace(string url, string parent, string? name, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation);

    /// <summary>
    /// Takes a snapshot of the machine of an isolated workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The status with the snapshots.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IsolationStatus> CreateSnapshot(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Sets the machine of an isolated workspace back to a snapshot.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The status with the snapshots.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IsolationStatus> ResetToSnapshot(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Deletes a snapshot of the machine of an isolated workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The status with the snapshots.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IsolationStatus> DeleteSnapshot(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Stores a git login for one host in the machine of an isolated workspace only.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="host">The git host, such as github.com.</param>
    /// <param name="user">The user name.</param>
    /// <param name="secret">The password or token.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is stored.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task SetGitCredential(Guid id, string host, string user, string secret, CancellationToken cancellation);

    /// <summary>
    /// Checks what the server's computer needs for isolated workspaces without changing anything.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The requirements and whether each is met.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IsolationSetup> GetIsolationSetup(CancellationToken cancellation);

    /// <summary>
    /// Has the server install and configure what isolated workspaces need on its computer, which can take minutes.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>What was done, the state afterwards and, when the server could not get administrator rights, the command to run by hand.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IsolationSetup> ConfigureIsolation(CancellationToken cancellation);

    /// <summary>
    /// Asks for the steps to configure the server's computer by hand.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The state with the script as the output and the command that runs it.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<IsolationSetup> GetIsolationInstructions(CancellationToken cancellation);

    /// <summary>
    /// Reads a page of the activity of a workspace, the newest first.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="before">The cursor to read older entries with, or <see langword="null" /> for the newest.</param>
    /// <param name="limit">The most entries to read.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The page.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<ActivityPage> GetActivity(Guid id, string? before, int limit, CancellationToken cancellation);

    /// <summary>
    /// Sets whether the changes are committed after the AI brought something in.
    /// </summary>
    /// <param name="id">The workspace it is brought into.</param>
    /// <param name="inputId">The bring-in, as the agenda names it.</param>
    /// <param name="enabled">Whether they are.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task SetBringInCommit(Guid id, Guid inputId, bool enabled, CancellationToken cancellation);

    /// <summary>
    /// Sets whether the changes of a workspace are committed once the AI's work is over.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="enabled">Whether they are.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task SetAutoCommit(Guid id, bool enabled, CancellationToken cancellation);

    /// <summary>
    /// Starts a loop of the AI in a workspace: the prompt is sent over and over on the interval until the condition ends the loop or it is cancelled.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="loop">The prompt, the interval and the condition.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task StartLoop(Guid id, LoopSettings loop, CancellationToken cancellation);

    /// <summary>
    /// Changes the loop that runs in a workspace, from its next run on.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="loop">The prompt, the interval and the condition as they are to be.</param>
    /// <param name="startedAt">When the loop that is meant started, so a loop that took its place is not changed.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused, for example because the loop ended.</exception>
    Task UpdateLoop(Guid id, LoopSettings loop, DateTimeOffset startedAt, CancellationToken cancellation);

    /// <summary>
    /// Cancels the loop of a workspace without stopping the run in progress.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="startedAt">When the loop that is shown started, so a loop that took its place is left running, or <see langword="null" /> for whichever runs. The server tells what runs afterwards either way.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task CancelLoop(Guid id, DateTimeOffset? startedAt, CancellationToken cancellation);

    /// <summary>
    /// Reads the loop that runs in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The loop, or <see langword="null" /> when none runs.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<LoopInfo?> GetLoop(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Reads how a workspace's AI session is run.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceSettings> GetWorkspaceSettings(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Changes how a workspace's AI session is run; the provider cannot be changed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="settings">The new settings.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The settings as they now are.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<WorkspaceSettings> SetWorkspaceSettings(Guid id, WorkspaceSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Reads the environment of the server's AI: where the tools are, the keys they sign in with and the local models.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The environment; API keys never come back, only whether they are set.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<AiEnvironment> GetAiEnvironment(CancellationToken cancellation);

    /// <summary>
    /// Changes the environment of the server's AI.
    /// </summary>
    /// <param name="environment">The new environment; an API key left <see langword="null" /> stays as it is and an empty one is removed.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The environment as it now is.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<AiEnvironment> SetAiEnvironment(AiEnvironment environment, CancellationToken cancellation);

    /// <summary>
    /// Asks the local model server which models it offers.
    /// </summary>
    /// <param name="server">The address to ask, or <see langword="null" /> for the one of the environment.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The names of the models.</returns>
    /// <exception cref="RemoteException">The server refused or the model server could not be reached.</exception>
    Task<IReadOnlyList<string>> ListLocalModels(string? server, CancellationToken cancellation);

    /// <summary>
    /// Asks the Stable Diffusion server which checkpoints it offers.
    /// </summary>
    /// <param name="server">The address to ask, or <see langword="null" /> for the one of the environment.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The names of the checkpoints.</returns>
    /// <exception cref="RemoteException">The server refused or the image server could not be reached.</exception>
    Task<IReadOnlyList<string>> ListImageModels(string? server, CancellationToken cancellation);

    /// <summary>
    /// Lists the script and task runs the server holds for a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The runs with their output.</returns>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task<ScriptRuns> GetScripts(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Runs a <c>.cs</c> script or a <c>.task</c> file of a workspace; it is accepted once it started, and its progress arrives as events.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The file, relative to the workspace folder.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <remarks>The display of this machine (X11 or Wayland) is sent along so that a graphical script can open its window here; the server uses it only when this machine is its own.</remarks>
    /// <exception cref="RemoteException">The server refused, for example because the file is already running.</exception>
    Task RunScript(Guid id, string path, CancellationToken cancellation);

    /// <summary>
    /// Stops the run of a script, or of all the scripts of a task.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The file of the run.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task StopScript(Guid id, string path, CancellationToken cancellation);

    /// <summary>
    /// Writes a line to the standard input of a running script.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The script.</param>
    /// <param name="text">The line.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task SendScriptInput(Guid id, string path, string text, CancellationToken cancellation);

    /// <summary>
    /// Forgets a finished run on the server.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="path">The file of the run.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused.</exception>
    Task RemoveScript(Guid id, string path, CancellationToken cancellation);

    /// <summary>
    /// Makes the server download the newest release from GitHub and restart with it; it is accepted once the download is complete, and the server restarts shortly after, which loses the connection until it is back.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <exception cref="RemoteException">The server refused, for example because there is no newer release or it does not run from an installed release.</exception>
    Task UpdateServer(CancellationToken cancellation);

    /// <summary>
    /// Opens <see cref="IServerConnection" /> instances.
    /// </summary>
    public interface IFactory
    {
        /// <summary>
        /// Connects to a server and authenticates with its access key.
        /// </summary>
        /// <param name="settings">The server to reach.</param>
        /// <param name="cancellation">Cancels the attempt.</param>
        /// <returns>The open connection.</returns>
        /// <exception cref="UnauthorizedAccessException">The server rejected the access key.</exception>
        /// <exception cref="IOException">The server could not be reached in time, refused the connection or closed it.</exception>
        Task<IServerConnection> Connect(ConnectionSettings settings, CancellationToken cancellation);
    }

    /// <inheritdoc />
    public sealed class Factory(IMessageChannel.IFactory channels, ILog log, Func<string, string?>? environment = null, ILocalServers? locals = null) : IFactory
    {
        private readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        /// <inheritdoc />
        public async Task<IServerConnection> Connect(ConnectionSettings settings, CancellationToken cancellation)
        {
            ConnectionSettings resolved = await Resolve(settings, cancellation);
            (ClientWebSocket socket, IMessageChannel channel, string? version, GuestIdentity? guest) = await Open(resolved, cancellation);
            return new ServerConnection(socket, channel, version, async token => await Open(await Resolve(settings, token), token), log, $"{resolved.Host}:{resolved.Port}", environment, guest);
        }

        private async Task<ConnectionSettings> Resolve(ConnectionSettings settings, CancellationToken cancellation)
        {
            if (!settings.Local)
            {
                return settings;
            }

            LocalHandover handover = await (locals ?? throw new IOException("This app cannot connect to a server on this machine without asking for the key.")).Open(settings.Port, cancellation);
            return settings with { Host = handover.Host, Port = handover.Port, AccessKey = handover.Key, Fingerprint = handover.Fingerprint };
        }

        private async Task<(ClientWebSocket socket, IMessageChannel channel, string? version, GuestIdentity? guest)> Open(ConnectionSettings settings, CancellationToken cancellation)
        {
            ClientWebSocket socket = new();
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(20);
            string server = $"{settings.Host}:{settings.Port}";
            string stage = "connecting";

            try
            {
                using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                limit.CancelAfter(timeout);
                string fingerprint = string.Empty;
                socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    if (certificate is null)
                    {
                        return false;
                    }

                    fingerprint = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
                    return settings.Fingerprint is null || string.Equals(fingerprint, settings.Fingerprint, StringComparison.OrdinalIgnoreCase);
                };

                Uri address;

                try
                {
                    address = new UriBuilder("wss", settings.Host, settings.Port).Uri;
                }
                catch (UriFormatException exception)
                {
                    throw new IOException($"'{settings.Host}' is not a host name or address; leave out wss:// and the port.", exception);
                }

                log.Write($"Connecting to {address}");

                try
                {
                    await socket.ConnectAsync(address, limit.Token);
                }
                catch (WebSocketException exception)
                {
                    throw new IOException($"Could not connect to {server}: {exception.InnerException?.Message ?? exception.Message}", exception);
                }

                log.Write($"WebSocket and TLS established with {server} (certificate SHA-256 {fingerprint})");
                stage = "the key handshake";
                IMessageChannel channel = channels.Create(new WebSocketLineStream(socket));
                await channel.Send(new HandshakeRequest { AccessKey = settings.GuestKey is null ? settings.AccessKey : string.Empty, GuestKey = settings.GuestKey }, limit.Token);
                HandshakeResponse? reply = await channel.Receive<HandshakeResponse>(limit.Token);

                if (reply is null)
                {
                    throw new IOException("The server closed the connection.");
                }

                if (!reply.Accepted)
                {
                    throw new UnauthorizedAccessException(settings.GuestKey is null ? "The server rejected the access key." : "The server rejected the guest key.");
                }

                log.Write($"Connected to {server}");
                return (socket, channel, reply.Version, reply.Guest);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                log.Write($"Connection to {server} failed during {stage}: timed out after {timeout.TotalSeconds:0} seconds");
                socket.Dispose();
                throw new IOException("Timed out waiting for the server.");
            }
            catch (Exception exception)
            {
                log.Write($"Connection to {server} failed during {stage}: {exception.GetType().Name}: {exception.Message}");
                socket.Dispose();
                throw;
            }
        }
    }
}

/// <inheritdoc />
internal sealed class ServerConnection : IServerConnection
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ServerConnection" /> class and starts reading responses.
    /// </summary>
    /// <param name="socket">The connected WebSocket.</param>
    /// <param name="channel">The authenticated message channel over the WebSocket.</param>
    /// <param name="version">The version the server reported, if it did.</param>
    /// <param name="reopen">Opens a new authenticated connection to the same server, used when the connection is lost.</param>
    /// <param name="log">Receives a line when the connection is lost.</param>
    /// <param name="server">The host and port, for the log.</param>
    /// <param name="environment">Reads an environment variable of this machine, or <see langword="null" /> to read the process's own.</param>
    /// <param name="guest">Who the server took the connection for when it was made with a guest key, or <see langword="null" /> for the owner.</param>
    public ServerConnection(ClientWebSocket socket, IMessageChannel channel, string? version, Func<CancellationToken, Task<(ClientWebSocket socket, IMessageChannel channel, string? version, GuestIdentity? guest)>> reopen, ILog log, string server, Func<string, string?>? environment = null, GuestIdentity? guest = null)
    {
        this.environment = environment ?? Environment.GetEnvironmentVariable;
        this.log = log;
        this.server = server;
        this.socket = socket;
        this.channel = channel;
        ServerVersion = version;
        Guest = guest;
        this.reopen = reopen;
        reading = Read(channel);
    }

    private readonly ILog log;

    private readonly Func<string, string?> environment;

    private readonly string server;

    private readonly Func<CancellationToken, Task<(ClientWebSocket socket, IMessageChannel channel, string? version, GuestIdentity? guest)>> reopen;

    private readonly SynchronizationContext? context = SynchronizationContext.Current;

    private readonly ConcurrentDictionary<int, TaskCompletionSource<RemoteResponse>> pending = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly CancellationTokenSource stopping = new();

    private readonly SemaphoreSlim reopening = new(1, 1);

    private ClientWebSocket socket;

    private IMessageChannel channel;

    private Task reading;

    private RemoteRequest? watching;

    private int nextId;

    private volatile bool lost;

    /// <inheritdoc />
    public event Action<RemoteEvent>? EventReceived;

    /// <inheritdoc />
    public event Action? Lost;

    /// <inheritdoc />
    public event Action? Reconnected;

    /// <inheritdoc />
    public string? ServerVersion { get; private set; }

    /// <inheritdoc />
    public GuestIdentity? Guest { get; private set; }

    /// <inheritdoc />
    public string? Address => server;

    /// <inheritdoc />
    public async Task Reconnect(CancellationToken cancellation)
    {
        if (stopping.IsCancellationRequested)
        {
            return;
        }

        socket.Abort();
        await reading;
        await Reopen(cancellation);
    }

    /// <inheritdoc />
    public async Task UpdateServer(CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.UpdateServer }, cancellation);

    /// <inheritdoc />
    public async Task<WorkspaceCatalog> ListWorkspaces(CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ListWorkspaces }, cancellation)).Catalog ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> CreateWorkspace(string folder, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CreateWorkspace, Path = folder, Service = service, ApiKey = apiKey, GroupId = groupId }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> MoveWorkspaceToFolder(Guid id, string folder, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.MoveWorkspaceToFolder, WorkspaceId = id, Path = folder }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> CreateSideSession(Guid id, string name, SideSessionStart start, string? firstTask, bool bringIn, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CreateSideSession, WorkspaceId = id, Name = name, Start = start, Text = firstTask, BringIn = bringIn }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> RenameSideSession(Guid id, string name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.RenameSideSession, WorkspaceId = id, Name = name }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetTracking(Guid id, TrackingMode tracking, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SetTracking, WorkspaceId = id, Tracking = tracking }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> StartChange(Guid id, string request, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.StartChange, WorkspaceId = id, Text = request }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> SetChangeComplete(Guid id, bool complete, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SetChangeComplete, WorkspaceId = id, Enabled = complete }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task MergeChange(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.MergeChange, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task DeleteSideSession(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.DeleteSideSession, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task IntegrateSideSession(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.IntegrateSideSession, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task CancelIntegration(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.CancelIntegration, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task SetIntegrateWhenFinished(Guid id, bool enabled, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.SetIntegrateWhenFinished, WorkspaceId = id, Enabled = enabled }, cancellation);

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitChange>> GetSessionChanges(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetSessionChanges, WorkspaceId = id }, cancellation)).GitChanges?.Changes ?? throw Malformed();

    /// <inheritdoc />
    public async Task<GitDiff> GetSessionDiff(Guid id, string path, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetSessionDiff, WorkspaceId = id, Path = path }, cancellation)).GitDiff ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> RenameWorkspace(Guid id, string name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.RenameWorkspace, WorkspaceId = id, Name = name }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> MoveWorkspace(Guid id, Guid? groupId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.MoveWorkspace, WorkspaceId = id, GroupId = groupId }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceGroup> CreateGroup(string name, Guid? parentId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CreateGroup, Name = name, ParentId = parentId }, cancellation)).Group ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceGroup> MoveGroup(Guid id, Guid? parentId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.MoveGroup, GroupId = id, ParentId = parentId }, cancellation)).Group ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceGroup> RenameGroup(Guid id, string name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.RenameGroup, GroupId = id, Name = name }, cancellation)).Group ?? throw Malformed();

    /// <inheritdoc />
    public async Task DeleteGroup(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.DeleteGroup, GroupId = id }, cancellation);

    /// <inheritdoc />
    public async Task ShiftGroup(Guid id, int offset, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.ShiftGroup, GroupId = id, Offset = offset }, cancellation);

    /// <inheritdoc />
    public async Task DeleteWorkspace(Guid id, bool deleteFolder, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.DeleteWorkspace, WorkspaceId = id, DeleteFolder = deleteFolder }, cancellation);

    /// <inheritdoc />
    public async Task<FolderListing> ListFolders(string? path, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ListFolders, Path = path }, cancellation)).Listing ?? throw Malformed();

    /// <inheritdoc />
    public async Task<FolderListing> CreateFolder(string parent, string name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CreateFolder, Path = parent, Name = name }, cancellation)).Listing ?? throw Malformed();

    /// <inheritdoc />
    public async Task<ChatHistory> GetHistory(Guid id, string? before, int? limit, int? characters, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetHistory, WorkspaceId = id, Before = before, Limit = limit, Characters = characters }, cancellation)).History ?? throw Malformed();

    /// <inheritdoc />
    public async Task Prompt(Guid id, string text, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.Prompt, WorkspaceId = id, Text = text }, cancellation);

    /// <inheritdoc />
    public async Task PromptOverLimit(Guid id, string text, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.Prompt, WorkspaceId = id, Text = text, IgnoreLimit = true }, cancellation);

    /// <inheritdoc />
    public async Task PromptWithCommit(Guid id, string text, bool ignoreLimit, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.Prompt, WorkspaceId = id, Text = text, IgnoreLimit = ignoreLimit ? true : null, AutoCommit = true }, cancellation);

    /// <inheritdoc />
    public async Task<string> RenderDiagram(string source, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.RenderDiagram, Text = source }, cancellation)).Diagram ?? throw new IOException("The server sent no diagram.");

    /// <inheritdoc />
    public async Task CancelLimitPause(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.CancelLimitPause, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task ContinueLimitPause(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.ContinueLimitPause, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> GetSwarm(CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.GetSwarm }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> SetSwarm(SwarmServer settings, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.SetSwarm, SwarmServer = settings }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> SetSwarmPeer(SwarmPeer peer, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.SetSwarmPeer, SwarmPeer = peer }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> RevokeSwarmPeer(string peerId, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.RevokeSwarmPeer, PeerId = peerId }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> CreatePairingCode(CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.CreatePairingCode }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> PairWithCode(string address, string code, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.PairWithCode, Address = address, Code = code }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> WriteDriveInvitation(CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.WriteDriveInvitation }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> ConfirmDrivePairing(string peerId, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.ConfirmDrivePairing, PeerId = peerId }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> SyncDrive(CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.SyncDrive }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> DelegateTask(Guid id, SwarmTaskRequest task, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.DelegateTask, WorkspaceId = id, Task = task }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> CancelSwarmTask(Guid taskId, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.CancelSwarmTask, TaskId = taskId }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> RetrySwarmTask(Guid taskId, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.RetrySwarmTask, TaskId = taskId }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> BringInSwarmTask(Guid taskId, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.BringInSwarmTask, TaskId = taskId }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmStatus> SetSwarmTaskBringIn(Guid taskId, bool enabled, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.SetSwarmTaskBringIn, TaskId = taskId, Enabled = enabled }, cancellation);

    /// <inheritdoc />
    public async Task<WorkspaceInfo> ContinueSwarmTask(Guid taskId, string? name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ContinueSwarmTask, TaskId = taskId, Name = name }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<SwarmStatus> DiscardSwarmTask(Guid taskId, CancellationToken cancellation) => await Swarm(new() { Id = 0, Command = RemoteCommand.DiscardSwarmTask, TaskId = taskId }, cancellation);

    /// <inheritdoc />
    public async Task<SwarmTaskDetail> GetSwarmTask(Guid taskId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetSwarmTask, TaskId = taskId }, cancellation)).SwarmTask ?? throw Malformed();

    /// <inheritdoc />
    public async Task<QueueStatus?> GetQueuedWork(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetQueuedWork, WorkspaceId = id }, cancellation)).Queue;

    /// <inheritdoc />
    public async Task<QueueStatus?> CancelQueuedWork(Guid id, bool keep, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CancelQueuedWork, WorkspaceId = id, Keep = keep }, cancellation)).Queue;

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> TranscribeSavedInput(Guid id, ReadOnlyMemory<byte> audio, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.TranscribeSavedInput, WorkspaceId = id, Data = Convert.ToBase64String(audio.Span) }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> DiscardSavedInput(Guid id, Guid inputId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.DiscardSavedInput, WorkspaceId = id, InputId = inputId }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task<string> UploadAttachment(Guid id, string name, ReadOnlyMemory<byte> data, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.UploadAttachment, WorkspaceId = id, Name = name, Data = Convert.ToBase64String(data.Span) }, cancellation)).AttachmentPath ?? throw Malformed();

    /// <inheritdoc />
    public async Task WatchWorkspace(Guid id, CancellationToken cancellation)
    {
        RemoteRequest request = new() { Id = 0, Command = RemoteCommand.WatchWorkspace, WorkspaceId = id };
        await Send(request, cancellation);
        watching = request;
    }

    /// <inheritdoc />
    public async Task<WorkspaceFiles> ListFiles(Guid id, string path, bool showHidden, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ListFiles, WorkspaceId = id, Path = path, ShowHidden = showHidden ? true : null }, cancellation)).Files ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<FileSearchResult>> SearchFiles(Guid id, string text, bool content, bool showHidden, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SearchFiles, WorkspaceId = id, Text = text, SearchContent = content ? true : null, ShowHidden = showHidden ? true : null }, cancellation)).SearchResults ?? throw Malformed();

    /// <inheritdoc />
    public async Task<FileContent> ReadFile(Guid id, string path, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ReadFile, WorkspaceId = id, Path = path }, cancellation)).Content ?? throw Malformed();

    /// <inheritdoc />
    public async Task<FileContent> ReadFileAgain(Guid id, string path, string knownVersion, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ReadFile, WorkspaceId = id, Path = path, KnownVersion = knownVersion }, cancellation)).Content ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> CloneWorkspace(string url, string parent, string? name, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CloneWorkspace, Url = url, Path = parent, Name = name, Service = service, ApiKey = apiKey, GroupId = groupId }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<GitStatus> GetGitStatus(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetGitStatus, WorkspaceId = id }, cancellation)).Git ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitChange>> GetGitChanges(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetGitChanges, WorkspaceId = id }, cancellation)).GitChanges?.Changes ?? throw Malformed();

    /// <inheritdoc />
    public async Task<GitHistory> GetGitHistory(Guid id, int skip, int? limit, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetGitHistory, WorkspaceId = id, Skip = skip, Limit = limit }, cancellation)).GitHistory ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitChange>> GetGitCommitChanges(Guid id, string commit, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetGitCommitChanges, WorkspaceId = id, Commit = commit }, cancellation)).GitChanges?.Changes ?? throw Malformed();

    /// <inheritdoc />
    public async Task<GitDiff> GetGitDiff(Guid id, string path, string? commit, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetGitDiff, WorkspaceId = id, Path = path, Commit = commit }, cancellation)).GitDiff ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedPrompt>> GetSavedPrompts(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetSavedPrompts, WorkspaceId = id }, cancellation)).SavedPrompts ?? throw Malformed();

    /// <inheritdoc />
    public async Task GitCommit(Guid id, string message, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitCommit, WorkspaceId = id, Text = message }, cancellation);

    /// <inheritdoc />
    public async Task GitAutoCommit(Guid id, string message, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitCommit, WorkspaceId = id, Text = message, AutoCommit = true }, cancellation);

    /// <inheritdoc />
    public async Task<string> GenerateCommitMessage(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GenerateCommitMessage, WorkspaceId = id }, cancellation)).CommitMessage ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> GetSavedInputs(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetSavedInputs, WorkspaceId = id }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<ErrorEntry>> GetErrors(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetErrors, WorkspaceId = id }, cancellation)).Errors ?? throw Malformed();

    /// <inheritdoc />
    public async Task SetShowWork(Guid id, bool show, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.SetShowWork, WorkspaceId = id, ShowWork = show }, cancellation);

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> SaveInput(Guid id, string text, bool autoCommit, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SaveInput, WorkspaceId = id, Text = text, AutoCommit = autoCommit }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> SetSavedInputAutoCommit(Guid id, Guid inputId, bool autoCommit, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SetSavedInputAutoCommit, WorkspaceId = id, InputId = inputId, Enabled = autoCommit }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> MoveQueuedInput(Guid id, Guid inputId, int offset, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.MoveQueuedInput, WorkspaceId = id, InputId = inputId, Offset = offset }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> EditQueuedInput(Guid id, Guid inputId, string text, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.EditQueuedInput, WorkspaceId = id, InputId = inputId, Text = text }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task<SavedInput> TakeSavedInput(Guid id, Guid inputId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.TakeSavedInput, WorkspaceId = id, InputId = inputId }, cancellation)).SavedInput ?? throw Malformed();

    /// <inheritdoc />
    public async Task GitReset(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitReset, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task GitCreateBranch(Guid id, string name, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitCreateBranch, WorkspaceId = id, Name = name }, cancellation);

    /// <inheritdoc />
    public async Task GitCreateTag(Guid id, string name, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitCreateTag, WorkspaceId = id, Name = name }, cancellation);

    /// <inheritdoc />
    public async Task GitSetRemote(Guid id, string url, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitSetRemote, WorkspaceId = id, Url = url }, cancellation);

    /// <inheritdoc />
    public async Task GitCheckout(Guid id, string name, bool force, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitCheckout, WorkspaceId = id, Name = name, Force = force ? true : null }, cancellation);

    /// <inheritdoc />
    public async Task GitDeleteBranch(Guid id, string name, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitDeleteBranch, WorkspaceId = id, Name = name }, cancellation);

    /// <inheritdoc />
    public async Task GitDeleteTag(Guid id, string name, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitDeleteTag, WorkspaceId = id, Name = name }, cancellation);

    /// <inheritdoc />
    public async Task<GitBranchState> GetGitBranchState(Guid id, string branch, string baseBranch, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetGitBranchState, WorkspaceId = id, Name = branch, Base = baseBranch }, cancellation)).GitBranch ?? throw Malformed();

    /// <inheritdoc />
    public async Task GitSquash(Guid id, string branch, string baseBranch, string message, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitSquash, WorkspaceId = id, Name = branch, Base = baseBranch, Text = message }, cancellation);

    /// <inheritdoc />
    public async Task GitRebase(Guid id, string branch, string onto, string? squashMessage, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitRebase, WorkspaceId = id, Name = branch, Base = onto, Text = squashMessage }, cancellation);

    /// <inheritdoc />
    public async Task GitMerge(Guid id, string source, string target, string? squashMessage, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitMerge, WorkspaceId = id, Name = source, Base = target, Text = squashMessage }, cancellation);

    /// <inheritdoc />
    public async Task GitFetch(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitFetch, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task MarkOpened(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.MarkOpened, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task GitSync(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitSync, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task GitSetIdentity(Guid id, string name, string email, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitSetIdentity, WorkspaceId = id, Name = name, Email = email }, cancellation);

    /// <inheritdoc />
    public async Task GitCancel(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.GitCancel, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task StopWorkspace(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.StopWorkspace, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task<WorkspaceState> GetWorkspaceState(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetWorkspaceState, WorkspaceId = id }, cancellation)).State ?? throw Malformed();

    /// <inheritdoc />
    public async Task<UsageStatus> GetUsage(AiService service, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetUsage, Service = service }, cancellation)).Usage ?? throw Malformed();

    /// <inheritdoc />
    public async Task<ResourceReport> GetResources(CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetResources }, cancellation)).Resources ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> QueueInput(Guid id, string text, bool autoCommit, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.QueueInput, WorkspaceId = id, Text = text, AutoCommit = autoCommit }, cancellation)).SavedInputs ?? throw Malformed();

    /// <inheritdoc />
    public async Task PauseWorkspace(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.PauseWorkspace, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task ResumeAutomation(Guid id, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.ResumeAutomation, WorkspaceId = id }, cancellation);

    /// <inheritdoc />
    public async Task<Agenda> GetAgenda(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetAgenda, WorkspaceId = id }, cancellation)).Agenda ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<GuestKeyInfo>> ListGuestKeys(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ListGuestKeys, WorkspaceId = id }, cancellation)).GuestKeys ?? throw Malformed();

    /// <inheritdoc />
    public async Task<(string Secret, IReadOnlyList<GuestKeyInfo> Keys)> CreateGuestKey(Guid id, string name, string email, DateTimeOffset? expiresAt, int? maxUses, bool confirmed, CancellationToken cancellation)
    {
        RemoteResponse response = await Send(new() { Id = 0, Command = RemoteCommand.CreateGuestKey, WorkspaceId = id, Name = name, Email = email, ExpiresAt = expiresAt, Limit = maxUses, Force = confirmed }, cancellation);
        return (response.GuestKey ?? throw Malformed(), response.GuestKeys ?? throw Malformed());
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GuestKeyInfo>> UpdateGuestKey(Guid id, Guid keyId, string name, string email, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.UpdateGuestKey, WorkspaceId = id, KeyId = keyId, Name = name, Email = email }, cancellation)).GuestKeys ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<GuestKeyInfo>> SetGuestKeyMerge(Guid id, Guid keyId, bool canMerge, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SetGuestKeyMerge, WorkspaceId = id, KeyId = keyId, Enabled = canMerge }, cancellation)).GuestKeys ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<GuestKeyInfo>> RevokeGuestKey(Guid id, Guid keyId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.RevokeGuestKey, WorkspaceId = id, KeyId = keyId }, cancellation)).GuestKeys ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IsolationStatus> GetIsolation(Guid? id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetIsolation, WorkspaceId = id }, cancellation)).Isolation ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> MakeIsolated(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.MakeIsolated, WorkspaceId = id }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> CreateIsolatedWorkspace(string folder, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CreateWorkspace, Path = folder, Service = service, ApiKey = apiKey, GroupId = groupId, Isolated = true }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceInfo> CloneIsolatedWorkspace(string url, string parent, string? name, AiService? service, string? apiKey, Guid? groupId, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CloneWorkspace, Url = url, Path = parent, Name = name, Service = service, ApiKey = apiKey, GroupId = groupId, Isolated = true }, cancellation)).Workspace ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IsolationStatus> CreateSnapshot(Guid id, string name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.CreateSnapshot, WorkspaceId = id, Name = name }, cancellation)).Isolation ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IsolationStatus> ResetToSnapshot(Guid id, string name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ResetToSnapshot, WorkspaceId = id, Name = name }, cancellation)).Isolation ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IsolationStatus> DeleteSnapshot(Guid id, string name, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.DeleteSnapshot, WorkspaceId = id, Name = name }, cancellation)).Isolation ?? throw Malformed();

    /// <inheritdoc />
    public async Task SetGitCredential(Guid id, string host, string user, string secret, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.SetGitCredential, WorkspaceId = id, Url = host, Name = user, Text = secret }, cancellation);

    /// <inheritdoc />
    public async Task<IsolationSetup> GetIsolationSetup(CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetIsolationSetup }, cancellation)).IsolationSetup ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IsolationSetup> ConfigureIsolation(CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ConfigureIsolation }, cancellation)).IsolationSetup ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IsolationSetup> GetIsolationInstructions(CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetIsolationInstructions }, cancellation)).IsolationSetup ?? throw Malformed();

    /// <inheritdoc />
    public async Task<ActivityPage> GetActivity(Guid id, string? before, int limit, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetActivity, WorkspaceId = id, Before = before, Limit = limit }, cancellation)).Activity ?? throw Malformed();

    /// <inheritdoc />
    public async Task SetBringInCommit(Guid id, Guid inputId, bool enabled, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.SetBringInCommit, WorkspaceId = id, InputId = inputId, Enabled = enabled }, cancellation);

    /// <inheritdoc />
    public async Task SetAutoCommit(Guid id, bool enabled, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.SetAutoCommit, WorkspaceId = id, Enabled = enabled }, cancellation);

    /// <inheritdoc />
    public async Task StartLoop(Guid id, LoopSettings loop, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.StartLoop, WorkspaceId = id, Loop = loop }, cancellation);

    /// <inheritdoc />
    public async Task UpdateLoop(Guid id, LoopSettings loop, DateTimeOffset startedAt, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.UpdateLoop, WorkspaceId = id, Loop = loop, LoopStartedAt = startedAt }, cancellation);

    /// <inheritdoc />
    public async Task CancelLoop(Guid id, DateTimeOffset? startedAt, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.CancelLoop, WorkspaceId = id, LoopStartedAt = startedAt }, cancellation);

    /// <inheritdoc />
    public async Task<LoopInfo?> GetLoop(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetLoop, WorkspaceId = id }, cancellation)).Loop;

    /// <inheritdoc />
    public async Task<WorkspaceSettings> GetWorkspaceSettings(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetWorkspaceSettings, WorkspaceId = id }, cancellation)).Settings ?? throw Malformed();

    /// <inheritdoc />
    public async Task<WorkspaceSettings> SetWorkspaceSettings(Guid id, WorkspaceSettings settings, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SetWorkspaceSettings, WorkspaceId = id, Settings = settings }, cancellation)).Settings ?? throw Malformed();

    /// <inheritdoc />
    public async Task<AiEnvironment> GetAiEnvironment(CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetAiEnvironment }, cancellation)).AiEnvironment ?? throw Malformed();

    /// <inheritdoc />
    public async Task<AiEnvironment> SetAiEnvironment(AiEnvironment environment, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.SetAiEnvironment, AiEnvironment = environment }, cancellation)).AiEnvironment ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListLocalModels(string? server, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ListLocalModels, Url = server }, cancellation)).Names ?? throw Malformed();

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListImageModels(string? server, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.ListImageModels, Url = server }, cancellation)).Names ?? throw Malformed();

    /// <inheritdoc />
    public async Task<ScriptRuns> GetScripts(Guid id, CancellationToken cancellation) => (await Send(new() { Id = 0, Command = RemoteCommand.GetScripts, WorkspaceId = id }, cancellation)).Scripts ?? throw Malformed();

    /// <inheritdoc />
    public async Task RunScript(Guid id, string path, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.RunScript, WorkspaceId = id, Path = path, Environment = Display() }, cancellation);

    /// <inheritdoc />
    public async Task StopScript(Guid id, string path, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.StopScript, WorkspaceId = id, Path = path }, cancellation);

    /// <inheritdoc />
    public async Task SendScriptInput(Guid id, string path, string text, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.SendScriptInput, WorkspaceId = id, Path = path, Text = text }, cancellation);

    /// <inheritdoc />
    public async Task RemoveScript(Guid id, string path, CancellationToken cancellation) => await Send(new() { Id = 0, Command = RemoteCommand.RemoveScript, WorkspaceId = id, Path = path }, cancellation);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        socket.Dispose();
        await reading;
    }

    private Dictionary<string, string>? Display()
    {
        Dictionary<string, string> display = [];

        foreach (string name in (string[])["DISPLAY", "WAYLAND_DISPLAY", "XAUTHORITY", "XDG_SESSION_TYPE"])
        {
            if (environment(name) is { Length: > 0 } value)
            {
                display[name] = value;
            }
        }

        return display.Count == 0 ? null : display;
    }

    private async Task<SwarmStatus> Swarm(RemoteRequest request, CancellationToken cancellation) => (await Send(request, cancellation)).Swarm ?? throw Malformed();

    private InvalidDataException Malformed() => new("The server sent an incomplete response.");

    private async Task<RemoteResponse> Send(RemoteRequest request, CancellationToken cancellation)
    {
        if (lost && !stopping.IsCancellationRequested)
        {
            await Reopen(cancellation);
        }

        return await Transmit(request, cancellation);
    }

    private async Task Reopen(CancellationToken cancellation)
    {
        await reopening.WaitAsync(cancellation);

        try
        {
            if (!lost || stopping.IsCancellationRequested)
            {
                return;
            }

            await reading;
            log.Write($"Reconnecting to {server}");
            (ClientWebSocket opened, IMessageChannel openedChannel, string? openedVersion, GuestIdentity? openedGuest) = await reopen(cancellation);
            socket.Dispose();
            socket = opened;
            channel = openedChannel;
            ServerVersion = openedVersion;
            Guest = openedGuest;
            lost = false;
            reading = Read(openedChannel);
            Post(Reconnected);

            if (watching is { } request)
            {
                try
                {
                    await Transmit(request, cancellation);
                }
                catch (RemoteException)
                {
                }
            }
        }
        finally
        {
            reopening.Release();
        }
    }

    private async Task<RemoteResponse> Transmit(RemoteRequest request, CancellationToken cancellation)
    {
        TaskCompletionSource<RemoteResponse> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RemoteRequest numbered = request with { Id = Interlocked.Increment(ref nextId) };
        pending[numbered.Id] = completion;

        if (lost)
        {
            pending.TryRemove(numbered.Id, out _);
            throw new IOException("The connection to the server was lost.");
        }

        await using (cancellation.Register(() => completion.TrySetCanceled(cancellation)))
        {
            try
            {
                await writing.WaitAsync(cancellation);

                try
                {
                    await channel.Send(numbered, cancellation);
                }
                finally
                {
                    writing.Release();
                }

                RemoteResponse response = await completion.Task;
                return response.Error is { } error ? throw new RemoteException(error, response.OverLimit) : response;
            }
            finally
            {
                pending.TryRemove(numbered.Id, out _);
            }
        }
    }

    private void Post(Action? handler)
    {
        if (context is null)
        {
            handler?.Invoke();
        }
        else
        {
            context.Post(_ => handler?.Invoke(), null);
        }
    }

    private async Task Recover()
    {
        for (int attempt = 0; lost && !stopping.IsCancellationRequested; attempt++)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(1 << Math.Min(attempt, 4), 15)), stopping.Token);
                await Reopen(stopping.Token);
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or SocketException or InvalidDataException or WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }
    }

    private void Raise(RemoteEvent remoteEvent)
    {
        if (context is null)
        {
            EventReceived?.Invoke(remoteEvent);
        }
        else
        {
            context.Post(_ => EventReceived?.Invoke(remoteEvent), null);
        }
    }

    private async Task Read(IMessageChannel source)
    {
        try
        {
            while (await source.Receive<RemoteResponse>(stopping.Token) is { } response)
            {
                if (response.Event is { } remoteEvent)
                {
                    Raise(remoteEvent);
                }
                else if (pending.TryRemove(response.Id, out TaskCompletionSource<RemoteResponse>? completion))
                {
                    completion.TrySetResult(response);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException or SocketException)
        {
        }
        finally
        {
            lost = true;
            log.Write(stopping.IsCancellationRequested ? $"Disconnected from {server}" : $"Connection to {server} was lost");

            if (!stopping.IsCancellationRequested)
            {
                Post(Lost);
                _ = Recover();
            }

            foreach (TaskCompletionSource<RemoteResponse> completion in pending.Values)
            {
                completion.TrySetException(new IOException("The connection to the server was lost."));
            }
        }
    }
}
