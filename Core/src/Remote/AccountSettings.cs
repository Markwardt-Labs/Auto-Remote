namespace Markwardt.AutoRemote;

/// <summary>
/// Who gets into a workspace tracked in managed mode without being invited, and what has to be approved.
/// </summary>
public sealed record AccountSettings
{
    /// <summary>
    /// Gets what someone without an account may do.
    /// </summary>
    public AnonymousAccess Anonymous { get; init; }

    /// <summary>
    /// Gets a value indicating whether anyone may make an account on the workspace's page.
    /// </summary>
    public bool SignUp { get; init; }

    /// <summary>
    /// Gets a value indicating whether an account made on the workspace's page waits for approval.
    /// </summary>
    public bool ApproveSignUps { get; init; }

    /// <summary>
    /// Gets a value indicating whether an account made through an invite link waits for approval, unless the invite says otherwise.
    /// </summary>
    public bool ApproveInvited { get; init; }
}
