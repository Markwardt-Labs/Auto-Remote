namespace Markwardt.AutoRemote;

/// <summary>
/// A capability a worker offers, with the model that serves it.
/// </summary>
public sealed record SwarmCapability
{
    /// <summary>
    /// Gets the capability.
    /// </summary>
    public required AiCapability Capability { get; init; }

    /// <summary>
    /// Gets the local model of the worker for it.
    /// </summary>
    public required string Model { get; init; }
}
