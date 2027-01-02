namespace Markwardt.AutoRemote;

/// <summary>
/// The place of a workspace's work in the line for the local AI.
/// </summary>
public sealed record QueueStatus
{
    /// <summary>
    /// Gets how many works are in line up to and including this one.
    /// </summary>
    public required int Position { get; init; }
}
