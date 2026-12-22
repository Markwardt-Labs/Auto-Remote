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

    /// <summary>
    /// Gets the guest key of a guest, who then sends an empty access key and may only reach the one workspace the key opens.
    /// </summary>
    public string? GuestKey { get; init; }

    /// <summary>
    /// Gets the workspace whose tracker someone opens through public access, who then sends an empty access key.
    /// </summary>
    public Guid? PublicWorkspace { get; init; }

    /// <summary>
    /// Gets the name they go by.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the secret their client made up and keeps, by which they are known again.
    /// </summary>
    public string? Visitor { get; init; }
}
