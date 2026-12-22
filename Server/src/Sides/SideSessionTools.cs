namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The tool with which a workspace's AI confirms that it brought a side session in. Every workspace has it, since tools cannot be added to work that is running.
/// </summary>
/// <param name="integrations">Gives the integrations, which are made after the tools.</param>
internal sealed class SideSessionTools(Func<ISideIntegrations> integrations) : ISessionTools
{
    private readonly ConcurrentDictionary<Guid, PromptTool> made = new();

    private readonly string finishName = "finish_integration";

    /// <inheritdoc />
    public Task Offer(WorkspaceInfo workspace, IPromptSession session, CancellationToken cancellation)
    {
        // The same tool is offered every time, so a session that already serves it does not restart its process.
        PromptTool wanted = made.GetOrAdd(workspace.Id, Finish);
        IList<PromptTool> offered = session.Transient.Tools;

        foreach (PromptTool other in offered.Where(tool => tool.Name == finishName && !ReferenceEquals(tool, wanted)).ToList())
        {
            offered.Remove(other);
        }

        if (!offered.Contains(wanted))
        {
            offered.Add(wanted);
        }

        return Task.CompletedTask;
    }

    private PromptTool Finish(Guid mainId)
        => PromptTool.Create<FinishIntegrationInput, string>(finishName, "Confirms that you brought something into this workspace, once all of its changes and intent are brought over: a side session, which is then removed for good. Only use it for a request to bring something in, with an integration id the request gave.", (input, _) => integrations().Finish(mainId, input.IntegrationId ?? string.Empty));
}
