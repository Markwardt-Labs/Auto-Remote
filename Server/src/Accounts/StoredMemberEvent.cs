namespace Markwardt.AutoRemote.Server;

/// <summary>
/// One entry of the history of who did what to whose access, as it is stored.
/// </summary>
/// <param name="Time">When it was done.</param>
/// <param name="ActorId">The account that did it, or <see langword="null" /> for the owner.</param>
/// <param name="ActorName">The name they went by then.</param>
/// <param name="Action">What was done.</param>
/// <param name="TargetId">The account it was done to, or <see langword="null" /> for someone without one.</param>
/// <param name="TargetName">The name they went by then.</param>
internal sealed record StoredMemberEvent(DateTimeOffset Time, Guid? ActorId, string ActorName, MemberAction Action, Guid? TargetId, string TargetName)
{
    /// <summary>
    /// Gets the symbol of a target without an account.
    /// </summary>
    public int? TargetLook { get; init; }

    /// <summary>
    /// Gets the level that was given, for a change of level.
    /// </summary>
    public GuestLevel? Level { get; init; }
}
