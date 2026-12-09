namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Everything the client remembers about its servers.
/// </summary>
internal sealed record ClientSettings
{
    /// <summary>
    /// Gets the servers, in the order they are listed.
    /// </summary>
    public IReadOnlyList<SavedServer> Servers { get; init; } = [];

    /// <summary>
    /// Gets the server that was showing when the client was last used, or <see langword="null" /> for none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? Selected { get; init; }
}
