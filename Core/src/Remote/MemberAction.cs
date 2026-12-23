namespace Markwardt.AutoRemote;

/// <summary>
/// What someone did to the access of another in a workspace tracked in managed mode.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MemberAction
{
    /// <summary>
    /// Approved a waiting account.
    /// </summary>
    Approved,

    /// <summary>
    /// Verified an account.
    /// </summary>
    Verified,

    /// <summary>
    /// Took the verification of an account away.
    /// </summary>
    Unverified,

    /// <summary>
    /// Gave an account another level.
    /// </summary>
    ChangedLevel,

    /// <summary>
    /// Deactivated an account.
    /// </summary>
    Deactivated,

    /// <summary>
    /// Let a deactivated account be used again.
    /// </summary>
    Reactivated,

    /// <summary>
    /// Deleted an account.
    /// </summary>
    Deleted,

    /// <summary>
    /// Made a link that sets a new password for an account.
    /// </summary>
    ResetPassword,

    /// <summary>
    /// Blocked someone without an account.
    /// </summary>
    Blocked,

    /// <summary>
    /// Lifted the block of someone without an account.
    /// </summary>
    Unblocked
}
