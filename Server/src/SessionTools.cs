namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Offers the server's own tools to the AI of a workspace's session, as far as the workspace allows them.
/// </summary>
internal interface ISessionTools
{
    /// <summary>
    /// Adds the tools the workspace may use to its session, or takes them away; a session that already has what it should is left alone. A change applies from the session's next prompt.
    /// </summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="session">Its session.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once done.</returns>
    Task Offer(WorkspaceInfo workspace, IPromptSession session, CancellationToken cancellation);
}
