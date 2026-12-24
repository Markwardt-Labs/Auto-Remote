namespace Markwardt.AutoRemote;

/// <summary>
/// One client request, sent as a single JSON line after the handshake.
/// </summary>
public sealed record RemoteRequest
{
    /// <summary>
    /// Gets the client-chosen number echoed in the matching <see cref="RemoteResponse" />, so requests can be in flight together.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>
    /// Gets the operation to perform.
    /// </summary>
    public required RemoteCommand Command { get; init; }

    /// <summary>
    /// Gets the workspace the command targets, if any.
    /// </summary>
    public Guid? WorkspaceId { get; init; }

    /// <summary>
    /// Gets the group the command targets, if any; for <see cref="RemoteCommand.CreateWorkspace" /> and <see cref="RemoteCommand.CloneWorkspace" /> the group the new workspace is filed in.
    /// </summary>
    public Guid? GroupId { get; init; }

    /// <summary>
    /// Gets the group that contains the group the command creates or moves, or <see langword="null" /> for the top level.
    /// </summary>
    public Guid? ParentId { get; init; }

    /// <summary>
    /// Gets the saved input that <see cref="RemoteCommand.DiscardSavedInput" /> or <see cref="RemoteCommand.MoveQueuedInput" /> is about, the stored input <see cref="RemoteCommand.SaveInput" /> or <see cref="RemoteCommand.QueueInput" /> replaces, or the bring-in that <see cref="RemoteCommand.SetBringInCommit" /> is about.
    /// </summary>
    public Guid? InputId { get; init; }

    /// <summary>
    /// Gets the settings of the loop for <see cref="RemoteCommand.StartLoop" /> and <see cref="RemoteCommand.UpdateLoop" />, and how the input of <see cref="RemoteCommand.SaveInput" /> or <see cref="RemoteCommand.QueueInput" />, the change of <see cref="RemoteCommand.StartChange" /> or the prompt of <see cref="RemoteCommand.SendPreparedPrompt" /> is repeated.
    /// </summary>
    public LoopSettings? Loop { get; init; }

    /// <summary>
    /// Gets what the change of <see cref="RemoteCommand.StartChange" /> is marked with: whether it is marked complete once its work is done.
    /// </summary>
    public bool? AutoComplete { get; init; }

    /// <summary>
    /// Gets what the change of <see cref="RemoteCommand.StartChange" /> is marked with: whether it is merged once it is marked complete.
    /// </summary>
    public bool? AutoMerge { get; init; }

    /// <summary>
    /// Gets what the change cycle is set to, for <see cref="RemoteCommand.SaveCycle" />.
    /// </summary>
    public CycleSettings? Cycle { get; init; }

    /// <summary>
    /// Gets the change cycle meant.
    /// </summary>
    public Guid? CycleId { get; init; }

    /// <summary>
    /// Gets when the loop that <see cref="RemoteCommand.UpdateLoop" /> or <see cref="RemoteCommand.CancelLoop" /> means started (<see cref="LoopInfo.StartedAt" />), so a loop that took its place meanwhile is left as it is, or <see langword="null" /> for whichever runs.
    /// </summary>
    public DateTimeOffset? LoopStartedAt { get; init; }

    /// <summary>
    /// Gets the provider of the workspace for <see cref="RemoteCommand.CreateWorkspace" /> and <see cref="RemoteCommand.CloneWorkspace" />, or <see langword="null" /> for the default of the environment; and the provider whose usage <see cref="RemoteCommand.GetUsage" /> reads.
    /// </summary>
    public AiService? Service { get; init; }

    /// <summary>
    /// Gets the API key the AI session of the new workspace runs on for <see cref="RemoteCommand.CreateWorkspace" /> and <see cref="RemoteCommand.CloneWorkspace" />, or <see langword="null" /> to use the key of the environment or the subscription already signed in. Live AI stores it with the session and the server keeps no copy.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Gets the settings of the workspace for <see cref="RemoteCommand.SetWorkspaceSettings" />.
    /// </summary>
    public WorkspaceSettings? Settings { get; init; }

    /// <summary>
    /// Gets the environment for <see cref="RemoteCommand.SetAiEnvironment" />.
    /// </summary>
    public AiEnvironment? AiEnvironment { get; init; }

    /// <summary>
    /// Gets whether <see cref="RemoteCommand.CancelQueuedWork" /> keeps the text of the removed prompt as a saved input, as a client does that did not send it.
    /// </summary>
    public bool? Keep { get; init; }

    /// <summary>
    /// Gets what the files of a new side session start from, for <see cref="RemoteCommand.CreateSideSession" /> or <see cref="RemoteCommand.Speculate" />.
    /// </summary>
    public SideSessionStart? Start { get; init; }

