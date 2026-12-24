namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A change cycle as it is kept with its workspace.
/// </summary>
internal sealed record StoredCycle
{
    /// <summary>
    /// Gets the cycle as clients are told of it.
    /// </summary>
    public required ChangeCycle Cycle { get; init; }

    /// <summary>
    /// Gets who made it, who is the author of the changes it starts.
    /// </summary>
    public required Contributor Author { get; init; }

    /// <summary>
    /// Gets a value indicating whether the owner of the server made it.
    /// </summary>
    public bool ByOwner { get; init; }

    /// <summary>
    /// Gets the title of its first change, which the later ones are numbered after.
    /// </summary>
    public string? Title { get; init; }
}
