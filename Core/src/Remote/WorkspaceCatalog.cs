namespace Markwardt.AutoRemote;

/// <summary>
/// Everything the server knows about how workspaces are organized: the groups and the workspaces.
/// </summary>
public sealed record WorkspaceCatalog
{
    /// <summary>
    /// Gets the groups in their custom order, which applies among the groups sharing a parent.
    /// </summary>
    public required IReadOnlyList<WorkspaceGroup> Groups { get; init; }

    /// <summary>
    /// Gets the workspaces, whose order means nothing: clients sort them.
    /// </summary>
    public required IReadOnlyList<WorkspaceInfo> Workspaces { get; init; }

    /// <summary>
    /// Gets a value indicating whether the server's system cannot fully sandbox an AI, which every client warns of where a sandbox is turned on.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSandboxPartial { get; init; }

    /// <summary>
    /// Gets a value indicating whether the guest key the catalog is sent to may not merge pending changes, so that its client leaves merging out.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsMergeDenied { get; init; }

    /// <summary>
    /// Gets the side sessions of all workspaces in the order they were made. They are not among <see cref="Workspaces" />; <see cref="Busy" />, <see cref="Looping" /> and <see cref="Queued" /> cover them too.
    /// </summary>
    public IReadOnlyList<WorkspaceInfo> Sessions { get; init; } = [];

    /// <summary>
    /// Gets the identifiers of the workspaces a loop of the AI runs in right now; later changes arrive as <see cref="RemoteEventKind.LoopChanged" /> events.
    /// </summary>
    public IReadOnlyList<Guid> Looping { get; init; } = [];

    /// <summary>
    /// Gets the identifiers of the workspaces in any state but <see cref="WorkspaceState.Ready" /> right now; later changes arrive as <see cref="RemoteEventKind.StateChanged" /> events.
    /// </summary>
    public IReadOnlyList<Guid> Busy { get; init; } = [];

    /// <summary>
    /// Gets the identifiers of the workspaces with work waiting for the local AI right now; later changes arrive as <see cref="RemoteEventKind.QueueChanged" /> events.
    /// </summary>
    public IReadOnlyList<Guid> Queued { get; init; } = [];

    /// <summary>
    /// Gets the workspaces whose AI finished working and that no client has had on screen since, the one that finished last first; later changes arrive as <see cref="RemoteEventKind.FinishedChanged" /> events.
    /// </summary>
    public IReadOnlyList<FinishedWorkspace> Finished { get; init; } = [];

    /// <summary>
    /// Gets the workspaces that run a task another server delegated.
    /// </summary>
    public IReadOnlyList<WorkspaceDelegation> Delegations { get; init; } = [];
}
