namespace Markwardt.AutoRemote;

/// <summary>
/// The server's answer to a <see cref="HandshakeRequest" />; the server closes the connection after a rejection.
/// </summary>
public sealed record HandshakeResponse
{
    /// <summary>
    /// Gets a value indicating whether the access key was correct and requests may follow.
    /// </summary>
    public required bool Accepted { get; init; }

    /// <summary>
    /// Gets the version of the server, sent only with an acceptance; it is <see langword="null" /> from a server that predates the update system.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    /// Gets who the server took the connection for when a guest key was accepted, or <see langword="null" /> for the owner.
    /// </summary>
    public GuestIdentity? Guest { get; init; }

    /// <summary>
    /// Gets why the connection was refused, when there is more to say than that the key is wrong.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Gets a value indicating whether the workspace asked about by its link name is open to the public; sent only when it is, to a client that asked without giving a name.
    /// </summary>
    public bool? IsPublic { get; init; }
}
