namespace Markwardt.AutoRemote;

/// <summary>
/// Whether the accounts made through an invite link wait for approval.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InviteApproval
{
    /// <summary>
    /// As the workspace has it for invite links.
    /// </summary>
    Default,

    /// <summary>
    /// They wait for approval.
    /// </summary>
    Required,

    /// <summary>
    /// They can be used at once.
    /// </summary>
    NotRequired
}