    /// <summary>
    /// Gets whether <see cref="RemoteCommand.SetIntegrateWhenFinished" /> turns bringing in by itself on or off, whether <see cref="RemoteCommand.SetBringInCommit" /> has the changes brought in committed, or whether <see cref="RemoteCommand.SetAutoCommit" /> turns auto commit on or off.
    /// </summary>
    public bool? Enabled { get; init; }

    /// <summary>
    /// Gets the name the command needs, if any: of a folder, group, side session, branch, tag or attached file, or the git user name.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the folder or file path the command needs, if any.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// Gets the environment variables <see cref="RemoteCommand.RunScript" /> gives the script, which tell a graphical script which display of the client's machine to open on; the server uses them only for a client on its own machine.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>
    /// Gets the cursor, taken from <see cref="ChatHistory.Older" />, before which <see cref="RemoteCommand.GetHistory" /> reads, or the one from <see cref="ActivityPage.Older" /> before which <see cref="RemoteCommand.GetActivity" /> reads, or <see langword="null" /> to read the newest.
    /// </summary>
    public string? Before { get; init; }

    /// <summary>
    /// Gets how many messages <see cref="RemoteCommand.GetHistory" />, commits <see cref="RemoteCommand.GetGitHistory" /> or entries <see cref="RemoteCommand.GetActivity" /> reads at most, or <see langword="null" /> for the server's default.
    /// </summary>
    public int? Limit { get; init; }

    /// <summary>
    /// Gets how many characters of text <see cref="RemoteCommand.GetHistory" /> reads at most (the chunk always has at least one message), or <see langword="null" /> for the server's default; a chunk is bounded by its text as well as by <see cref="Limit" />, so a conversation of a few long messages and one of many short tool calls load in pieces of about the same weight.
    /// </summary>
    public int? Characters { get; init; }

    /// <summary>
    /// Gets the prompt text for <see cref="RemoteCommand.Prompt" />, the message for <see cref="RemoteCommand.GitCommit" />, the input for <see cref="RemoteCommand.SaveInput" /> or <see cref="RemoteCommand.QueueInput" />, the text to search for, the Mermaid source to draw, the input line for <see cref="RemoteCommand.SendScriptInput" /> the first task of <see cref="RemoteCommand.CreateSideSession" /> or the question of <see cref="RemoteCommand.Speculate" />.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// Gets the repository URL for <see cref="RemoteCommand.CloneWorkspace" /> or <see cref="RemoteCommand.GitSetRemote" />.
    /// </summary>
    public string? Url { get; init; }

    /// <summary>
    /// Gets the <see cref="FileImage.Version" /> of the image the client has of the file <see cref="RemoteCommand.ReadFile" /> reads, so that its bytes are not sent again while they are the same.
    /// </summary>
    public string? KnownVersion { get; init; }

    /// <summary>
    /// Gets the branch the command compares with, merges into or rebases onto.
    /// </summary>
    public string? Base { get; init; }

