namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a valid guest key lets a connection reach.
/// </summary>
/// <param name="KeyId">The identifier of the key.</param>
/// <param name="WorkspaceId">The one workspace the key opens.</param>
/// <param name="Label">The label of the key, or the name someone gave on coming through public access.</param>
/// <param name="Email">The email that commits of the guest\'s work are made with.</param>
/// <param name="Visitor">For public access, what tells the person apart from others; <see langword="null" /> for a guest key.</param>
/// <param name="Address">For public access, where the person connects from.</param>
internal sealed record GuestGrant(Guid KeyId, Guid WorkspaceId, string Label, string Email, string? Visitor = null, IPAddress? Address = null);
