namespace Markwardt.AutoRemote;

/// <summary>
/// The tracker of a workspace.
/// </summary>
public sealed record TrackerBoard
{
    /// <summary>
    /// Gets the name of the workspace.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the name the workspace is opened by in the addresses of the web client.
    /// </summary>
    public string? LinkName { get; init; }

    /// <summary>
    /// Gets the changes, the newest first.
    /// </summary>
    public required IReadOnlyList<ChangeSummary> Changes { get; init; }

    /// <summary>
    /// Gets a value indicating whether anyone who has the link may read the tracker, report changes and comment.
    /// </summary>
    public bool IsPublic { get; init; }
}
