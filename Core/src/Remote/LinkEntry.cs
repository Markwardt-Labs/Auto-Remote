namespace Markwardt.AutoRemote;

/// <summary>
/// What a workspace link offers someone who holds nothing for it, which is the same for a wrong name as for a closed workspace.
/// </summary>
public sealed record LinkEntry
{
    /// <summary>
    /// Gets what can be done without an account.
    /// </summary>
    public AnonymousAccess Anonymous { get; init; }

    /// <summary>
    /// Gets a value indicating whether an account can be made: anyone may, or the invite the link holds still works.
    /// </summary>
    public bool SignUp { get; init; }

    /// <summary>
    /// Gets a value indicating whether the link holds an invite that no longer works.
    /// </summary>
    public bool IsInviteSpent { get; init; }
}
