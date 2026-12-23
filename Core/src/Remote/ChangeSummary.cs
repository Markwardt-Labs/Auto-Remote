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

    /// <summary>
    /// Gets when something last happened to it, by which the list is ordered.
    /// </summary>
    public DateTimeOffset LastActivityAt { get; init; }

    /// <summary>
    /// Gets when there was last a comment, a reply of the AI or an end of it to tell those who follow it, or <see langword="null" /> when there was none.
    /// </summary>
    public DateTimeOffset? LastNewsAt { get; init; }

    /// <summary>
    /// Gets a value indicating whether who reads tracks it, which lists it before those they do not.
    /// </summary>
    public bool IsTracked { get; init; }

    /// <summary>
    /// Gets a value indicating whether who reads reported it or commented on it.
    /// </summary>
    public bool IsMine { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is theirs or tracked by them and has news they have not seen.
    /// </summary>
    public bool IsUnread { get; init; }
}
