namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a change is marked with as it is made.
/// </summary>
internal sealed record ChangeMarks
{
    /// <summary>
    /// Gets a value indicating whether it is marked complete once its work is done.
    /// </summary>
    public bool AutoComplete { get; init; }

    /// <summary>
    /// Gets a value indicating whether the owner of the server asked for that, which the merging of the owner's changes goes by.
    /// </summary>
    public bool AutoCompleteByOwner { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is merged once it is marked complete.
    /// </summary>
    public bool AutoMerge { get; init; }

    /// <summary>
    /// Gets the cycle that started it.
    /// </summary>
    public Guid? CycleId { get; init; }
}
