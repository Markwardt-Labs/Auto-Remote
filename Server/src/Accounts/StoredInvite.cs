namespace Markwardt.AutoRemote.Server;

/// <summary>
/// An invite link as it is stored. Its secret is kept, so that the link can be copied again.
/// </summary>
internal sealed class StoredInvite
{
    /// <summary>
    /// Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the secret of the link.
    /// </summary>
    public required string Token { get; init; }

    /// <summary>
    /// Gets or sets how many more accounts can be made with it, or <see langword="null" /> for any number.
    /// </summary>
    public int? Uses { get; set; }

    /// <summary>
    /// Gets or sets how many accounts were made with it.
    /// </summary>
    public int Used { get; set; }

    /// <summary>
    /// Gets or sets whether those accounts wait for approval.
    /// </summary>
    public InviteApproval Approval { get; set; }

    /// <summary>
    /// Gets when it was made.
    /// </summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Gets or sets when it stops working.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; set; }
}
