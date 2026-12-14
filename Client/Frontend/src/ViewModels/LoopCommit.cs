namespace Markwardt.AutoRemote.Client;

/// <summary>
/// When the changes of a prompt that is repeated are committed.
/// </summary>
internal enum LoopCommit
{
    /// <summary>
    /// They are left uncommitted.
    /// </summary>
    Never,

    /// <summary>
    /// Once, when the loop ends.
    /// </summary>
    AtEnd,

    /// <summary>
    /// After each run.
    /// </summary>
    EachRound
}

/// <summary>
/// Reads and writes when a loop commits, which its settings hold as two choices.
/// </summary>
internal static class LoopCommitExtensions
{
    extension(LoopSettings settings)
    {
        /// <summary>
        /// Gets when the loop commits.
        /// </summary>
        public LoopCommit Commit => !settings.AutoCommit ? LoopCommit.Never : settings.CommitAtEnd ? LoopCommit.AtEnd : LoopCommit.EachRound;

        /// <summary>
        /// Gives the settings of a loop that commits as chosen.
        /// </summary>
        /// <param name="commit">When it commits.</param>
        /// <returns>The settings.</returns>
        public LoopSettings Committing(LoopCommit commit) => settings with { AutoCommit = commit != LoopCommit.Never, CommitAtEnd = commit == LoopCommit.AtEnd };
    }
}
