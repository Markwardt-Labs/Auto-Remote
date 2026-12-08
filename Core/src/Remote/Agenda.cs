namespace Markwardt.AutoRemote;

/// <summary>
/// What a workspace is going to run by itself, in order, and why it waits.
/// </summary>
public sealed record Agenda
{
    /// <summary>
    /// Gets the items in the order they run.
    /// </summary>
    public IReadOnlyList<AgendaItem> Items { get; init; } = [];

    /// <summary>
    /// Gets the one line that says what the workspace waits for, or <see langword="null" /> when there is nothing to explain.
    /// </summary>
    public string? Status { get; init; }

    /// <summary>
    /// Gets a value indicating whether the work that runs by itself is held until resumed, since the user stopped it or an error paused it.
    /// </summary>
    public bool IsStopped { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user paused the workspace, which holds the work that runs by itself like a stop until it is resumed.
    /// </summary>
    public bool IsPaused { get; init; }

    /// <summary>
    /// Gets the error that paused the work, or <see langword="null" /> when no error did.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets a value indicating whether more work is to come without anyone asking for it, not counting the runs of a loop.
    /// </summary>
    [JsonIgnore]
    public bool IsPending => !IsStopped && Items.Any(item => item.Kind != AgendaKind.Loop);
}
