namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Reads and sets the model, version and effort of a session as Auto Remote names them.
/// </summary>
internal static class PromptSessionConfigurationExtensions
{
    extension(RunChoice run)
    {
        /// <summary>
        /// Gets the model and version the choice names for Live AI, or <see langword="null" /> when it names no model.
        /// </summary>
        public PromptModelTarget? Target => run.Model is { } model ? PromptModelTarget.Named(model, run.Version) : null;

        /// <summary>
        /// Gets the effort the choice names for Live AI, or <see langword="null" /> when it names none.
        /// </summary>
        public PromptEffortTarget? EffortTarget => run.Effort is { } effort ? PromptEffortTarget.Named(effort) : null;
    }

    extension(IPromptSessionConfiguration configuration)
    {
        /// <summary>
        /// Gets what the session names to run. A part that it leaves to Live AI, as a capability or a general effort, is not chosen.
        /// </summary>
        public RunChoice Choice => new() { Model = configuration.Model.Name, Version = configuration.Model.Version, Effort = configuration.Effort.Level };

        /// <summary>
        /// Sets what the session runs to what a choice names. A part that the choice does not name goes back to being left to Live AI.
        /// </summary>
        /// <param name="run">The choice.</param>
        public void Run(RunChoice run)
        {
            configuration.Model = run.Target ?? configuration.Model.Capability;
            configuration.Effort = run.EffortTarget ?? configuration.Effort.Effort ?? PromptEffort.High;
        }
    }
}
