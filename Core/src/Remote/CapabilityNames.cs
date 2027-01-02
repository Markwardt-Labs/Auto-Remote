namespace Markwardt.AutoRemote;

/// <summary>
/// The local model an earlier release named for each capability.
/// </summary>
public sealed record CapabilityNames
{
    /// <summary>
    /// Gets the name for the fastest.
    /// </summary>
    public string Fast { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name for everyday work.
    /// </summary>
    public string Balanced { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name for hard work.
    /// </summary>
    public string Strong { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name for the hardest work.
    /// </summary>
    public string Max { get; init; } = string.Empty;
}
