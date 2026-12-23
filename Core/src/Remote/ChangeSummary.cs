namespace Markwardt.AutoRemote;

/// <summary>
/// A change as the list of the tracker shows it.
/// </summary>
public sealed record ChangeSummary
{
    /// <summary>
    /// Gets the identifier of the change.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the side session that holds the change's own copy of the workspace, or <see langword="null" /> before the change is started and after it is merged.
    /// </summary>
    public Guid? SessionId { get; init; }

    /// <summary>
    /// Gets the title.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets where the change stands.
    /// </summary>
    public required ChangeStatus Status { get; init; }

    /// <summary>
    /// Gets who reported it.
    /// </summary>
    public required ChangePerson Reporter { get; init; }

    /// <summary>
    /// Gets when it was reported.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Gets how many comments its discussion has.
    /// </summary>
    public int Comments { get; init; }

    /// <summary>
    /// Gets whether it is marked complete, which its status does not tell while the AI works or is paused.
    /// </summary>
    public bool IsComplete { get; init; }
}
