namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One line of a history row's graph, from a lane at a height of the row to a lane at another height, with heights from the top of the row (0) to its bottom (1).
/// </summary>
/// <param name="FromLane">The lane the line starts in.</param>
/// <param name="FromY">The height the line starts at.</param>
/// <param name="ToLane">The lane the line ends in.</param>
/// <param name="ToY">The height the line ends at.</param>
/// <param name="Color">The index of the line's color.</param>
internal sealed record GitGraphLine(int FromLane, double FromY, int ToLane, double ToY, int Color);
