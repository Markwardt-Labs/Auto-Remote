namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a connection that is not the owner's may do.
/// </summary>
/// <param name="Level">Its level.</param>
/// <param name="IsAccount">Whether it signed in to an account.</param>
/// <param name="IsAnonymous">Whether it has neither an account nor a key.</param>
/// <param name="CanWrite">For one without an account, whether it may report and comment.</param>
internal sealed record GuestAccess(GuestLevel Level = GuestLevel.Developer, bool IsAccount = false, bool IsAnonymous = false, bool CanWrite = true);
