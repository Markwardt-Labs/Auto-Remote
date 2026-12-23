namespace Markwardt.AutoRemote;

/// <summary>
/// An account of a workspace tracked in managed mode, as listed.
/// </summary>
public sealed record MemberInfo
{
    /// <summary>
    /// Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the email, which signs in and which commits are made with once verified.
    /// </summary>
    public required string Email { get; init; }

    /// <summary>
    /// Gets what the account may do.
    /// </summary>
    public required GuestLevel Level { get; init; }

    /// <summary>
    /// Gets a value indicating whether it waits to be approved before it can be used.
    /// </summary>
    public bool IsPending { get; init; }

    /// <summary>
    /// Gets a value indicating whether it was deactivated.
    /// </summary>
    public bool IsDeactivated { get; init; }

    /// <summary>
    /// Gets a value indicating whether a Manager or above confirmed that the person is who they say.
    /// </summary>
    public bool IsVerified { get; init; }

    /// <summary>
    /// Gets when the account was made.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Gets when it was last used, or <see langword="null" /> if never.
    /// </summary>
    public DateTimeOffset? LastUsedAt { get; init; }

    /// <summary>
    /// Gets a value indicating whether whoever asked for the list is above it and so may change it.
    /// </summary>
    public bool CanManage { get; init; }
}
