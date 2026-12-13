namespace Markwardt.AutoRemote.Client;

/// <summary>
/// What files the user chooses or pastes can be attached to.
/// </summary>
internal interface IAttaching
{
    /// <summary>
    /// Gets the largest file, in bytes, that can be attached.
    /// </summary>
    int MaxAttachment { get; }

    /// <summary>
    /// Attaches a file, unless it is empty or larger than the server accepts.
    /// </summary>
    /// <param name="name">The file name.</param>
    /// <param name="data">The file content.</param>
    void Attach(string name, ReadOnlyMemory<byte> data);

    /// <summary>
    /// Shows why a file chosen or pasted could not be attached.
    /// </summary>
    /// <param name="reason">What went wrong.</param>
    void FailAttachment(string reason);
}
