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
    /// Gets a value indicating whether the server knows who they are, by a guest key or as the owner, rather than by the name they typed.
    /// </summary>
    public bool IsVerified { get; init; }

    /// <summary>
    /// Gets what tells apart two unverified people of one name, or <see langword="null" /> for a verified one.
    /// </summary>
    public string? Tag { get; init; }
}
