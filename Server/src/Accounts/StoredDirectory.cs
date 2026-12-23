namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The accounts, invite links and access settings of one workspace as they are stored.
/// </summary>
internal sealed class StoredDirectory
{
    /// <summary>
    /// Gets the workspace.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// Gets or sets who gets in without being invited.
    /// </summary>
    public AccountSettings Settings { get; set; } = new();

    /// <summary>
    /// Gets the accounts.
    /// </summary>
    public List<StoredAccount> Accounts { get; init; } = [];

    /// <summary>
    /// Gets the invite links.
    /// </summary>
    public List<StoredInvite> Invites { get; init; } = [];

    /// <summary>
    /// Gets who did what to whose access, the oldest first.
    /// </summary>
    public List<StoredMemberEvent> History { get; init; } = [];
}
