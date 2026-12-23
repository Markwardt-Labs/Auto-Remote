namespace Markwardt.AutoRemote;

/// <summary>
/// A comment of the discussion of a change.
/// </summary>
public sealed record ChangeComment
{
    /// <summary>
    /// Gets the identifier of the comment.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets who wrote it.
    /// </summary>
    public required ChangePerson Author { get; init; }

    /// <summary>
    /// Gets what they wrote.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets when they wrote it.
    /// </summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// Gets the files attached to it.
    /// </summary>
    public IReadOnlyList<TrackerFile> Files { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether it was written without an account.
    /// </summary>
    public bool IsAnonymous { get; init; }
}
