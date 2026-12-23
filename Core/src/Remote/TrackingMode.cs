namespace Markwardt.AutoRemote;

/// <summary>
/// How the history of a workspace's files is tracked and who manages it.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TrackingMode
{
    /// <summary>
    /// Nothing is tracked: the workspace has no git repository to show or drive, and clients show no history or version controls.
    /// </summary>
    None,

    /// <summary>
    /// The repository is shown and driven as it is: history, commits, branches, remotes and side sessions.
    /// </summary>
    Full,

    /// <summary>
    /// The server manages git and sessions: the user works in changes, each a branch with a session of its own, and sees only the history of the changes that were merged.
    /// </summary>
    Managed
}
