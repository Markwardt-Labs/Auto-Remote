namespace Markwardt.AutoRemote;

/// <summary>
/// The picture an image file holds, as the file's own bytes.
/// </summary>
public sealed record FileImage
{
    /// <summary>
    /// Gets the kind of image, one of <c>image/png</c>, <c>image/jpeg</c>, <c>image/gif</c>, <c>image/webp</c>, <c>image/bmp</c>, <c>image/x-icon</c> or <c>image/svg+xml</c>.
    /// </summary>
    public required string MediaType { get; init; }

    /// <summary>
    /// Gets a stamp of the content, which a client that reads the file again hands back so that the same bytes are not sent twice.
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// Gets the size of the file in bytes.
    /// </summary>
    public required long Size { get; init; }

    /// <summary>
    /// Gets the whole content of the file, or <see langword="null" /> when it is still what the client said it has.
    /// </summary>
    public ReadOnlyMemory<byte>? Data { get; init; }
}
