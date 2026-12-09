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
}
