namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A browser signed in to an account.
/// </summary>
internal sealed class StoredSession
{
    /// <summary>
    /// Gets the hash of its secret.
    /// </summary>
    public required string Hash { get; init; }

    /// <summary>
    /// Gets or sets when it last connected.
    /// </summary>
    public DateTimeOffset LastUsedAt { get; set; }
}
