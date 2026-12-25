namespace Markwardt.AutoRemote;

/// <summary>
/// A name for each capability of an image the AI asks for, such as the checkpoint of a Stable Diffusion server that makes it.
/// </summary>
public sealed record CapabilityNames
{
    /// <summary>
    /// Gets the name for a quick sketch.
    /// </summary>
    public string Fast { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name for an everyday image.
    /// </summary>
    public string Balanced { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name for a fine image.
    /// </summary>
    public string Strong { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name for the best image.
    /// </summary>
    public string Max { get; init; } = string.Empty;
}
