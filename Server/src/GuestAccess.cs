namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a guest connection may do right now, which is read for every request since the owner can change it at any time.
/// </summary>
/// <param name="Level">The level of the key, or <see cref="GuestLevel.Reporter" /> for public access.</param>
/// <param name="IsManaged">Whether the workspace is tracked in managed mode, the only one in which levels give more than a guest has.</param>
internal sealed record GuestAccess(GuestLevel Level = GuestLevel.Developer, bool IsManaged = false);
