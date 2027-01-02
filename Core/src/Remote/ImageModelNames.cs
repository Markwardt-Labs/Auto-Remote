namespace Markwardt.AutoRemote;

/// <summary>
/// The checkpoints of a Stable Diffusion server that make the images the AI asks for.
/// </summary>
public sealed record ImageModelNames
{
    /// <summary>
    /// Gets the one for a quick image.
    /// </summary>
    public string Fast { get; init; } = string.Empty;

    /// <summary>
    /// Gets the one for a fine image.
    /// </summary>
    public string Strong { get; init; } = string.Empty;
}
