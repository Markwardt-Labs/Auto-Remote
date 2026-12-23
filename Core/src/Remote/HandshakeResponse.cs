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
    /// Gets who the server took the connection for when the connection is not the owner's, or <see langword="null" />.
    /// </summary>
    public GuestIdentity? Guest { get; init; }

    /// <summary>
    /// Gets why the connection was refused, when there is more to say than that the key is wrong.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Gets the secret of the session made by signing in, signing up or resetting a password, which the client keeps to connect again.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    /// Gets a value indicating whether the account waits for approval.
    /// </summary>
    public bool? IsPending { get; init; }

    /// <summary>
    /// Gets what the link offers, sent to a client that only asked.
    /// </summary>
    public LinkEntry? Entry { get; init; }
}
