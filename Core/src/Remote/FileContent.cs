namespace Markwardt.AutoRemote;

/// <summary>
/// The content of a file inside a workspace's folder: its text, or its picture when it is an image file.
/// </summary>
public sealed record FileContent
{
    /// <summary>
    /// Gets the file's path relative to the workspace folder.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the file text, cut short when the file is large; empty for an image file.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="Text" /> is only the start of the file.
    /// </summary>
    public bool Truncated { get; init; }

    /// <summary>
    /// Gets the picture of an image file, or <see langword="null" /> for a text file.
    /// </summary>
    public FileImage? Image { get; init; }
}
