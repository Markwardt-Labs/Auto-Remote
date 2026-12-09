namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A server the client keeps a connection to, as saved between runs.
/// </summary>
internal sealed record SavedServer
{
    /// <summary>
    /// Gets the identifier that keeps the server the same when it is renamed or its address changes.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the name the user sees for the server.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets where and how the server is reached.
    /// </summary>
    public required ConnectionSettings Connection { get; init; }
}
