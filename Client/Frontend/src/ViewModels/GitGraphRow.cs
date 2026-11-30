namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The graph drawn beside one commit of the history: its node and the lines of the branches passing through its row.
/// </summary>
internal sealed record GitGraphRow
{
    /// <summary>
    /// Gets the lane of the commit's node.
    /// </summary>
    public required int Lane { get; init; }

    /// <summary>
    /// Gets the index of the node's color.
    /// </summary>
    public required int Color { get; init; }

    /// <summary>
    /// Gets the lines inside the row.
    /// </summary>
    public required IReadOnlyList<GitGraphLine> Lines { get; init; }

    /// <summary>
    /// Gets the lanes, with their color, that carry on below the row.
    /// </summary>
    public required IReadOnlyList<(int Lane, int Color)> Continuing { get; init; }
}
