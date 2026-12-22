namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a guest connection may do right now, which is read for every request since the owner can change it at any time.
/// </summary>
/// <param name="Level">The level of the key, or <see cref="GuestLevel.Reporter" /> for public access.</param>
/// <param name="CanInvite">Whether the holder may make keys below that level.</param>
/// <param name="IsSimple">Whether the workspace is tracked in simple mode, the only one in which levels give more than a guest has.</param>
internal sealed record GuestAccess(GuestLevel Level = GuestLevel.Developer, bool CanInvite = false, bool IsSimple = false);
