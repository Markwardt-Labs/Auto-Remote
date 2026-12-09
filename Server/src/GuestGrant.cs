namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a valid guest key lets a connection reach.
/// </summary>
/// <param name="KeyId">The identifier of the key.</param>
/// <param name="WorkspaceId">The one workspace the key opens.</param>
/// <param name="Label">The label of the key.</param>
internal sealed record GuestGrant(Guid KeyId, Guid WorkspaceId, string Label);
