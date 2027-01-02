namespace Markwardt.AutoRemote;

/// <summary>
/// What the AI session of a new workspace starts with, which is the environment the server applies to every session it makes. A workspace keeps the values it was created with whatever this is changed to later, and its own settings (<see cref="WorkspaceSettings" />) change them.
/// </summary>
public sealed record WorkspaceDefaults
{
    /// <summary>
    /// Gets the model, version and effort a new workspace of Claude Code starts with.
    /// </summary>
    public RunChoice ClaudeRun { get; init; } = new() { Model = "sonnet", Effort = "high" };

    /// <summary>
    /// Gets the model, version and effort a new workspace of Codex starts with.
    /// </summary>
    public RunChoice CodexRun { get; init; } = new() { Model = "terra", Effort = "high" };

    /// <summary>
    /// Gets the model, version and effort a new workspace of Copilot starts with; without a model it takes the one the tool picks.
    /// </summary>
    public RunChoice CopilotRun { get; init; } = new() { Effort = "high" };

    /// <summary>
    /// Gets the model and effort a new workspace of the local models starts with. There is no local workspace without a model here, since which to run is the one thing that cannot be known about a model server.
    /// </summary>
    public RunChoice LocalRun { get; init; } = new() { Effort = "high" };

    /// <summary>
    /// Gets a value indicating whether the AI is sandboxed: it has no shell and its file tools reach nothing outside the workspace but what the server shares with it. Off unless turned on.
    /// </summary>
    public bool IsSandboxed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the git repository of a new workspace is tracked.
    /// </summary>
    public bool IsTracked { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the AI of a new session may use the web.
    /// </summary>
    public bool IsWebAllowed { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the AI of a new session may generate images, which it can only do while the environment has an image generation service. Off by default.
    /// </summary>
    public bool IsImageGenerationAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether a new workspace's AI may edit images, which sends files to the image service.
    /// </summary>
    public bool IsImageEditingAllowed { get; init; }

    /// <summary>
    /// Gets the standing instructions of a new session, empty for none (a missing value would not survive the wire, which leaves out what is <see langword="null" />).
    /// </summary>
    public string Instructions { get; init; } = string.Empty;

    /// <summary>
    /// Gets a value indicating whether the chat of a new workspace shows the AI's work (tool calls and their results, dimmed); each workspace can change it afterwards.
    /// </summary>
    public bool ShowWork { get; init; }

    /// <summary>
    /// Gets what a new workspace of a provider starts with.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <returns>The model, version and effort.</returns>
    public RunChoice Of(AiService service) => service switch
    {
        AiService.Codex => CodexRun,
        AiService.Copilot => CopilotRun,
        AiService.Local => LocalRun,
        _ => ClaudeRun
    };
}
