namespace Markwardt.AutoRemote;

/// <summary>
/// A change with its discussion and its work.
/// </summary>
public sealed record ChangeDetail
{
    /// <summary>
    /// Gets the change as the list shows it.
    /// </summary>
    public required ChangeSummary Summary { get; init; }

    /// <summary>
    /// Gets the identifier of the session that works on the change, or <see langword="null" /> when nothing was sent or the change is done.
    /// </summary>
    public Guid? SessionId { get; init; }

    /// <summary>
    /// Gets why the work or the merge failed.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets the loop that repeats work on the change, or <see langword="null" /> when none does.
    /// </summary>
    public LoopInfo? Loop { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is marked complete once its work is done.
    /// </summary>
    public bool AutoComplete { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is merged once it is marked complete.
    /// </summary>
    public bool AutoMerge { get; init; }

    /// <summary>
    /// Gets a value indicating whether Reporters can no longer comment.
    /// </summary>
    public bool IsLocked { get; init; }

    /// <summary>
    /// Gets the discussion, the oldest first.
    /// </summary>
    public required IReadOnlyList<ChangeComment> Comments { get; init; }

    /// <summary>
    /// Gets the prompts that were sent and the replies of the AI, the oldest first.
    /// </summary>
    public required IReadOnlyList<ChangeEntry> Work { get; init; }

    /// <summary>
    /// Gets the prompts that are being written.
    /// </summary>
    public required IReadOnlyList<PreparedPrompt> Prompts { get; init; }

    /// <summary>
    /// Gets who can be let edit prompts, told to those who may do that.
    /// </summary>
    public IReadOnlyList<ChangeCollaborator> Collaborators { get; init; } = [];

    /// <summary>
    /// Gets the files it was reported with.
    /// </summary>
    public IReadOnlyList<TrackerFile> Files { get; init; } = [];

    /// <summary>
    /// Gets who declined it or marked it a duplicate, or <see langword="null" /> while it is not closed.
    /// </summary>
    public ChangePerson? ClosedBy { get; init; }

    /// <summary>
    /// Gets why it was closed.
    /// </summary>
    public string? CloseReason { get; init; }

    /// <summary>
    /// Gets the change that already covers it.
    /// </summary>
    public Guid? DuplicateOf { get; init; }

    /// <summary>
    /// Gets the title of the change that already covers it, or <see langword="null" /> when that one was deleted.
    /// </summary>
    public string? DuplicateTitle { get; init; }
}
