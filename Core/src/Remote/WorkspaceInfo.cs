namespace Markwardt.AutoRemote;

/// <summary>
/// A workspace hosted by the server, bound to a folder on the server's machine.
/// </summary>
public sealed record WorkspaceInfo
{
    /// <summary>
    /// Gets the workspace's unique identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the absolute path, on the server's machine, of the folder hosting the workspace.
    /// </summary>
    public required string Folder { get; init; }

    /// <summary>
    /// Gets the name the workspace is opened by in the addresses of the web client (lowercase letters, digits and hyphens), named after the folder to begin with and kept when the folder is renamed or moved; <see langword="null" /> for a side session.
    /// </summary>
    public string? LinkName { get; init; }

    /// <summary>
    /// Gets the identifier of the live AI session of <see cref="Service" /> that holds the workspace's folder, provider and AI configuration (32 hexadecimal digits). Informational: the server manages it, and replaces the session, keeping the workspace, when the session can no longer be used.
    /// </summary>
    public string? SessionId { get; init; }

    /// <summary>
    /// Gets the group the workspace is organized into, or <see langword="null" /> when it is not in one.
    /// </summary>
    public Guid? GroupId { get; init; }

    /// <summary>
    /// Gets the provider the workspace's prompts run on, chosen when the workspace was made and permanent. How its AI is run belongs to the AI session and is read with <see cref="RemoteCommand.GetWorkspaceSettings" />.
    /// </summary>
    public AiService Service { get; init; } = AiService.ClaudeCode;

    /// <summary>
    /// Gets when the workspace's AI session was last loaded, which is what workspaces are ordered by in their group (the latest first), or <see langword="null" /> when it is not known.
    /// </summary>
    public DateTimeOffset? LastUpdated { get; init; }

    /// <summary>
    /// Gets the status interval in minutes the workspace has of its own instead of the one of the server's environment, or <see langword="null" /> when it uses that one. Set with <see cref="RemoteCommand.SetWorkspaceSettings" />.
    /// </summary>
    public int? StatusMinutes { get; init; }

    /// <summary>
    /// Gets the saved prompts the workspace has of its own. The server's own view of the workspace: clients read them with <see cref="RemoteCommand.GetWorkspaceSettings" />, so that the list of workspaces does not carry them.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<SavedPrompt> SavedPrompts { get; init; } = [];

    /// <summary>
    /// Gets the identifiers of the saved prompts of the server's environment the workspace turned off. The server's own view of the workspace, like <see cref="SavedPrompts" />.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<Guid> DisabledPrompts { get; init; } = [];

    /// <summary>
    /// Gets the files and folders, one path relative to the workspace folder per line, copied into every new side session, for what git ignores, or <see langword="null" /> for none.
    /// </summary>
    public string? SessionFiles { get; init; }

    /// <summary>
    /// Gets the script, a path relative to the workspace folder, run in every new side session to set it up, or <see langword="null" /> for none.
    /// </summary>
    public string? SessionSetupScript { get; init; }

    /// <summary>
    /// Gets a value indicating whether the chat of the workspace shows the AI's work (tool calls and their results, dimmed) besides what it says; it starts as <see cref="WorkspaceDefaults.ShowWork" /> and every client of the server shares it.
    /// </summary>
    public bool ShowWork { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI of the workspace is sandboxed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSandboxed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the workspace runs in its own virtual machine: its files are on the machine's disk, and the AI's commands, git and scripts run inside it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsIsolated { get; init; }

    /// <summary>
    /// Gets how the history of the workspace is tracked.
    /// </summary>
    public TrackingMode Tracking { get; init; } = TrackingMode.Full;

    /// <summary>
    /// Gets which pending changes are marked to be merged as soon as they are marked complete, which only applies to a workspace tracked in <see cref="TrackingMode.Managed" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public AutoMergeMode AutoMerge { get; init; }

    /// <summary>
    /// Gets the name the owner's commits are made with, or <see langword="null" /> to leave it to git.
    /// </summary>
    public string? CommitName { get; init; }

    /// <summary>
    /// Gets the email that goes with <see cref="CommitName" />.
    /// </summary>
    public string? CommitEmail { get; init; }

    /// <summary>
    /// Gets what makes the workspace a side session of another one, or <see langword="null" /> for a workspace of its own.
    /// </summary>
    public SideSession? Side { get; init; }

    /// <summary>
    /// Gets the cycles that start changes in the workspace, one that is tracked in managed mode.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ChangeCycle>? Cycles { get; init; }

    /// <summary>
    /// Gets the workspace's display name: the name of <see cref="Folder" />, or for a side session the main workspace's name and its own.
    /// </summary>
    [JsonIgnore]
    public string Name => Side is { } side ? $"{side.ParentName} / {side.Name}" : Folder.TrimEnd('/', '\\').Split('/', '\\')[^1] is { Length: > 0 } name ? name : Folder;
}
