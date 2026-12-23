namespace Markwardt.AutoRemote.Server;

/// <summary>
/// An account of a workspace tracked in managed mode, as it is now.
/// </summary>
/// <param name="Id">The identifier.</param>
/// <param name="WorkspaceId">The one workspace it is of.</param>
/// <param name="Name">The name.</param>
/// <param name="Email">The email.</param>
/// <param name="Level">What it may do.</param>
/// <param name="IsPending">Whether it waits for approval.</param>
/// <param name="IsDeactivated">Whether it was deactivated.</param>
/// <param name="IsVerified">Whether a Manager or above confirmed who it is.</param>
internal sealed record Account(Guid Id, Guid WorkspaceId, string Name, string Email, GuestLevel Level, bool IsPending, bool IsDeactivated, bool IsVerified);
