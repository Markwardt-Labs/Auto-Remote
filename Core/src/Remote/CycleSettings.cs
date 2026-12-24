namespace Markwardt.AutoRemote;

/// <summary>
/// What a change cycle is set to do: the changes it starts, when it starts them and what becomes of them.
/// </summary>
public sealed record CycleSettings
{
    /// <summary>
    /// Gets the prompt every change is started with, how long to wait between changes and what ends the cycle.
    /// </summary>
    public required LoopSettings Repeat { get; init; }

    /// <summary>
    /// Gets how many changes of the cycle are kept being worked on; with fewer, one is started without waiting.
    /// </summary>
    public int MinWorking { get; init; }

    /// <summary>
    /// Gets how many changes of the cycle can be worked on at once, or <see langword="null" /> for any number.
    /// </summary>
    public int? MaxWorking { get; init; }

    /// <summary>
    /// Gets how many changes of the cycle are kept complete or on their way to it; with fewer, one is started without waiting.
    /// </summary>
    public int MinCompleted { get; init; }

    /// <summary>
    /// Gets how many changes of the cycle can wait complete to be merged, or <see langword="null" /> for any number.
    /// </summary>
    public int? MaxCompleted { get; init; }

    /// <summary>
    /// Gets a value indicating whether its changes are marked complete once their work is done.
    /// </summary>
    public bool AutoComplete { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether its changes are merged once they are marked complete.
    /// </summary>
    public bool AutoMerge { get; init; }
}
