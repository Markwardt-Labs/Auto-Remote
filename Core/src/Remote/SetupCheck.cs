namespace Markwardt.AutoRemote;

/// <summary>
/// One thing isolated workspaces need on the server's computer, and whether it is there.
/// </summary>
public sealed record SetupCheck
{
    /// <summary>
    /// Gets the name of the requirement.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether the requirement is met.
    /// </summary>
    public required bool IsMet { get; init; }

    /// <summary>
    /// Gets what is wrong or what was found, or <see langword="null" /> when there is nothing to add.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Detail { get; init; }
}
