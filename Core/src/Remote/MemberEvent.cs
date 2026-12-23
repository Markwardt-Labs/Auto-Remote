namespace Markwardt.AutoRemote;

/// <summary>
/// One entry of the history of who did what to whose access.
/// </summary>
public sealed record MemberEvent
{
    /// <summary>
    /// Gets when it was done.
    /// </summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// Gets who did it.
    /// </summary>
    public required ChangePerson Actor { get; init; }

    /// <summary>
    /// Gets what was done.
    /// </summary>
    public required MemberAction Action { get; init; }

    /// <summary>
    /// Gets who it was done to.
    /// </summary>
    public required ChangePerson Target { get; init; }

    /// <summary>
    /// Gets the level that was given, for a change of level.
    /// </summary>
    public GuestLevel? Level { get; init; }
}
