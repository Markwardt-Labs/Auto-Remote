namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One requirement of isolated workspaces as the setup section lists it.
/// </summary>
/// <param name="check">The requirement.</param>
internal sealed class SetupCheckRow(SetupCheck check)
{
    /// <summary>
    /// Gets the name of the requirement.
    /// </summary>
    public string Name => check.Name;

    /// <summary>
    /// Gets a value indicating whether it is met.
    /// </summary>
    public bool IsMet => check.IsMet;

    /// <summary>
    /// Gets the mark and the name or what is wrong with it.
    /// </summary>
    public string Summary => $"{(check.IsMet ? "✓" : "✗")} {check.Name}{(check.Detail is { } detail ? $": {detail}" : string.Empty)}";
}
