namespace Markwardt.AutoRemote;

/// <summary>
/// A file attached to a change or to one of its comments.
/// </summary>
public sealed record TrackerFile
{
    /// <summary>
    /// Gets the identifier of the file.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the name it was attached with.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets its size in bytes.
    /// </summary>
    public required long Size { get; init; }
}
