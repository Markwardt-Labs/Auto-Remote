namespace Markwardt.AutoRemote;

/// <summary>
/// Who the server took a guest connection for: the one workspace its key opens.
/// </summary>
public sealed record GuestIdentity
{
    /// <summary>
    /// Gets the workspace the key opens.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// Gets the name of the workspace.
    /// </summary>
    public required string WorkspaceName { get; init; }

    /// <summary>
    /// Gets the label of the key.
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// Gets what the key allows in a workspace tracked in simple mode.
    /// </summary>
    public GuestLevel Level { get; init; } = GuestLevel.Developer;

    /// <summary>
    /// Gets a value indicating whether its holder may make keys below that level.
    /// </summary>
    public bool CanInvite { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is public access, without a key.
    /// </summary>
    public bool IsPublic { get; init; }
}
