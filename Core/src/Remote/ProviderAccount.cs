namespace Markwardt.AutoRemote;

/// <summary>
/// An account of a provider that the server keeps: one it signs in to in a folder of its own, or what is set for the sign-in of the server's computer.
/// </summary>
public sealed record ProviderAccount
{
    /// <summary>
    /// Gets the provider.
    /// </summary>
    public required AiService Service { get; init; }

    /// <summary>
    /// Gets the identifier of the account, empty for the sign-in of the server's computer.
    /// </summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// Gets what the account is called, empty for the sign-in of the server's computer.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets the names of the services linked to the account that its workspaces are given.
    /// </summary>
    public IReadOnlyList<string> Connectors { get; init; } = [];
}
