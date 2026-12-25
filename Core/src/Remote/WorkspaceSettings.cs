namespace Markwardt.AutoRemote;

/// <summary>
/// How the AI of one workspace is run: what the configuration of its Live AI session holds, the choices the server keeps for the workspace itself and the provider it was made with, which cannot change.
/// </summary>
public sealed record WorkspaceSettings
{
    /// <summary>
    /// Gets the provider of the workspace, chosen when it was made. It is only read; setting it has no effect.
    /// </summary>
    public AiService Service { get; init; }

    /// <summary>
    /// Gets the model, by the name its provider takes (<see cref="AiModel.Id" />), or <see langword="null" /> when setting to leave the model and its version as they are.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// Gets the version of the model the workspace stays on, or <see langword="null" /> for the latest.
    /// </summary>
    public string? ModelVersion { get; init; }

    /// <summary>
    /// Gets the effort level, by the name the provider has for it, or <see langword="null" /> when setting to leave it as it is.
    /// </summary>
    public string? Effort { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI is sandboxed: it has no shell and its file tools reach nothing outside the workspace but what the server shares with it. Off unless turned on.
    /// </summary>
    public bool IsSandboxed { get; init; }

    /// <summary>
    /// Gets how the history of the workspace is tracked. Switching to <see cref="TrackingMode.Managed" /> makes the folder a repository when it is none.
    /// </summary>
    public TrackingMode Tracking { get; init; } = TrackingMode.Full;

    /// <summary>
    /// Gets which pending changes are marked to be merged as soon as they are marked complete, in a workspace tracked in <see cref="TrackingMode.Managed" />.
    /// </summary>
    public AutoMergeMode AutoMerge { get; init; }

    /// <summary>
    /// Gets the name the owner's commits and those the server makes by itself are made with; empty leaves it to git.
    /// </summary>
    public string? CommitName { get; init; }

    /// <summary>
    /// Gets the email that goes with <see cref="CommitName" />.
    /// </summary>
    public string? CommitEmail { get; init; }

    /// <summary>
    /// Gets the name the server settings give, which applies while the workspace has none of its own; read only.
    /// </summary>
    public string? GlobalCommitName { get; init; }

    /// <summary>
    /// Gets the email that goes with <see cref="GlobalCommitName" />; read only.
    /// </summary>
    public string? GlobalCommitEmail { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI may read the web and search it.
    /// </summary>
    public bool IsWebAllowed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI may make images, which needs image generation in the environment.
    /// </summary>
    public bool IsImageGenerationAllowed { get; init; }

    /// <summary>
    /// Gets custom instructions for the AI, or <see langword="null" /> for none.
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>
    /// Gets the saved prompts the workspace has of its own, besides those of the server's environment, in the order they are listed. They belong to the workspace, not to its AI session.
    /// </summary>
    public IReadOnlyList<SavedPrompt> SavedPrompts { get; init; } = [];

    /// <summary>
    /// Gets the identifiers of the saved prompts of the server's environment the workspace turned off, which it does not offer. Every other one, and one added to the environment later, it does. It belongs to the workspace, not to its AI session.
    /// </summary>
    public IReadOnlyList<Guid> DisabledPrompts { get; init; } = [];

    /// <summary>
    /// Gets how often, in minutes, the AI of this workspace is told to report its status instead of the interval of the server's environment, or <see langword="null" /> to use that one. From 1 to 1440. It belongs to the workspace, not to its AI session.
    /// </summary>
    public int? StatusMinutes { get; init; }

    /// <summary>
    /// Gets the files and folders copied into every new side session of the workspace, one path relative to its folder per line.
    /// </summary>
    public string? SessionFiles { get; init; }

    /// <summary>
    /// Gets the script run in every new side session of the workspace to set it up, relative to its folder.
    /// </summary>
    public string? SessionSetupScript { get; init; }

    /// <summary>
    /// Gets the status interval of the server's environment, which applies while <see cref="StatusMinutes" /> is not set. It is only read; setting it has no effect.
    /// </summary>
    public int GlobalStatusMinutes { get; init; }

    /// <summary>
    /// Gets the saved prompts of the server's environment, which the workspace offers except those in <see cref="DisabledPrompts" />. It is only read; setting it has no effect.
    /// </summary>
    public IReadOnlyList<SavedPrompt> GlobalSavedPrompts { get; init; } = [];

    /// <summary>
    /// Gets what the session reports about how it is run, written for a person: the provider, and once a prompt has chosen the model, the model and its settings. It is only read; setting it has no effect.
    /// </summary>
    public IReadOnlyDictionary<string, string> Descriptors { get; init; } = new Dictionary<string, string>();
}
