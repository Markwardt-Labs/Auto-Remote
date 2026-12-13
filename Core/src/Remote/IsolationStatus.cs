namespace Markwardt.AutoRemote;

/// <summary>
/// What a server can do about isolated workspaces, and the state of one workspace's machine.
/// </summary>
public sealed record IsolationStatus
{
    /// <summary>
    /// Gets a value indicating whether the server can run workspaces in virtual machines.
    /// </summary>
    public required bool Available { get; init; }

    /// <summary>
    /// Gets the notice for the user when <see cref="Available" /> is <see langword="false" />: what is missing and how to fix it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notice { get; init; }

    /// <summary>
    /// Gets a value indicating whether the workspace asked about is isolated.
    /// </summary>
    public bool IsIsolated { get; init; }

    /// <summary>
    /// Gets a value indicating whether guest keys can be created for the workspace asked about: it is isolated, or the server allows them without.
    /// </summary>
    public bool AllowsGuestKeys { get; init; }

    /// <summary>
    /// Gets the snapshots of the workspace's machine, oldest first; empty for a workspace that is not isolated.
    /// </summary>
    public IReadOnlyList<string> Snapshots { get; init; } = [];
}
