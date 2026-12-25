namespace Markwardt.AutoRemote;

/// <summary>
/// One version of a model (<see cref="AiModel" />) and the effort levels it offers.
/// </summary>
public sealed record AiModelVersion
{
    /// <summary>
    /// Gets the version number, or <see langword="null" /> when it is not known.
    /// </summary>
    public string? Number { get; init; }

    /// <summary>
    /// Gets the effort levels, as the provider names them and the weakest first; none for a model without them.
    /// </summary>
    public IReadOnlyList<string> Efforts { get; init; } = [];

    /// <summary>
    /// Gets the level the provider uses when none is asked for, or <see langword="null" /> when it does not say.
    /// </summary>
    public string? DefaultEffort { get; init; }
}
