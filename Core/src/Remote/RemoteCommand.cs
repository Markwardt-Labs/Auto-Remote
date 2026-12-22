namespace Markwardt.AutoRemote;

/// <summary>
/// The operations a client can request once connected.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RemoteCommand
{
    /// <summary>
    /// Lists every workspace and group; answered in <see cref="RemoteResponse.Catalog" />.
    /// </summary>
    ListWorkspaces,

    /// <summary>
    /// Creates a workspace in the existing folder <see cref="RemoteRequest.Path" /> with the provider <see cref="RemoteRequest.Service" /> and, optionally, its own <see cref="RemoteRequest.ApiKey" />; the provider is permanent. The workspace is filed in the group <see cref="RemoteRequest.GroupId" /> when that is given, and otherwise at the top level. Answered in <see cref="RemoteResponse.Workspace" />.
    /// </summary>
    CreateWorkspace,

    /// <summary>
    /// Renames the folder of <see cref="RemoteRequest.WorkspaceId" /> to <see cref="RemoteRequest.Name" />, which renames the workspace; answered in <see cref="RemoteResponse.Workspace" />.
    /// </summary>
    RenameWorkspace,

    /// <summary>
    /// Moves <see cref="RemoteRequest.WorkspaceId" /> to the existing folder <see cref="RemoteRequest.Path" />: the AI session is told that the workspace is there now, and no file is moved; answered in <see cref="RemoteResponse.Workspace" />.
    /// </summary>
    MoveWorkspaceToFolder,

    /// <summary>
    /// Reads how the AI of <see cref="RemoteRequest.WorkspaceId" /> is run, which its session stores; answered in <see cref="RemoteResponse.Settings" />. The session is made when the workspace has none yet.
    /// </summary>
    GetWorkspaceSettings,

    /// <summary>
    /// Sets <see cref="RemoteRequest.Settings" /> on the AI session of <see cref="RemoteRequest.WorkspaceId" />, from its next prompt on, and answers with the settings as they now are in <see cref="RemoteResponse.Settings" />. The provider cannot be changed.
    /// </summary>
    SetWorkspaceSettings,

    /// <summary>
    /// Reads the environment the AI providers run in, without any API key; answered in <see cref="RemoteResponse.AiEnvironment" />.
    /// </summary>
    GetAiEnvironment,

    /// <summary>
    /// Replaces the environment the AI providers run in with <see cref="RemoteRequest.AiEnvironment" />, which the server keeps; answered with the environment as it now is in <see cref="RemoteResponse.AiEnvironment" />. An API key left out stays as it is.
    /// </summary>
    SetAiEnvironment,

    /// <summary>
    /// Asks the model server at <see cref="RemoteRequest.Url" /> (the one of the environment when omitted) which models it offers; answered in <see cref="RemoteResponse.Names" />.
    /// </summary>
    ListLocalModels,

    /// <summary>
    /// Asks the Stable Diffusion server at <see cref="RemoteRequest.Url" /> (the one of the environment when omitted) which checkpoints it offers; answered in <see cref="RemoteResponse.Names" />.
    /// </summary>
    ListImageModels,

    /// <summary>
    /// Moves <see cref="RemoteRequest.WorkspaceId" /> into the group <see cref="RemoteRequest.GroupId" />, or out of any group when that is omitted; answered in <see cref="RemoteResponse.Workspace" />.
    /// </summary>
    MoveWorkspace,

    /// <summary>
    /// Creates a group named <see cref="RemoteRequest.Name" /> inside <see cref="RemoteRequest.ParentId" />; answered in <see cref="RemoteResponse.Group" />.
    /// </summary>
    CreateGroup,

    /// <summary>
    /// Moves the group <see cref="RemoteRequest.GroupId" /> into <see cref="RemoteRequest.ParentId" />, or to the top level when that is omitted; answered in <see cref="RemoteResponse.Group" />.
    /// </summary>
    MoveGroup,

    /// <summary>
    /// Renames <see cref="RemoteRequest.GroupId" /> to <see cref="RemoteRequest.Name" />; answered in <see cref="RemoteResponse.Group" />.
    /// </summary>
    RenameGroup,

    /// <summary>
    /// Deletes <see cref="RemoteRequest.GroupId" />; the workspaces and groups in it are kept and move into its parent.
    /// </summary>
    DeleteGroup,

    /// <summary>
    /// Moves <see cref="RemoteRequest.GroupId" /> up or down among the groups with the same parent by <see cref="RemoteRequest.Offset" /> places.
    /// </summary>
    ShiftGroup,

    /// <summary>
    /// Stops the work running in <see cref="RemoteRequest.WorkspaceId" /> at once, keeping what it did, and returns the workspace to ready; refused when nothing runs or the workspace is already stopping or canceling; it works for the AI and for a git action, which it undoes. Scripts are not affected.
    /// </summary>
    StopWorkspace,

    /// <summary>
    /// Stops the work running in <see cref="RemoteRequest.WorkspaceId" /> and reverts what it did, returning the workspace to ready once reverted; refused unless the AI is working, and when its work cannot be reverted because the workspace is not a git repository. Git actions are stopped, not cancelled, and scripts are not affected.
    /// </summary>
    CancelWorkspace,

    /// <summary>
    /// Reads the <see cref="WorkspaceState" /> of <see cref="RemoteRequest.WorkspaceId" />; answered in <see cref="RemoteResponse.State" />.
    /// </summary>
    GetWorkspaceState,

    /// <summary>
    /// Deletes <see cref="RemoteRequest.WorkspaceId" /> with its side sessions, and its folder too when <see cref="RemoteRequest.DeleteFolder" /> is set.
    /// </summary>
    DeleteWorkspace,

    /// <summary>
    /// Lists the sub-folders of <see cref="RemoteRequest.Path" /> (the server's default folder when omitted); answered in <see cref="RemoteResponse.Listing" />.
    /// </summary>
    ListFolders,

    /// <summary>
    /// Creates the folder <see cref="RemoteRequest.Name" /> inside <see cref="RemoteRequest.Path" />; answers with the new folder's listing in <see cref="RemoteResponse.Listing" />.
    /// </summary>
    CreateFolder,

    /// <summary>
    /// Reads a chunk of the conversation of <see cref="RemoteRequest.WorkspaceId" />, the newest messages or the ones before the cursor <see cref="RemoteRequest.Before" />, at most <see cref="RemoteRequest.Limit" />, and whether the AI is working; answered in <see cref="RemoteResponse.History" />. The conversation is the server's own record of the chat: the user's prompts, the AI's messages and, while the workspace shows it, the AI's work.
    /// </summary>
    GetHistory,

    /// <summary>
    /// Reads the usage limits of <see cref="RemoteRequest.Service" />, as the server last read them (at most a minute old); answered in <see cref="RemoteResponse.Usage" />, with no windows when the service reports none.
    /// </summary>
    GetUsage,

    /// <summary>
    /// Starts a loop of the AI in <see cref="RemoteRequest.WorkspaceId" /> with <see cref="RemoteRequest.Loop" />: the prompt is sent over and over on the interval until the loop's condition ends it or it is cancelled. The first run starts at once, or when the AI and the workspace are free. Refused unless the workspace is Ready or Working or its changes are being committed after work, and while a loop already runs there. The runs and the loop's state arrive as <see cref="RemoteEvent" /> pushes (<see cref="RemoteEventKind.LoopChanged" />).
    /// </summary>
    StartLoop,

    /// <summary>
    /// Cancels the loop of <see cref="RemoteRequest.WorkspaceId" /> without stopping the run in progress, which finishes; does nothing when no loop runs.
    /// </summary>
    CancelLoop,

    /// <summary>
    /// Reads the loop that runs in <see cref="RemoteRequest.WorkspaceId" />; answered in <see cref="RemoteResponse.Loop" />, empty when none runs.
    /// </summary>
    GetLoop,

    /// <summary>
    /// Changes the loop that runs in <see cref="RemoteRequest.WorkspaceId" /> to the settings in <see cref="RemoteRequest.Loop" />, from its next run on, and announces it with <see cref="RemoteEventKind.LoopChanged" />.
    /// </summary>
    UpdateLoop,

    /// <summary>
    /// Sends <see cref="RemoteRequest.Text" /> to the AI in <see cref="RemoteRequest.WorkspaceId" /> and answers at once; if the AI is already working the text joins that work. The conversation and the work arrive as <see cref="RemoteEvent" /> pushes.
    /// </summary>
    Prompt,

    /// <summary>
    /// Lists the entries of <see cref="RemoteRequest.Path" /> (relative to the workspace folder, empty for the folder itself), without those a <c>.filehide</c> file hides unless <see cref="RemoteRequest.ShowHidden" /> is set; answered in <see cref="RemoteResponse.Files" />.
    /// </summary>
    ListFiles,

    /// <summary>
    /// Searches the files of <see cref="RemoteRequest.WorkspaceId" /> for <see cref="RemoteRequest.Text" />: by file name with a fuzzy match, or for lines containing it when <see cref="RemoteRequest.SearchContent" /> is set. Files a <c>.filehide</c> file hides are skipped unless <see cref="RemoteRequest.ShowHidden" /> is set; answered in <see cref="RemoteResponse.SearchResults" />.
    /// </summary>
    SearchFiles,

    /// <summary>
    /// Reads the text file <see cref="RemoteRequest.Path" /> (relative to the workspace folder); answered in <see cref="RemoteResponse.Content" />.
    /// </summary>
    ReadFile,

    /// <summary>
    /// Tells the server that this connection has <see cref="RemoteRequest.WorkspaceId" /> open, in place of the workspace it had open before: the server watches the whole folder of every workspace some connection has open, and pushes what changes in it to every connection as <see cref="RemoteEventKind.FilesChanged" /> and <see cref="RemoteEventKind.GitChanged" />, also when the change was made outside Auto Remote.
    /// </summary>
    WatchWorkspace,

    /// <summary>
    /// Clones the repository at <see cref="RemoteRequest.Url" /> into a new folder inside the existing folder <see cref="RemoteRequest.Path" /> and creates a workspace in it with the provider <see cref="RemoteRequest.Service" /> and, optionally, its own <see cref="RemoteRequest.ApiKey" />; the folder is named <see cref="RemoteRequest.Name" />, or after the repository when that is omitted. The workspace is filed in the group <see cref="RemoteRequest.GroupId" /> when that is given. Answered in <see cref="RemoteResponse.Workspace" />.
    /// </summary>
    CloneWorkspace,

    /// <summary>
    /// Reads the git state of <see cref="RemoteRequest.WorkspaceId" />; answered in <see cref="RemoteResponse.Git" />, which says the workspace is not a repository when it is not.
    /// </summary>
    GetGitStatus,

    /// <summary>
    /// Lists the paths of <see cref="RemoteRequest.WorkspaceId" /> that differ from the head commit, and the ones git ignores; answered in <see cref="RemoteResponse.GitChanges" />.
    /// </summary>
    GetGitChanges,

    /// <summary>
    /// Reads a chunk of the history of <see cref="RemoteRequest.WorkspaceId" />, newest first, skipping <see cref="RemoteRequest.Skip" /> commits and reading at most <see cref="RemoteRequest.Limit" />; answered in <see cref="RemoteResponse.GitHistory" />.
    /// </summary>
    GetGitHistory,

    /// <summary>
    /// Lists the paths the commit <see cref="RemoteRequest.Commit" /> changed; answered in <see cref="RemoteResponse.GitChanges" />.
    /// </summary>
    GetGitCommitChanges,

    /// <summary>
    /// Reads the diff of the file <see cref="RemoteRequest.Path" />, from the commit <see cref="RemoteRequest.Commit" /> against its parent or, when that is omitted, from the working tree against the head; answered in <see cref="RemoteResponse.GitDiff" />.
    /// </summary>
    GetGitDiff,

    /// <summary>
    /// Stages every change of <see cref="RemoteRequest.WorkspaceId" /> and commits it with the message <see cref="RemoteRequest.Text" />, then pushes the branch when there is a remote.
    /// </summary>
    GitCommit,

    /// <summary>
    /// Asks the AI of <see cref="RemoteRequest.WorkspaceId" /> for a short commit message describing the changes that are not committed yet, without touching the conversation; answered in <see cref="RemoteResponse.CommitMessage" />.
    /// </summary>
    GenerateCommitMessage,

    /// <summary>
    /// Discards every change of <see cref="RemoteRequest.WorkspaceId" /> that is not committed, new files included.
    /// </summary>
    GitReset,

    /// <summary>
    /// Creates the branch <see cref="RemoteRequest.Name" /> at the head of <see cref="RemoteRequest.WorkspaceId" /> and checks it out.
    /// </summary>
    GitCreateBranch,

    /// <summary>
    /// Creates the tag <see cref="RemoteRequest.Name" /> at the head of <see cref="RemoteRequest.WorkspaceId" />.
    /// </summary>
    GitCreateTag,

    /// <summary>
    /// Sets the <c>origin</c> remote of <see cref="RemoteRequest.WorkspaceId" /> to <see cref="RemoteRequest.Url" />, creating the repository first when the workspace has none.
    /// </summary>
    GitSetRemote,

    /// <summary>
    /// Checks out the branch, tag or commit <see cref="RemoteRequest.Name" />; with <see cref="RemoteRequest.Force" /> any changes that are not committed are discarded first, otherwise they make it fail.
    /// </summary>
    GitCheckout,

    /// <summary>
    /// Deletes the branch <see cref="RemoteRequest.Name" /> locally and on the remote.
    /// </summary>
    GitDeleteBranch,

    /// <summary>
    /// Deletes the tag <see cref="RemoteRequest.Name" /> locally and on the remote.
    /// </summary>
    GitDeleteTag,

    /// <summary>
    /// Compares the branch <see cref="RemoteRequest.Name" /> with <see cref="RemoteRequest.Base" />; answered in <see cref="RemoteResponse.GitBranch" />.
    /// </summary>
    GetGitBranchState,

    /// <summary>
    /// Collapses the commits of the branch <see cref="RemoteRequest.Name" /> that <see cref="RemoteRequest.Base" /> lacks into one with the message <see cref="RemoteRequest.Text" />, then force-pushes the branch.
    /// </summary>
    GitSquash,

    /// <summary>
    /// Rebases the branch <see cref="RemoteRequest.Name" /> onto <see cref="RemoteRequest.Base" />, squashing its own commits first when <see cref="RemoteRequest.Text" /> is given, and has the AI resolve conflicts; then force-pushes the branch.
    /// </summary>
    GitRebase,

    /// <summary>
    /// Brings the branch <see cref="RemoteRequest.Name" /> into <see cref="RemoteRequest.Base" /> as a fast-forward, rebasing it first when needed (squashing with <see cref="RemoteRequest.Text" /> when given), pushes the base and deletes the merged branch everywhere.
    /// </summary>
    GitMerge,

    /// <summary>
    /// Fetches the remote with pruning and moves local branches that have nothing of their own to match it.
    /// </summary>
    GitFetch,

    /// <summary>
    /// Fetches like <see cref="GitFetch" />, then fast-forwards the checked out branch onto its remote counterpart, stashing and restoring any changes that are not committed; the AI resolves conflicts. Does nothing while the AI is working or another git action runs.
    /// </summary>
    GitSync,

    /// <summary>
    /// Sets the git user name <see cref="RemoteRequest.Name" /> and email <see cref="RemoteRequest.Email" /> in the server user's global git configuration.
    /// </summary>
    GitSetIdentity,

    /// <summary>
    /// Cancels the git action running in <see cref="RemoteRequest.WorkspaceId" />, which undoes what it had done so far.
    /// </summary>
    GitCancel,

    /// <summary>
    /// Lists the script and task runs the server holds for <see cref="RemoteRequest.WorkspaceId" />; answered in <see cref="RemoteResponse.Scripts" />.
    /// </summary>
    GetScripts,

    /// <summary>
    /// Runs the <c>.cs</c> script or <c>.task</c> file <see cref="RemoteRequest.Path" /> (relative to the workspace folder) with <c>dotnet run --file</c> in the workspace folder and answers once it started. Runs beside the AI, git actions and other scripts, and fails only when the file, or a script the task lists, is already running. Progress arrives as <see cref="RemoteEvent" /> pushes.
    /// </summary>
    RunScript,

    /// <summary>
    /// Stops the run of <see cref="RemoteRequest.Path" /> in <see cref="RemoteRequest.WorkspaceId" />, the whole task for a task.
    /// </summary>
    StopScript,

    /// <summary>
    /// Writes the line <see cref="RemoteRequest.Text" /> to the standard input of the running script <see cref="RemoteRequest.Path" />.
    /// </summary>
    SendScriptInput,

    /// <summary>
    /// Forgets the finished run of <see cref="RemoteRequest.Path" />, and the runs of the scripts of a task.
    /// </summary>
    RemoveScript,

    /// <summary>
    /// Stores the file <see cref="RemoteRequest.Name" /> with the base64 content <see cref="RemoteRequest.Data" /> on the server for <see cref="RemoteRequest.WorkspaceId" /> and answers with its path in <see cref="RemoteResponse.AttachmentPath" />, for a prompt to refer to. Fails above the size limit.
    /// </summary>
    UploadAttachment,

    /// <summary>
    /// Starts turning the speech in the base64 WAV audio <see cref="RemoteRequest.Data" /> (16 kHz, mono, 16 bit) into text for <see cref="RemoteRequest.WorkspaceId" /> and answers at once with the saved inputs in <see cref="RemoteResponse.SavedInputs" />, which then include an entry that <see cref="SavedInput.IsConverting" />. When the text is ready the entry becomes a saved input like any other, and when it fails it keeps the reason in <see cref="SavedInput.Error" />; every client is told with a <see cref="RemoteEventKind.SavedInputsChanged" /> event at each step. Fails for audio that is empty.
    /// </summary>
    TranscribeSavedInput,

    /// <summary>
    /// Removes the saved input <see cref="RemoteRequest.InputId" /> of <see cref="RemoteRequest.WorkspaceId" /> without taking it, which cancels a conversion of speech still running and dismisses one that failed; answers the saved inputs in <see cref="RemoteResponse.SavedInputs" /> and tells every client with a <see cref="RemoteEventKind.SavedInputsChanged" /> event. Nothing happens when it is already gone.
    /// </summary>
    DiscardSavedInput,

    /// <summary>
    /// Makes the server look on GitHub for a newer release than its own, download it and restart with it, which ends every connection; answered once the download is complete and before the restart. Fails when there is no newer release, GitHub cannot be reached or the server does not run from an installed release.
    /// </summary>
    UpdateServer,

    /// <summary>
    /// Lists the chat inputs saved in <see cref="RemoteRequest.WorkspaceId" />, the queued ones first in the order they are sent and then the others, the last saved first; answered in <see cref="RemoteResponse.SavedInputs" />.
    /// </summary>
    GetSavedInputs,

    /// <summary>
    /// Lists the saved prompts <see cref="RemoteRequest.WorkspaceId" /> offers: those of the server's environment it has not turned off, then its own; answered in <see cref="RemoteResponse.SavedPrompts" />.
    /// </summary>
    GetSavedPrompts,

    /// <summary>
    /// Stores <see cref="RemoteRequest.Text" /> in <see cref="RemoteRequest.WorkspaceId" /> as a draft, with <see cref="RemoteRequest.AutoCommit" />, <see cref="RemoteRequest.Parts" /> and <see cref="RemoteRequest.Loop" /> as what was chosen about it: as the newest draft, or in place of the entry <see cref="RemoteRequest.InputId" />, which then is a draft. It answers the list in <see cref="RemoteResponse.SavedInputs" />; every client is told with a <see cref="RemoteEventKind.SavedInputsChanged" /> event. Fails for an empty or too long text.
    /// </summary>
    SaveInput,

    /// <summary>
    /// Lists the errors the AI of <see cref="RemoteRequest.WorkspaceId" /> ended with in the last 30 days, the newest first; answered in <see cref="RemoteResponse.Errors" />.
    /// </summary>
    GetErrors,

    /// <summary>
    /// Sets whether the chat of <see cref="RemoteRequest.WorkspaceId" /> shows the AI's work, <see cref="RemoteRequest.ShowWork" />, for every client, and announces it with <see cref="RemoteEventKind.ShowWorkChanged" />.
    /// </summary>
    SetShowWork,

    /// <summary>
    /// Ends the automatic pause of a workspace without telling the AI to resume and gives up the paused work: its commit is turned off, and whatever the chat runs by itself, a loop included, is held until <see cref="ResumeAutomation" />.
    /// </summary>
    CancelLimitPause,

    /// <summary>
    /// Lets a workspace that is paused at the usage limit go on, while no usage window is used up: paused work is told to resume, and the workspace is only held to the whole of each window until it has nothing left to run by itself, its work is stopped, or the window it was paused for is below the maximum again.
    /// </summary>
    ContinueLimitPause,

    /// <summary>
    /// Draws the Mermaid diagram in <see cref="RemoteRequest.Text" /> as SVG, answered in <see cref="RemoteResponse.Diagram" />, so a client can show the diagram a markdown file describes without a diagram engine of its own.
    /// </summary>
    RenderDiagram,

    /// <summary>
    /// Reads the work of <see cref="RemoteRequest.WorkspaceId" /> that waits for the local AI; answered in <see cref="RemoteResponse.Queue" />, which is omitted when nothing waits.
    /// </summary>
    GetQueuedWork,

    /// <summary>
    /// Removes the work of <see cref="RemoteRequest.WorkspaceId" /> that waits for the local AI, without touching work that runs, and answers what was removed in <see cref="RemoteResponse.Queue" /> (omitted when nothing waited). With <see cref="RemoteRequest.Keep" /> the server keeps the text of the removed prompt as a saved input of the workspace.
    /// </summary>
    CancelQueuedWork,

    /// <summary>
    /// Reads the swarm of the server: its settings, the paired servers, the pairings waiting on the drive and the delegated tasks; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    GetSwarm,

    /// <summary>
    /// Changes the swarm settings of the server to <see cref="RemoteRequest.SwarmServer" />, ignoring what is read only; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    SetSwarm,

    /// <summary>
    /// Changes the settings of the paired server <see cref="RemoteRequest.SwarmPeer" />: whether to send work to it and accept its work, the delivery mode, the address and the permissions of its tasks; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    SetSwarmPeer,

    /// <summary>
    /// Forgets the paired server <see cref="RemoteRequest.PeerId" />, which can then neither send nor receive anything, and ends the tasks given to it and those it gave; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    RevokeSwarmPeer,

    /// <summary>
    /// Makes a code another server can pair with over the network once within fifteen minutes; answered in <see cref="RemoteResponse.Swarm" /> with <see cref="SwarmStatus.PairingCode" />.
    /// </summary>
    CreatePairingCode,

    /// <summary>
    /// Pairs with the server at <see cref="RemoteRequest.Address" /> that made the code <see cref="RemoteRequest.Code" />; answered in <see cref="RemoteResponse.Swarm" />. Refused when it cannot be reached or does not accept the code.
    /// </summary>
    PairWithCode,

    /// <summary>
    /// Writes an invitation to pair into the drive folder; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    WriteDriveInvitation,

    /// <summary>
    /// Pairs with the server <see cref="RemoteRequest.PeerId" /> of a pairing found on the drive, after a person compared its fingerprint, and writes the acceptance of an invitation to the drive; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    ConfirmDrivePairing,

    /// <summary>
    /// Reads everything on the drive addressed to this server and writes what waits for the air gapped servers; answered in <see cref="RemoteResponse.Swarm" /> with what happened in <see cref="SwarmStatus.Report" />.
    /// </summary>
    SyncDrive,

    /// <summary>
    /// Delegates the task <see cref="RemoteRequest.Task" /> from <see cref="RemoteRequest.WorkspaceId" /> by hand; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    DelegateTask,

    /// <summary>
    /// Reads everything about the delegated task <see cref="RemoteRequest.TaskId" />; answered in <see cref="RemoteResponse.SwarmTask" />.
    /// </summary>
    GetSwarmTask,

    /// <summary>
    /// Cancels the delegated task <see cref="RemoteRequest.TaskId" />, outgoing or incoming; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    CancelSwarmTask,

    /// <summary>
    /// Delegates the failed, cancelled or lost outgoing task <see cref="RemoteRequest.TaskId" /> again from the same instructions and code; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    RetrySwarmTask,

    /// <summary>
    /// Has the AI of the task's workspace bring the result of the finished task <see cref="RemoteRequest.TaskId" /> into it, in a turn of its own; the task is removed once the AI confirms it. Answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    BringInSwarmTask,

    /// <summary>
    /// Removes the ended task <see cref="RemoteRequest.TaskId" /> from the list, with its result branch; answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    DiscardSwarmTask,

    /// <summary>
    /// Makes a side session of the workspace <see cref="RemoteRequest.WorkspaceId" /> names, called <see cref="RemoteRequest.Name" />, with files starting from <see cref="RemoteRequest.Start" /> and, when <see cref="RemoteRequest.Text" /> is given, that first task. Answered with the session in <see cref="RemoteResponse.Workspace" /> while it is still being set up.
    /// </summary>
    CreateSideSession,

    /// <summary>
    /// Asks the question <see cref="RemoteRequest.Text" /> in a hidden side session of the workspace <see cref="RemoteRequest.WorkspaceId" /> names, whose files start from <see cref="RemoteRequest.Start" />. When its AI is done, its last answer is added to the workspace's chat as a response and the session is deleted. Answered once the session is made, which is before it is set up.
    /// </summary>
    Speculate,

    /// <summary>
    /// Renames the side session <see cref="RemoteRequest.WorkspaceId" /> names to <see cref="RemoteRequest.Name" />.
    /// </summary>
    RenameSideSession,

    /// <summary>
    /// Sets how <see cref="RemoteRequest.WorkspaceId" /> is tracked, <see cref="RemoteRequest.Tracking" />; answered with the workspace.
    /// </summary>
    SetTracking,

    /// <summary>
    /// Starts a change in a workspace tracked in simple mode: the AI titles the request in <see cref="RemoteRequest.Text" />, a branch that holds the title in an empty commit and a session of its own are made, and the request is the session's first task. Answered with the session, which is the pending change.
    /// </summary>
    StartChange,

    /// <summary>
    /// Marks the complete pending change <see cref="RemoteRequest.WorkspaceId" /> names to be merged, which the integration of the workspace does in turn by squashing it onto the main line as one commit with the change's title and removing its session.
    /// </summary>
    MergeChange,

    /// <summary>
    /// Marks the pending change <see cref="RemoteRequest.WorkspaceId" /> names complete or incomplete, as <see cref="RemoteRequest.Enabled" /> says.
    /// </summary>
    SetChangeComplete,

    /// <summary>
    /// Removes the side session and everything it holds. It cannot be undone, and is refused while it is being integrated.
    /// </summary>
    DeleteSideSession,

    /// <summary>
    /// Starts bringing the side session into its main workspace. The main AI does it in a turn of its own once main is free, and the session is removed once that finishes.
    /// </summary>
    IntegrateSideSession,

    /// <summary>
    /// Cancels the integration of the side session, which can be used again. What reached main stays there.
    /// </summary>
    CancelIntegration,

    /// <summary>
    /// Sets with <see cref="RemoteRequest.Enabled" /> whether the side session is brought into its main workspace by itself once its work is done.
    /// </summary>
    SetIntegrateWhenFinished,

    /// <summary>
    /// Lists what changed in the side session since it started, answered in <see cref="RemoteResponse.GitChanges" />.
    /// </summary>
    GetSessionChanges,

    /// <summary>
    /// Compares the file <see cref="RemoteRequest.Path" /> of the side session with how it was when the session started, answered in <see cref="RemoteResponse.GitDiff" />.
    /// </summary>
    GetSessionDiff,

    /// <summary>
    /// Reads the memory and processor use of the server's computer and of the workspaces that are working or still have processes running, answered in <see cref="RemoteResponse.Resources" />.
    /// </summary>
    GetResources,

    /// <summary>
    /// Queues <see cref="RemoteRequest.Text" /> for <see cref="RemoteRequest.WorkspaceId" />, with <see cref="RemoteRequest.Parts" />: it is sent once the work of the workspace is over, at once when there is none, or with <see cref="RemoteRequest.Loop" /> starts a loop then, which what is queued behind it waits for. <see cref="RemoteRequest.InputId" /> names the stored entry this replaces: a queued one keeps its place and a draft goes to the end. It is and committed after it unless <see cref="RemoteRequest.AutoCommit" /> is <see langword="false" />. Work under way is then committed before it too. A stopped or paused workspace keeps it until it is resumed, and so does a running loop until it ends. Answered in <see cref="RemoteResponse.SavedInputs" />.
    /// </summary>
    QueueInput,

    /// <summary>
    /// Sets with <see cref="RemoteRequest.Enabled" /> whether the changes of <see cref="RemoteRequest.WorkspaceId" /> are committed once the AI's work is over.
    /// </summary>
    SetAutoCommit,

    /// <summary>
    /// Pauses <see cref="RemoteRequest.WorkspaceId" />: the AI is told to pause its work when it has any, and queued inputs, loop runs, retries and bring-ins wait until <see cref="ResumeAutomation" />. Changes nothing when it is paused already.
    /// </summary>
    PauseWorkspace,

    /// <summary>
    /// Lets the work of <see cref="RemoteRequest.WorkspaceId" /> that runs by itself go on after it was paused, stopped or an error paused it: work that failed, queued inputs, the loop and what is to be brought in. An AI that was told to pause is told to resume its unfinished work. Changes nothing when it was not held.
    /// </summary>
    ResumeAutomation,

    /// <summary>
    /// Sets with <see cref="RemoteRequest.Enabled" /> whether the delegated task <see cref="RemoteRequest.TaskId" /> is brought into its workspace by itself once it is done; turning it off also cancels bringing it in that has not started. Answered in <see cref="RemoteResponse.Swarm" />.
    /// </summary>
    SetSwarmTaskBringIn,

    /// <summary>
    /// Makes a side session that starts from the result of the finished delegated task <see cref="RemoteRequest.TaskId" />, named <see cref="RemoteRequest.Name" /> or after the task, to go on with it by hand; answered in <see cref="RemoteResponse.Workspace" />.
    /// </summary>
    ContinueSwarmTask,

    /// <summary>
    /// Sets with <see cref="RemoteRequest.Enabled" /> whether the changes are committed after the AI brought in what <see cref="RemoteRequest.InputId" /> names, a bring-in of the agenda of <see cref="RemoteRequest.WorkspaceId" />.
    /// </summary>
    SetBringInCommit,

    /// <summary>
    /// Reads the activity of <see cref="RemoteRequest.WorkspaceId" />, newest first, from before the cursor <see cref="RemoteRequest.Before" /> and at most <see cref="RemoteRequest.Limit" /> entries; answered in <see cref="RemoteResponse.Activity" />.
    /// </summary>
    GetActivity,

    /// <summary>
    /// Reads what is up next in <see cref="RemoteRequest.WorkspaceId" />; answered in <see cref="RemoteResponse.Agenda" />.
    /// </summary>
    GetAgenda,

    /// <summary>
    /// Takes note that the client has <see cref="RemoteRequest.WorkspaceId" /> on screen, so a finished one no longer shows as finished in any client.
    /// </summary>
    MarkOpened,

    /// <summary>
    /// Moves the queued input <see cref="RemoteRequest.InputId" /> of <see cref="RemoteRequest.WorkspaceId" /> by <see cref="RemoteRequest.Offset" /> places in the queue: negative is sooner, positive later. Answered in <see cref="RemoteResponse.SavedInputs" />.
    /// </summary>
    MoveQueuedInput,

    /// <summary>
    /// Creates a guest key for a workspace; owner only.
    /// </summary>
    CreateGuestKey,

    /// <summary>
    /// Lists the guest keys of a workspace; owner only.
    /// </summary>
    ListGuestKeys,

    /// <summary>
    /// Revokes a guest key and drops the guests connected with it; owner only.
    /// </summary>
    RevokeGuestKey,

    /// <summary>
    /// Gives a guest key merge access to pending changes, or takes it away, as <see cref="RemoteRequest.Enabled" /> says; owner only.
    /// </summary>
    SetGuestKeyMerge,

    /// <summary>
    /// Tells whether isolated workspaces can be used on the server and, for a workspace, whether it is isolated and which snapshots it has; owner only.
    /// </summary>
    GetIsolation,

    /// <summary>
    /// Moves a workspace into its own virtual machine; owner only.
    /// </summary>
    MakeIsolated,

    /// <summary>
    /// Takes a snapshot of an isolated workspace's machine; owner only.
    /// </summary>
    CreateSnapshot,

    /// <summary>
    /// Resets an isolated workspace's machine and files to a snapshot; owner only.
    /// </summary>
    ResetToSnapshot,

    /// <summary>
    /// Deletes a snapshot of an isolated workspace; owner only.
    /// </summary>
    DeleteSnapshot,

    /// <summary>
    /// Stores a git credential inside an isolated workspace's machine, where only that workspace can use it; owner only.
    /// </summary>
    SetGitCredential,

    /// <summary>
    /// Checks what the server's computer needs for isolated workspaces and which of it is in place; owner only.
    /// </summary>
    GetIsolationSetup,

    /// <summary>
    /// Installs and configures what isolated workspaces need on the server's computer, which needs administrator rights; owner only.
    /// </summary>
    ConfigureIsolation,

    /// <summary>
    /// Gives the steps to configure the server's computer for isolated workspaces by hand: the script and the command that runs it; owner only.
    /// </summary>
    GetIsolationInstructions,

    /// <summary>
    /// Changes the name and email of the guest key in <c>keyId</c> to <c>name</c> and <c>email</c>; answered with the keys in <c>guestKeys</c>. Only the owner may.
    /// </summary>
    UpdateGuestKey,

    /// <summary>
    /// Lists the changes of the tracker of a workspace tracked in simple mode, answered in <c>board</c>. A connection that asked is told of what happens to the tracker.
    /// </summary>
    ListChanges,

    /// <summary>
    /// Reads the change <c>changeId</c> with its discussion, its work and its prepared prompts, answered in <c>change</c>.
    /// </summary>
    GetChange,

    /// <summary>
    /// Reports a change titled <c>name</c> whose first prepared prompt is <c>text</c>. Nothing is sent to the AI.
    /// </summary>
    CreateChange,

    /// <summary>
    /// Adds <c>text</c> to the discussion of a change.
    /// </summary>
    CommentChange,

    /// <summary>
    /// Stops Reporters commenting on a change, or lets them again, as <c>enabled</c> says.
    /// </summary>
    SetCommentsLocked,

    /// <summary>
    /// Adds an empty prepared prompt to a change.
    /// </summary>
    AddPreparedPrompt,

    /// <summary>
    /// Makes the edit <c>splice</c> on the prepared prompt <c>promptId</c> as it stood at <c>revision</c>.
    /// </summary>
    EditPreparedPrompt,

    /// <summary>
    /// Removes a prepared prompt.
    /// </summary>
    RemovePreparedPrompt,

    /// <summary>
    /// Gives the AI the prepared prompt <c>promptId</c>, which must still stand at <c>revision</c>.
    /// </summary>
    SendPreparedPrompt,

    /// <summary>
    /// Lets <c>collaboratorId</c> edit the prepared prompt <c>promptId</c>, or every one of the change when it is omitted, or stops them, as <c>enabled</c> says.
    /// </summary>
    SetPromptAccess,

    /// <summary>
    /// Removes a change with its discussion and its work.
    /// </summary>
    DeleteChange,

    /// <summary>
    /// Lets anyone with the link into the tracker of a workspace, or no longer, as <c>enabled</c> says; owner only.
    /// </summary>
    SetPublicAccess,

    /// <summary>
    /// Gives the guest key <c>keyId</c> the level <c>level</c>.
    /// </summary>
    SetGuestKeyLevel,

    /// <summary>
    /// Lets the holder of the guest key <c>keyId</c> make keys below its own level, or no longer, as <c>enabled</c> says; owner only.
    /// </summary>
    SetGuestKeyInvite
}
