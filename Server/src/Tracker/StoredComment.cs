namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A comment of a discussion as it is kept on disk.
/// </summary>
/// <param name="Id">The identifier.</param>
/// <param name="Author">Who wrote it.</param>
/// <param name="Text">What they wrote.</param>
/// <param name="Time">When.</param>
internal sealed record StoredComment(Guid Id, StoredPerson Author, string Text, DateTimeOffset Time)
{
    /// <summary>
    /// Gets the files attached to it.
    /// </summary>
    public List<StoredChangeFile> Files { get; init; } = [];
}
