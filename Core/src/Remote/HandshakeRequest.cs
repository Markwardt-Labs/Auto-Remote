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
    /// Gets the guest key of a guest, who then sends an empty access key and may only reach the one workspace the key opens.
    /// </summary>
    public string? GuestKey { get; init; }

    /// <summary>
    /// Gets the link name of the one workspace the web client's address names. A guest key is then only taken for that workspace. With an empty access key and no guest key it asks for public access, or with no <see cref="Name" /> and <see cref="Visitor" /> only whether there is any.
    /// </summary>
    public string? Link { get; init; }

    /// <summary>
    /// Gets the name they go by.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the secret their client made up and keeps, by which they are known again.
    /// </summary>
    public string? Visitor { get; init; }
}
