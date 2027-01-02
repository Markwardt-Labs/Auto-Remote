namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Tells apart what a failure of the AI means for the work it ended.
/// </summary>
internal static class PromptFailureKindExtensions
{
    extension(PromptFailureKind? kind)
    {
        /// <summary>
        /// Gets a value indicating whether the AI cannot run for now: an outage, a usage limit, being signed out, or a tool or service that cannot be reached.
        /// </summary>
        public bool IsPassing => kind is PromptFailureKind.UsageLimit or PromptFailureKind.RateLimit or PromptFailureKind.Authentication or PromptFailureKind.Overloaded or PromptFailureKind.Connection or PromptFailureKind.ToolMissing;

        /// <summary>
        /// Gets a value indicating whether a usage limit of the AI service was reached.
        /// </summary>
        public bool IsLimit => kind == PromptFailureKind.UsageLimit;
    }
}
