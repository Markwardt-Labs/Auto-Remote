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
    /// Gets or sets a value indicating whether its session is being made for its first prompt.
    /// </summary>
    [JsonIgnore]
    public bool IsStarting { get; set; }
}
