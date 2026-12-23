namespace Markwardt.AutoRemote.Server;

/// <summary>
/// An account as it is stored.
/// </summary>
internal sealed class StoredAccount
{
    /// <summary>
    /// Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the email.
    /// </summary>
    public required string Email { get; set; }

    /// <summary>
    /// Gets or sets what <see cref="IPasswordHasher" /> made of the password.
    /// </summary>
    public required string Password { get; set; }

    /// <summary>
    /// Gets or sets what the account may do.
    /// </summary>
    public GuestLevel Level { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it waits for approval.
    /// </summary>
    public bool IsPending { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it was deactivated.
    /// </summary>
    public bool IsDeactivated { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it was verified.
    /// </summary>
    public bool IsVerified { get; set; }

    /// <summary>
    /// Gets when it was made.
    /// </summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Gets or sets when it was last used.
    /// </summary>
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>
    /// Gets the browsers signed in to it.
    /// </summary>
    public List<StoredSession> Sessions { get; init; } = [];

    /// <summary>
    /// Gets or sets the hash of the secret of its password reset link.
    /// </summary>
    public string? Reset { get; set; }

    /// <summary>
    /// Gets or sets when the password reset link stops working.
    /// </summary>
    public DateTimeOffset? ResetExpiresAt { get; set; }
}
