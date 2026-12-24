namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A change of the tracker as it is kept on disk.
/// </summary>
internal sealed class StoredChange
{
    /// <summary>
    /// Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets or sets the title, which is the session's once there is one.
    /// </summary>
    public required string Title { get; set; }

    /// <summary>
    /// Gets who reported it.
    /// </summary>
    public required StoredPerson Reporter { get; init; }

    /// <summary>
    /// Gets when it was reported.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Gets or sets the session that works on it, kept once it is merged.
    /// </summary>
    public Guid? SessionId { get; set; }

    /// <summary>
    /// Gets or sets when it was merged.
    /// </summary>
    public DateTimeOffset? MergedAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Reporters can no longer comment.
    /// </summary>
    public bool IsLocked { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the reporter lost the right to edit the first prepared prompt.
    /// </summary>
    public bool IsReporterRevoked { get; set; }

    /// <summary>
    /// Gets the discussion.
    /// </summary>
    public List<StoredComment> Comments { get; init; } = [];

    /// <summary>
    /// Gets the prompts that are being written.
    /// </summary>
    public List<StoredPrompt> Prompts { get; init; } = [];

    /// <summary>
    /// Gets who may edit every prepared prompt, beyond those whose level lets them.
    /// </summary>
    public HashSet<string> AllEditors { get; init; } = [];

    /// <summary>
    /// Gets or sets what it was reported as, which stays once its first prompt is sent.
    /// </summary>
    public string? Report { get; set; }

    /// <summary>
    /// Gets the files it was reported with.
    /// </summary>
    public List<StoredChangeFile> Files { get; init; } = [];

    /// <summary>
    /// Gets or sets when something last happened to it, or <see langword="null" /> when that was before it was kept.
    /// </summary>
    public DateTimeOffset? ActivityAt { get; set; }

    /// <summary>
    /// Gets or sets when there was last something to tell those who follow it.
    /// </summary>
    public DateTimeOffset? NewsAt { get; set; }

    /// <summary>
    /// Gets when those who follow it last looked at it.
    /// </summary>
    public Dictionary<string, DateTimeOffset> Seen { get; init; } = [];

    /// <summary>
    /// Gets who tracks it.
    /// </summary>
    public HashSet<string> Trackers { get; init; } = [];

    /// <summary>
    /// Gets or sets how it was closed without being done, or <see langword="null" /> while it is not.
    /// </summary>
    public ChangeStatus? ClosedAs { get; set; }

    /// <summary>
    /// Gets or sets who closed it.
    /// </summary>
    public StoredPerson? ClosedBy { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the session made for it is marked complete once its work is done; the session holds this once there is one.
    /// </summary>
    public bool AutoComplete { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the owner of the server asked for that.
    /// </summary>
    public bool AutoCompleteByOwner { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the session made for it is merged once it is marked complete.
    /// </summary>
    public bool AutoMerge { get; set; }

    /// <summary>
    /// Gets or sets why it was closed.
    /// </summary>
    public string? CloseReason { get; set; }

    /// <summary>
    /// Gets or sets the change that already covers it.
    /// </summary>
    public Guid? DuplicateOf { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether its session is being made for its first prompt.
    /// </summary>
    [JsonIgnore]
    public bool IsStarting { get; set; }
}
