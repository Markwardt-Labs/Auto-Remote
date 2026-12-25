namespace Markwardt.AutoRemote;

/// <summary>
/// The effort levels of the providers: what they are called where they are shown and which one is taken where the one wanted is not offered.
/// </summary>
public static class EffortLevels
{
    // Every level a provider is known to name, the weakest first.
    private static readonly string[] order = ["none", "minimal", "low", "medium", "high", "xhigh", "max", "ultra"];

    extension(string level)
    {
        /// <summary>
        /// Gets the name to show for the level.
        /// </summary>
        /// <returns>The name.</returns>
        public string EffortName() => level == "xhigh" ? "Extra High" : level.Length == 0 ? level : char.ToUpperInvariant(level[0]) + level[1..];
    }

    extension(IReadOnlyList<string> offered)
    {
        /// <summary>
        /// Gets the level taken where one is wanted: that one when it is offered, else the next one below it, else the lowest offered.
        /// </summary>
        /// <param name="wanted">The level wanted, or <see langword="null" /> for none.</param>
        /// <returns>The level, or <see langword="null" /> when none is wanted or the wanted one cannot be placed.</returns>
        public string? Nearest(string? wanted)
        {
            if (wanted is null || offered.Contains(wanted))
            {
                return wanted;
            }

            int rank = Array.IndexOf(order, wanted);

            if (rank < 0)
            {
                return null;
            }

            return offered.Where(level => Array.IndexOf(order, level) is >= 0 and int found && found < rank).MaxBy(level => Array.IndexOf(order, level))
                ?? offered.Where(level => Array.IndexOf(order, level) >= 0).MinBy(level => Array.IndexOf(order, level));
        }
    }
}
