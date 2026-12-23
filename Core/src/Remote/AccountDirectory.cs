namespace Markwardt.AutoRemote;

/// <summary>
/// The accounts of a workspace tracked in managed mode, its invite links and who else gets in.
/// </summary>
public sealed record AccountDirectory
{
    /// <summary>
    /// Gets the accounts, those waiting for approval first.
    /// </summary>
    public required IReadOnlyList<MemberInfo> Members { get; init; }

    /// <summary>
    /// Gets the invite links that still work, the newest first.
    /// </summary>
    public required IReadOnlyList<InviteInfo> Invites { get; init; }

    /// <summary>
    /// Gets who else gets in.
    /// </summary>
    public required AccountSettings Settings { get; init; }
}
