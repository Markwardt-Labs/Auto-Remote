namespace Markwardt.AutoRemote;

/// <summary>
/// The AI provider of a workspace, one for each kind of setup Live AI offers. It is chosen when the workspace is made and never changes.
/// </summary>
[JsonConverter(typeof(AiServiceConverter))]
public enum AiService
{
    /// <summary>
    /// Claude Code.
    /// </summary>
    ClaudeCode,

    /// <summary>
    /// OpenAI Codex.
    /// </summary>
    Codex,

    /// <summary>
    /// GitHub Copilot.
    /// </summary>
    Copilot,

    /// <summary>
    /// Models on this machine or the network, run through OpenCode and a model server such as Ollama.
    /// </summary>
    Local
}

/// <summary>
/// Describes an <see cref="AiService" />.
/// </summary>
public static class AiServiceExtensions
{
    extension(AiService service)
    {
        /// <summary>
        /// Gets the name to show for the service.
        /// </summary>
        /// <returns>The name.</returns>
        public string Label() => service switch
        {
            AiService.Codex => "OpenAI Codex",
            AiService.Copilot => "GitHub Copilot",
            AiService.Local => "Local",
            _ => "Claude Code"
        };

        /// <summary>
        /// Gets the model that a capability of an earlier release stood for on the provider.
        /// </summary>
        /// <param name="capability">The capability: <c>Fast</c>, <c>Balanced</c>, <c>Strong</c> or <c>Max</c>.</param>
        /// <returns>The model, or <see langword="null" /> for local models, which were named for each capability by the user.</returns>
        public string? ModelOf(string capability) => (service, capability) switch
        {
            (AiService.ClaudeCode, "Fast") => "haiku",
            (AiService.ClaudeCode, "Balanced") => "sonnet",
            (AiService.ClaudeCode, "Strong") => "opus",
            (AiService.ClaudeCode, "Max") => "fable",
            (AiService.Codex, "Fast") => "luna",
            (AiService.Codex, "Balanced") => "terra",
            (AiService.Codex, "Strong" or "Max") => "sol",
            _ => null
        };

        /// <summary>
        /// Gets a value indicating whether a session of the service can run on an API key of its own.
        /// </summary>
        /// <returns><see langword="true" /> for Claude Code, Codex and Copilot.</returns>
        public bool TakesApiKey() => service != AiService.Local;

        /// <summary>
        /// Gets a value indicating whether the provider reports usage windows, which is what the maximum usage window limit of its settings holds the AI to; the local models report none.
        /// </summary>
        /// <returns><see langword="true" /> if the provider reports usage windows.</returns>
        public bool ReportsUsage() => service != AiService.Local;
    }
}
