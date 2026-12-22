namespace Markwardt.AutoRemote;

/// <summary>
/// The kinds of <see cref="RemoteEvent" />.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RemoteEventKind
{
    /// <summary>
    /// A message was added to a workspace's conversation.
    /// </summary>
    MessageAdded,

    /// <summary>
    /// The AI started or stopped working in a workspace.
    /// </summary>
    WorkingChanged,

    /// <summary>
    /// The contents of a folder of a workspace that is open (see <see cref="RemoteCommand.WatchWorkspace" />) changed, whoever changed them.
    /// </summary>
    FilesChanged,

    /// <summary>
    /// The AI could not do the work it was given.
    /// </summary>
    Failed,

    /// <summary>
    /// A git action started or finished in a workspace, so its git state may have changed.
    /// </summary>
    GitChanged,

    /// <summary>
    /// A script or task run started or changed state.
    /// </summary>
    ScriptChanged,

    /// <summary>
    /// A running script wrote output.
    /// </summary>
    ScriptOutput,

    /// <summary>
    /// A run was forgotten.
    /// </summary>
    ScriptRemoved,

    /// <summary>
    /// A workspace entered a different <see cref="WorkspaceState" />.
    /// </summary>
    StateChanged,

    /// <summary>
    /// The workspaces or the groups changed on the server: one was created, deleted, renamed, moved, reordered or configured. The event carries no details, so a client lists the workspaces again.
    /// </summary>
    WorkspacesChanged,

    /// <summary>
    /// A loop of the AI started, made a run, or ended; <see cref="RemoteEvent.Loop" /> is the loop, or empty once it ended, and then <see cref="RemoteEvent.Text" /> says why when it ended by itself.
    /// </summary>
    LoopChanged,

    /// <summary>
    /// A chat input was saved in the workspace or taken out of it by any client; <see cref="RemoteEvent.SavedInputs" /> is the list now.
    /// </summary>
    SavedInputsChanged,

    /// <summary>
    /// The AI of the workspace ended with an error, which the server recorded; <see cref="RemoteEvent.Errors" /> is the history now.
    /// </summary>
    ErrorsChanged,

    /// <summary>
    /// The workspace was set to show or hide the AI's work in its chat; the clients read the history again, which now includes or leaves out the tool calls and results.
    /// </summary>
    ShowWorkChanged,

    /// <summary>
    /// The workspace was paused automatically because a usage window of its provider reached the maximum of the global settings, or the pause changed (it was read again) or ended; <see cref="RemoteEvent.LimitPause" /> is the pause now, or <see langword="null" /> once the AI is no longer held.
    /// </summary>
    LimitPauseChanged,

    /// <summary>
    /// The AI wrote a piece of a message it has not finished, which <see cref="RemoteEvent.Text" /> holds; only sent for a workspace that shows the AI's work. Pieces follow each other in order, and the finished message arrives as a <see cref="MessageAdded" /> event that replaces them. Pieces of a message that is never finished, because the AI stopped or failed, are dropped.
    /// </summary>
    MessageDelta,

    /// <summary>
    /// The work of the workspace that waits for the local AI changed: it started waiting, moved up, changed or no longer waits.
    /// </summary>
    QueueChanged,

    /// <summary>
    /// The swarm changed: its settings, paired servers or tasks; clients that show them read it again. The workspace identifier is empty.
    /// </summary>
    SwarmChanged,

    /// <summary>
    /// The conversation or the state of the delegated task <see cref="RemoteEvent.TaskId" /> changed. The workspace identifier is empty.
    /// </summary>
    SwarmTaskChanged,

    /// <summary>
    /// Whether the changes of a workspace are committed once its work is over changed; <see cref="RemoteEvent.AutoCommit" /> carries the new state. <see cref="AutoCommitState.Committing" /> is told before the AI is told to have stopped working.
    /// </summary>
    AutoCommitChanged,

    /// <summary>
    /// What is up next in a workspace changed, <see cref="RemoteEvent.Agenda" />.
    /// </summary>
    AgendaChanged,

    /// <summary>
    /// An entry of the activity of a workspace is new or changed, <see cref="RemoteEvent.ActivityEntry" />.
    /// </summary>
    ActivityChanged,

    /// <summary>
    /// A workspace, <see cref="RemoteEvent.WorkspaceId" />, started or stopped counting as finished and not yet opened: it does since <see cref="RemoteEvent.Time" />, or no longer when that is <see langword="null" />.
    /// </summary>
    FinishedChanged,

    /// <summary>
    /// The tracker of the workspace changed, or only the change <see cref="RemoteEvent.ChangeId" /> when that is given; clients that show it read it again.
    /// </summary>
    TrackerChanged,

    /// <summary>
    /// The prepared prompt <see cref="RemoteEvent.PromptId" /> was edited by <see cref="RemoteEvent.Splice" />, which made it <see cref="RemoteEvent.Revision" />.
    /// </summary>
    PreparedPromptEdited
}
