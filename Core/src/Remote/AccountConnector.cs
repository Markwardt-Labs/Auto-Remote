namespace Markwardt.AutoRemote;

/// <summary>
/// A service linked to an account, which its AI can be given.
/// </summary>
public sealed record AccountConnector
{
    /// <summary>
    /// Gets the name of the service.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets whether it can be used as it is, or has to be connected again.
    /// </summary>
    public required bool IsUsable { get; init; }
}