    /// <summary>
    /// Gets the email for <see cref="RemoteCommand.GitSetIdentity" />.
    /// </summary>
    public string? Email { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="RemoteCommand.GitCheckout" /> discards the changes that are not committed, and whether <see cref="RemoteCommand.SetChangeComplete" /> cancels the loop of the change first.
    /// </summary>
    public bool? Force { get; init; }

    /// <summary>
    /// Gets for <see cref="RemoteCommand.CreateWorkspace" /> and <see cref="RemoteCommand.CloneWorkspace" /> whether the new workspace runs in its own virtual machine, and for <see cref="RemoteCommand.CreateGuestKey" /> whether the workspace is made isolated first, so that the key can be created without a warning. For <see cref="RemoteCommand.SetGitCredential" /> the user name is <see cref="Name" />, the host or repository address <see cref="Url" /> and the password or token <see cref="Text" />; for the snapshot commands the snapshot is <see cref="Name" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Isolated { get; init; }

    /// <summary>
    /// Gets the commit hash for <see cref="RemoteCommand.GetGitCommitChanges" /> or <see cref="RemoteCommand.GetGitDiff" />.
    /// </summary>
    public string? Commit { get; init; }

    /// <summary>
    /// Gets how many of the newest commits <see cref="RemoteCommand.GetGitHistory" /> skips.
    /// </summary>
    public int? Skip { get; init; }

    /// <summary>
    /// Gets how many places <see cref="RemoteCommand.ShiftGroup" /> moves the group, or <see cref="RemoteCommand.MoveQueuedInput" /> the queued input: negative moves it up the list, positive down.
    /// </summary>
    public int? Offset { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="RemoteCommand.DeleteWorkspace" /> also deletes the workspace's folder.
    /// </summary>
    public bool DeleteFolder { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether <see cref="RemoteCommand.ListFiles" /> also lists the entries that a <c>.filehide</c> file hides.
    /// </summary>
    public bool? ShowHidden { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="RemoteCommand.SearchFiles" /> searches the contents of the files instead of their names.
    /// </summary>
    public bool? SearchContent { get; init; }

    /// <summary>
    /// Gets whether the chat of the workspace shows the AI's work, for <see cref="RemoteCommand.SetShowWork" />.
    /// </summary>
    public bool? ShowWork { get; init; }

    /// <summary>
    /// Gets how the workspace is tracked, for <see cref="RemoteCommand.SetTracking" />.
    /// </summary>
    public TrackingMode? Tracking { get; init; }

    /// <summary>
    /// Gets whether a <see cref="RemoteCommand.Prompt" /> goes ahead although a usage window is at or past the maximum, which the user confirmed; the workspace then ignores the maximum until the work this prompt starts is done.
    /// </summary>
    public bool? IgnoreLimit { get; init; }

    /// <summary>
    /// Gets the saved prompts and the user's own that the text of <see cref="RemoteCommand.SaveInput" /> or <see cref="RemoteCommand.QueueInput" /> is made of.
    /// </summary>
    public IReadOnlyList<PromptPart>? Parts { get; init; }

    /// <summary>
    /// Gets the base64 file content for <see cref="RemoteCommand.UploadAttachment" /> and the base64 WAV audio for <see cref="RemoteCommand.TranscribeSavedInput" />.
    /// </summary>
    public string? Data { get; init; }

    /// <summary>
    /// Gets whether the changes are committed after the work an input starts: for <see cref="RemoteCommand.SaveInput" /> and <see cref="RemoteCommand.QueueInput" /> what the input is kept with, on when omitted, for <see cref="RemoteCommand.Prompt" />, when <see langword="true" />, that auto commit is turned on for the work the prompt starts or joins, and for <see cref="RemoteCommand.GitCommit" />, when <see langword="true" />, that the commit is an Auto Commit, which the chat notes with its message.
    /// </summary>
    public bool? AutoCommit { get; init; }

    /// <summary>
    /// Gets for <see cref="RemoteCommand.CreateSideSession" /> whether the session is brought into the main one by itself once its work is done; when omitted, it is when a first task is given.
    /// </summary>
    public bool? BringIn { get; init; }

    /// <summary>
    /// Gets for <see cref="RemoteCommand.RevokeGuestKey" /> the key to revoke.
    /// </summary>
    public Guid? KeyId { get; init; }

    /// <summary>
    /// Gets for <see cref="RemoteCommand.CreateGuestKey" /> when the key stops working; it does not expire when omitted. The label is <see cref="Name" />, and <see cref="Force" /> confirms creating it for a workspace that is not isolated.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>
    /// Gets the change of the tracker meant.
    /// </summary>
    public Guid? ChangeId { get; init; }

    /// <summary>
    /// Gets the prepared prompt meant.
    /// </summary>
    public Guid? PromptId { get; init; }

    /// <summary>
    /// Gets the revision of the prepared prompt the request was made on.
    /// </summary>
    public int? Revision { get; init; }

    /// <summary>
    /// Gets the edit of <see cref="RemoteCommand.EditPreparedPrompt" />.
    /// </summary>
    public TextSplice? Splice { get; init; }

    /// <summary>
    /// Gets what the client calls its edit, which the event of the edit carries back.
    /// </summary>
    public string? EditId { get; init; }

    /// <summary>
    /// Gets who <see cref="RemoteCommand.SetPromptAccess" /> is about.
    /// </summary>
    public string? CollaboratorId { get; init; }

    /// <summary>
    /// Gets the level of <see cref="RemoteCommand.SetMemberLevel" />.
    /// </summary>
    public GuestLevel? Level { get; init; }

    /// <summary>
    /// Gets the account acted on.
    /// </summary>
    public Guid? MemberId { get; init; }

    /// <summary>
    /// Gets the invite link acted on.
    /// </summary>
    public Guid? InviteId { get; init; }

    /// <summary>
    /// Gets what an invite link is to allow.
    /// </summary>
    public InviteSettings? Invite { get; init; }

    /// <summary>
    /// Gets who is to get in without being invited.
    /// </summary>
    public AccountSettings? Accounts { get; init; }

    /// <summary>
    /// Gets a new password.
    /// </summary>
    public string? Password { get; init; }

    /// <summary>
    /// Gets the password in use, which changing it takes.
    /// </summary>
    public string? CurrentPassword { get; init; }

    /// <summary>
    /// Gets the files attached to a change or comment that is made.
    /// </summary>
    public IReadOnlyList<UploadedFile>? Files { get; init; }

    /// <summary>
    /// Gets the identifier of a file of a change.
    /// </summary>
    public Guid? FileId { get; init; }

    /// <summary>
    /// Gets the identifier of a comment of a change.
    /// </summary>
    public Guid? CommentId { get; init; }

    /// <summary>
    /// Gets the change that already covers one that is closed as a duplicate.
    /// </summary>
    public Guid? DuplicateOf { get; init; }

    /// <summary>
    /// Gets the identifier of a block to lift.
    /// </summary>
    public Guid? BlockId { get; init; }
}
