namespace Markwardt.AutoRemote;

/// <summary>
/// Someone without an account who can no longer write in the tracker of a workspace.
/// </summary>
public sealed record BlockedVisitor
{
    /// <summary>
    /// Gets the identifier by which the block is lifted.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the symbol that tells them from others.
    /// </summary>
    public required int Look { get; init; }

    /// <summary>
    /// Gets when they were blocked.
    /// </summary>
    public required DateTimeOffset BlockedAt { get; init; }
}
