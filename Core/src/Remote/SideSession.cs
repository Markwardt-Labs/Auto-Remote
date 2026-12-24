namespace Markwardt.AutoRemote;

/// <summary>
/// What makes a workspace a side session of another one: a copy of the main workspace's folder on a branch of its own, with a chat, scripts and loops of its own, whose AI started with what main's AI knew.
/// </summary>
public sealed record SideSession
{
    /// <summary>
    /// Gets the main workspace it belongs to.
    /// </summary>
    public required Guid ParentId { get; init; }

    /// <summary>
    /// Gets the name of the main workspace.
    /// </summary>
    public string ParentName { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name the user gave it.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets where it is in its life.
    /// </summary>
    public SideSessionState State { get; init; } = SideSessionState.Ready;

    /// <summary>
    /// Gets what its files started from.
    /// </summary>
    public SideSessionStart StartedFrom { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is brought into the main workspace by itself once its work is done and nothing of it is left to run.
    /// </summary>
    public bool IntegrateWhenFinished { get; init; }

    /// <summary>
    /// Gets a value indicating whether the changes are committed after the AI of the main workspace brought the session in.
    /// </summary>
    public bool CommitBringIn { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether it only answers a question: it cannot be opened or used, and when its AI is done its last answer is added to the main workspace's chat and the session is deleted.
    /// </summary>
    public bool IsSpeculation { get; init; }

    /// <summary>
    /// Gets what went wrong while it was set up, or <see langword="null" />.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets the first task that has not been sent to the AI: it waits for the setup, or the setup or sending it failed; otherwise <see langword="null" />.
    /// </summary>
    public string? UnsentTask { get; init; }

    /// <summary>
    /// Gets the title of the change this session is, or <see langword="null" /> for an ordinary side session. A change is a session the server manages for a workspace that is tracked in managed mode.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user marked this pending change complete, after which it takes no work until it is marked incomplete.
    /// </summary>
    public bool IsComplete { get; init; }

    /// <summary>
    /// Gets a value indicating whether this change was declined or closed as a duplicate, which takes no work until it is reopened.
    /// </summary>
    public bool IsClosed { get; init; }

    /// <summary>
    /// Gets a value indicating whether this complete change is marked to be merged, which the integration does one change at a time.
    /// </summary>
    public bool IsMerging { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is marked complete once its work is done.
    /// </summary>
    public bool AutoComplete { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is merged once it is marked complete.
    /// </summary>
    public bool AutoMerge { get; init; }

    /// <summary>
    /// Gets the cycle that started the change.
    /// </summary>
    public Guid? CycleId { get; init; }
}
