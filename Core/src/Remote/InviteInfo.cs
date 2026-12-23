namespace Markwardt.AutoRemote;

/// <summary>
/// An invite link that still works, as listed.
/// </summary>
public sealed record InviteInfo
{
    /// <summary>
    /// Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the secret of the link, which follows the workspace's address.
    /// </summary>
    public required string Token { get; init; }

    /// <summary>
    /// Gets how many more accounts can be made with it, or <see langword="null" /> for any number.
    /// </summary>
    public int? Uses { get; init; }

    /// <summary>
    /// Gets how many accounts were made with it.
    /// </summary>
    public int Used { get; init; }

    /// <summary>
    /// Gets whether those accounts wait for approval.
    /// </summary>
    public InviteApproval Approval { get; init; }

    /// <summary>
    /// Gets when it was made.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Gets when it stops working, or <see langword="null" /> for never.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; init; }
}
