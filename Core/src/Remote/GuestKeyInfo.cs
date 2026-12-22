namespace Markwardt.AutoRemote;

/// <summary>
/// A guest key of a workspace as its owner sees it; the secret is never part of it.
/// </summary>
public sealed record GuestKeyInfo
{
    /// <summary>
    /// Gets the identifier of the key.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the workspace the key opens.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// Gets the email that commits of the guest's work are made with.
    /// </summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name of who the key is for, which commits of their work are made with.
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// Gets when the key was created.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Gets when the key stops working, or <see langword="null" /> when it does not expire.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>
    /// Gets how many connections were made with the key.
    /// </summary>
    public int Uses { get; init; }

    /// <summary>
    /// Gets when a guest last connected with the key, or <see langword="null" /> if none did.
    /// </summary>
    public DateTimeOffset? LastUsedAt { get; init; }

    /// <summary>
    /// Gets a value indicating whether the key was revoked.
    /// </summary>
    public bool IsRevoked { get; init; }

    /// <summary>
    /// Gets how many guests are connected with the key now.
    /// </summary>
    public int Connections { get; init; }

    /// <summary>
    /// Gets a value indicating whether guests of this key may merge pending changes of a workspace tracked in simple mode, which its level says.
    /// </summary>
    public bool CanMerge { get; init; }

    /// <summary>
    /// Gets what the key allows in a workspace tracked in simple mode.
    /// </summary>
    public GuestLevel Level { get; init; } = GuestLevel.Developer;

    /// <summary>
    /// Gets a value indicating whether its holder may make keys below that level.
    /// </summary>
    public bool CanInvite { get; init; }

    /// <summary>
    /// Gets the key whose holder made this one, or <see langword="null" /> for the owner's.
    /// </summary>
    public Guid? CreatedBy { get; init; }
}
