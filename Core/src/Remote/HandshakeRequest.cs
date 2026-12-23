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
    /// Gets the link name of the one workspace the web client's address names. A guest key is then only taken for that workspace. With an empty access key and no guest key it asks for an account or for access without one, or, with nothing below but <see cref="Invite" />, only what the link offers.
    /// </summary>
    public string? Link { get; init; }

    /// <summary>
    /// Gets the secret of a session that signing in gave, which signs in again.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    /// Gets the email of the account to sign in to, or to make.
    /// </summary>
    public string? Email { get; init; }

    /// <summary>
    /// Gets the password of the account, or the one to set.
    /// </summary>
    public string? Password { get; init; }

    /// <summary>
    /// Gets the name of the account to make; with it the request makes one.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the secret of the invite link the account is made through.
    /// </summary>
    public string? Invite { get; init; }

    /// <summary>
    /// Gets the secret of a password reset link, which sets <see cref="Password" />.
    /// </summary>
    public string? Reset { get; init; }

    /// <summary>
    /// Gets the secret their client made up and keeps, by which someone without an account is known again.
    /// </summary>
    public string? Visitor { get; init; }
}
