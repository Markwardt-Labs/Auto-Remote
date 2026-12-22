namespace Markwardt.AutoRemote;

/// <summary>
/// Something the server pushes to every connected client without being asked, sent in <see cref="RemoteResponse.Event" /> of a response with id zero.
/// </summary>
public sealed record RemoteEvent
{
    /// <summary>
    /// Gets what happened.
    /// </summary>
    public required RemoteEventKind Kind { get; init; }

    /// <summary>
    /// Gets the workspace the event is about, or <see cref="Guid.Empty" /> for <see cref="RemoteEventKind.WorkspacesChanged" />, which is about all of them, and for <see cref="RemoteEventKind.SwarmChanged" /> and <see cref="RemoteEventKind.SwarmTaskChanged" />.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// Gets the added message, for <see cref="RemoteEventKind.MessageAdded" />.
    /// </summary>
    public ChatMessage? Message { get; init; }

    /// <summary>
    /// Gets the state the workspace entered, for <see cref="RemoteEventKind.StateChanged" />.
    /// </summary>
    public WorkspaceState? State { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI is working, for <see cref="RemoteEventKind.WorkingChanged" />.
    /// </summary>
    public bool? Working { get; init; }

    /// <summary>
    /// Gets the folder whose entries changed, relative to the workspace folder, for <see cref="RemoteEventKind.FilesChanged" />, or the path of the run for <see cref="RemoteEventKind.ScriptOutput" /> and <see cref="RemoteEventKind.ScriptRemoved" />.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// Gets the run that started or changed state, without its output, for <see cref="RemoteEventKind.ScriptChanged" />.
    /// </summary>
    public ScriptRun? Script { get; init; }

    /// <summary>
    /// Gets the loop that runs in the workspace, for <see cref="RemoteEventKind.LoopChanged" />, or <see langword="null" /> when the loop ended.
    /// </summary>
    public LoopInfo? Loop { get; init; }

    /// <summary>
    /// Gets the saved inputs of the workspace, the queued ones first and then the others, the last saved first, for <see cref="RemoteEventKind.SavedInputsChanged" />.
    /// </summary>
    public IReadOnlyList<SavedInput>? SavedInputs { get; init; }

    /// <summary>
    /// Gets the errors of the workspace, the newest first, for <see cref="RemoteEventKind.ErrorsChanged" />.
    /// </summary>
    public IReadOnlyList<ErrorEntry>? Errors { get; init; }

    /// <summary>
    /// Gets whether the workspace now shows the AI's work, for <see cref="RemoteEventKind.ShowWorkChanged" />.
    /// </summary>
    public bool? ShowWork { get; init; }

    /// <summary>
    /// Gets the automatic pause the workspace is in, for <see cref="RemoteEventKind.LimitPauseChanged" />; <see langword="null" /> when the pause ended.
    /// </summary>
    public LimitPause? LimitPause { get; init; }

    /// <summary>
    /// Gets the new state for <see cref="RemoteEventKind.AutoCommitChanged" />.
    /// </summary>
    public AutoCommitState? AutoCommit { get; init; }

    /// <summary>
    /// Gets the work of the workspace that waits for the local AI, for <see cref="RemoteEventKind.QueueChanged" />; <see langword="null" /> when nothing waits any more.
    /// </summary>
    public QueueStatus? Queue { get; init; }

    /// <summary>
    /// Gets the delegated task <see cref="RemoteEventKind.SwarmTaskChanged" /> is about.
    /// </summary>
    public Guid? TaskId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the piece of text of a <see cref="RemoteEventKind.MessageDelta" /> is the reasoning of the AI and not its answer; omitted for the answer.
    /// </summary>
    public bool? Thought { get; init; }

    /// <summary>
    /// Gets the text a run wrote since the last event, for <see cref="RemoteEventKind.ScriptOutput" />; <see cref="Path" /> says which run. For <see cref="RemoteEventKind.LoopChanged" /> it says why a loop ended by itself. For <see cref="RemoteEventKind.FilesChanged" /> it is <c>all</c> when too much changed to name the folders, so every folder may have changed.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// Gets the failure message, for <see cref="RemoteEventKind.Failed" />.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets a value indicating whether a <see cref="RemoteEventKind.Failed" /> event reports something that went wrong beside the workspace's work, which goes on.
    /// </summary>
    public bool? IsNotice { get; init; }

    /// <summary>
    /// Gets when the event happened, for <see cref="RemoteEventKind.Failed" />, so that every client shows the same time for the failure, and for <see cref="RemoteEventKind.FinishedChanged" /> when the workspace finished.
    /// </summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>
    /// Gets what is up next now, for <see cref="RemoteEventKind.AgendaChanged" />.
    /// </summary>
    public Agenda? Agenda { get; init; }

    /// <summary>
    /// Gets the entry that is new or changed, for <see cref="RemoteEventKind.ActivityChanged" />.
    /// </summary>
    public ActivityEntry? ActivityEntry { get; init; }

    /// <summary>
    /// Gets the change meant, for the events of the tracker.
    /// </summary>
    public Guid? ChangeId { get; init; }

    /// <summary>
    /// Gets the prepared prompt that was edited.
    /// </summary>
    public Guid? PromptId { get; init; }

    /// <summary>
    /// Gets the revision the edit made.
    /// </summary>
    public int? Revision { get; init; }

    /// <summary>
    /// Gets the edit, on the text of the revision before.
    /// </summary>
    public TextSplice? Splice { get; init; }

    /// <summary>
    /// Gets what the client that made the edit called it, by which it knows its own.
    /// </summary>
    public string? EditId { get; init; }

    /// <summary>
    /// Gets the name of who made the edit.
    /// </summary>
    public string? Editor { get; init; }

    /// <summary>
    /// Gets the tag that marks the name of <see cref="Editor" /> as unverified, or <see langword="null" /> when a key stands behind it.
    /// </summary>
    public string? EditorTag { get; init; }
}
