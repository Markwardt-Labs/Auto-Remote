namespace Markwardt.AutoRemote;

/// <summary>
/// What an invite link allows, as whoever makes or changes it chooses.
/// </summary>
public sealed record InviteSettings
{
    /// <summary>
    /// Gets how many more accounts can be made with the link, or <see langword="null" /> for any number.
    /// </summary>
    public int? Uses { get; init; }

    /// <summary>
    /// Gets whether those accounts wait for approval.
    /// </summary>
    public InviteApproval Approval { get; init; }

    /// <summary>
    /// Gets when the link stops working, or <see langword="null" /> for never.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; init; }
}
