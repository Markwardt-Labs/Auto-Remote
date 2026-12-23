namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The tracker of one workspace as it is kept on disk.
/// </summary>
internal sealed class StoredBoard
{
    /// <summary>
    /// Gets the changes.
    /// </summary>
    public List<StoredChange> Changes { get; init; } = [];

    /// <summary>
    /// Gets those without an account who can no longer write.
    /// </summary>
    public List<StoredBlock> Blocked { get; init; } = [];
}
