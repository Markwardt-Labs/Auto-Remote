namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What the server keeps about a side session with its workspace: what the clients are told, and where its files are, which is only ever removed as recorded here.
/// </summary>
internal sealed record StoredSideSession
{
    /// <summary>
    /// Gets the main workspace.
    /// </summary>
    public required Guid ParentId { get; init; }

    /// <summary>
    /// Gets the name the user gave it.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the AI service of the session, which is the main workspace's.
    /// </summary>
    public required AiService Service { get; init; }

    /// <summary>
    /// Gets where it is in its life.
    /// </summary>
    public required SideSessionState State { get; init; }

    /// <summary>
    /// Gets what its files started from.
    /// </summary>
    public required SideSessionStart StartedFrom { get; init; }

    /// <summary>
    /// Gets the folder side sessions were stored in when it was made, which its folder lies in.
    /// </summary>
    public required string Root { get; init; }

    /// <summary>
    /// Gets the folder of its files.
    /// </summary>
    public required string Folder { get; init; }

    /// <summary>
    /// Gets the commit main had checked out when it was made.
    /// </summary>
    public string StartCommit { get; init; } = string.Empty;

    /// <summary>
    /// Gets the tree of the files it started with, which what it changed is measured against.
    /// </summary>
    public string BaseTree { get; init; } = string.Empty;

    /// <summary>
    /// Gets a value indicating whether it is brought into the main workspace by itself once its work is done.
    /// </summary>
    public bool IntegrateWhenFinished { get; init; }

    /// <summary>
    /// Gets a value indicating whether its work ended well and it was not brought in yet.
    /// </summary>
    public bool MarkedComplete { get; init; }

    /// <summary>
    /// Gets a value indicating whether the changes are committed after it was brought in.
    /// </summary>
    public bool CommitBringIn { get; init; } = true;

    /// <summary>
    /// Gets what went wrong while it was set up.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets the first task that was not sent because the setup failed.
    /// </summary>
    public string? UnsentTask { get; init; }

    public string? Title { get; init; }

    /// <summary>
    /// Gets a value indicating whether it only answers a question, which is then added to the main workspace's chat before it is deleted.
    /// </summary>
    public bool IsSpeculation { get; init; }

    /// <summary>
    /// Gets the question a speculation answers as the user wrote it, without what only tells the AI how to run.
    /// </summary>
    public string? Question { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change was marked complete.
    /// </summary>
    public bool IsComplete { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is marked to be merged.
    /// </summary>
    public bool IsMerging { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change was declined or closed as a duplicate.
    /// </summary>
    public bool IsClosed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is marked complete once its work is done.
    /// </summary>
    public bool AutoComplete { get; init; }

    /// <summary>
    /// Gets a value indicating whether the owner of the server asked for that.
    /// </summary>
    public bool AutoCompleteByOwner { get; init; }

    /// <summary>
    /// Gets a value indicating whether work was done since it was asked for, so the change is to be marked complete once nothing else waits.
    /// </summary>
    public bool CompletionDue { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is merged once it is marked complete.
    /// </summary>
    public bool AutoMerge { get; init; }

    /// <summary>
    /// Gets the cycle that started the change.
    /// </summary>
    public Guid? CycleId { get; init; }

    /// <summary>
    /// Gets the branch the change is merged into, kept from the first attempt so that a merge that was interrupted can be picked up again.
    /// </summary>
    public string? MergeTarget { get; init; }

    /// <summary>
    /// Gets the integration under way, while it is integrating.
    /// </summary>
    public StoredIntegration? Integration { get; init; }
}

/// <summary>
/// The rules of what a change takes in each of its phases, which is the one place that decides it.
/// </summary>
internal static class StoredSideSessionExtensions
{
    extension(StoredSideSession side)
    {
        /// <summary>
        /// Gets where the change stands; a session that is no change is always open.
        /// </summary>
        public ChangePhase Phase => side switch
        {
            { Title: null } => ChangePhase.Open,
            { IsMerging: true } => ChangePhase.Merging,
            { IsClosed: true } => ChangePhase.Closed,
            { IsComplete: true } => ChangePhase.Complete,
            _ => ChangePhase.Open
        };

        /// <summary>
        /// Gets why the AI can be given no work, or <see langword="null" /> when it can.
        /// </summary>
        public string? WorkRefusal => side.Phase switch
        {
            ChangePhase.Complete => "The change is complete. Mark it incomplete to work on it.",
            ChangePhase.Merging => "The change is being merged.",
            ChangePhase.Closed => "The change is closed. Reopen it first.",
            _ => null
        };

        /// <summary>
        /// Tells why a command cannot be carried out on the session in the phase the change is in.
        /// </summary>
        /// <param name="command">The command.</param>
        /// <returns>Why it is refused, or <see langword="null" /> when it is not.</returns>
        public string? Refusal(RemoteCommand command) => command switch
        {
            RemoteCommand.Prompt or RemoteCommand.QueueInput or RemoteCommand.StartLoop or RemoteCommand.UpdateLoop or RemoteCommand.ResumeAutomation or RemoteCommand.ContinueLimitPause or RemoteCommand.PauseWorkspace => side.WorkRefusal,
            // What changes the files or ends the session would change what is merged while it is.
            RemoteCommand.RunScript or RemoteCommand.StopWorkspace or RemoteCommand.CancelWorkspace or RemoteCommand.DeleteSideSession when side.Phase == ChangePhase.Merging => side.WorkRefusal,
            _ => null
        };
    }
}
