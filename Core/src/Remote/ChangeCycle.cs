namespace Markwardt.AutoRemote;

/// <summary>
/// A cycle that starts a new change with the same prompt time after time.
/// </summary>
public sealed record ChangeCycle
{
    /// <summary>
    /// Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets what it is set to do.
    /// </summary>
    public required CycleSettings Settings { get; init; }

    /// <summary>
    /// Gets how many changes it has started.
    /// </summary>
    public int Created { get; init; }

    /// <summary>
    /// Gets when the interval is next over.
    /// </summary>
    public DateTimeOffset? NextAt { get; init; }

    /// <summary>
    /// Gets when it ends, for one that ends at a time.
    /// </summary>
    public DateTimeOffset? EndsAt { get; init; }

    /// <summary>
    /// Gets a value indicating whether it starts nothing until it is resumed.
    /// </summary>
    public bool IsPaused { get; init; }

    /// <summary>
    /// Gets why it was paused, when a change could not be started.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets why it starts nothing although it is not paused, or <see langword="null" /> when nothing keeps it from doing so.
    /// </summary>
    public string? Holding { get; init; }
}
