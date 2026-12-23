namespace Markwardt.AutoRemote;

/// <summary>
/// Who the server took a connection that is not the owner's for: a guest key, an account or someone without one, in one workspace.
/// </summary>
public sealed record GuestIdentity
{
    /// <summary>
    /// Gets the workspace it reaches.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// Gets the name of the workspace.
    /// </summary>
    public required string WorkspaceName { get; init; }

    /// <summary>
    /// Gets the label of the key, the name of the account, or "Anonymous".
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// Gets what the connection may do.
    /// </summary>
    public GuestLevel Level { get; init; } = GuestLevel.Developer;

    /// <summary>
    /// Gets the account signed in to, or <see langword="null" /> for a guest key or someone without one.
    /// </summary>
    public Guid? AccountId { get; init; }

    /// <summary>
    /// Gets the email of the account.
    /// </summary>
    public string? Email { get; init; }

    /// <summary>
    /// Gets a value indicating whether the account is verified.
    /// </summary>
    public bool IsVerified { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is access without an account.
    /// </summary>
    public bool IsAnonymous { get; init; }

    /// <summary>
    /// Gets a value indicating whether someone signed in waits for approval and so is taken as anonymous meanwhile.
    /// </summary>
    public bool IsPending { get; init; }

    /// <summary>
    /// Gets a value indicating whether changes may be reported and commented on.
    /// </summary>
    public bool CanWrite { get; init; } = true;

    /// <summary>
    /// Gets the symbol that tells someone without an account apart, or <see langword="null" />.
    /// </summary>
    public int? Look { get; init; }
}
