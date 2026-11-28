namespace Markwardt.AutoRemote;

/// <summary>
/// A workspace whose AI finished working and that no client has had on screen since.
/// </summary>
public sealed record FinishedWorkspace
{
    /// <summary>
    /// Gets the identifier of the workspace; work of its side sessions counts as its own.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// Gets when it finished.
    /// </summary>
    public required DateTimeOffset At { get; init; }
}
