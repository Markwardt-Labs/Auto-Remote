namespace Markwardt.AutoRemote;

/// <summary>
/// The first line a client sends after connecting, proving it knows the server's access key.
/// </summary>
public sealed record HandshakeRequest
{
    /// <summary>
    /// Gets the access key the client was configured with.
    /// </summary>
    public required string AccessKey { get; init; }

    /// <summary>
    /// Gets whether the client is a paired server, which sends no key: it proves who it is with signed messages and may only exchange those.
    /// </summary>
    public bool? Peer { get; init; }
}
