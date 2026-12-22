namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The tracker of one workspace as it is kept on disk.
/// </summary>
internal sealed class StoredBoard
{
    /// <summary>
    /// Gets or sets a value indicating whether anyone with the link may open the tracker.
    /// </summary>
    public bool IsPublic { get; set; }

    /// <summary>
    /// Gets the changes.
    /// </summary>
    public List<StoredChange> Changes { get; init; } = [];
}
