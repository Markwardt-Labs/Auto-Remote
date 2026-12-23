namespace Markwardt.AutoRemote;

/// <summary>
/// Someone below <see cref="GuestLevel.Developer" /> who may be let edit the prepared prompts of a change.
/// </summary>
public sealed record ChangeCollaborator
{
    /// <summary>
    /// Gets the identifier by which access is given.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets who they are.
    /// </summary>
    public required ChangePerson Person { get; init; }

    /// <summary>
    /// Gets a value indicating whether they may edit every prepared prompt of the change.
    /// </summary>
    public bool HasAll { get; init; }

    /// <summary>
    /// Gets a value indicating whether they reported without an account, so that nothing can be given to them beyond what reporting the change gave.
    /// </summary>
    public bool IsAnonymous { get; init; }

    /// <summary>
    /// Gets the identifier of the prepared prompt that reporting the change lets them edit, or <see langword="null" />.
    /// </summary>
    public Guid? OwnPromptId { get; init; }
}
