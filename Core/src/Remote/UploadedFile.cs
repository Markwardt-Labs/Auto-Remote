namespace Markwardt.AutoRemote;

/// <summary>
/// A file a client attaches to a change or a comment.
/// </summary>
public sealed record UploadedFile
{
    /// <summary>
    /// Gets the name of the file.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the content, in base64.
    /// </summary>
    public required string Data { get; init; }
}
