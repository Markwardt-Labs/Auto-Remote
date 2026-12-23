namespace Markwardt.AutoRemote;

/// <summary>
/// Who reported, commented or prompted in the tracker.
/// </summary>
public sealed record ChangePerson
{
    /// <summary>
    /// Gets the name they go by.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is the owner or a verified account, which shows a checkmark.
    /// </summary>
    public bool IsVerified { get; init; }

    /// <summary>
    /// Gets the symbol that tells someone without an account from others, or <see langword="null" /> for anyone else.
    /// </summary>
    public int? Look { get; init; }
}
