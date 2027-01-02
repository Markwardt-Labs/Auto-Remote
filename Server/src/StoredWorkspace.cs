namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What the server keeps of a workspace in its workspaces file: who it is, which AI session holds its folder, provider and configuration, the group it is filed in and the saved prompts and the status interval it has of its own. Everything else about a workspace is read from its session.
/// </summary>
internal sealed record StoredWorkspace
{
    /// <summary>
    /// Gets the identifier of the workspace, which stays the same when its session is replaced.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the identifier of the live AI session of the workspace (32 hexadecimal digits), or <see langword="null" /> for a workspace an older release stored without a usable session, which the server gives a new one when it starts.
    /// </summary>
    public string? SessionId { get; init; }

    /// <summary>
    /// Gets the group the workspace is filed in, or <see langword="null" /> when it is not in one.
    /// </summary>
    public Guid? GroupId { get; init; }

    /// <summary>
    /// Gets the name the workspace is opened by in the addresses of the web client, or <see langword="null" /> for a side session and a workspace not yet given one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LinkName { get; init; }

    /// <summary>
    /// Gets the saved prompts of the workspace itself, or <see langword="null" /> when it has none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SavedPrompt>? SavedPrompts { get; init; }

    /// <summary>
    /// Gets the saved prompts of the environment the workspace turned off, or <see langword="null" /> when it offers them all.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Guid>? DisabledPrompts { get; init; }

    /// <summary>
    /// Gets the status interval of the workspace itself, or <see langword="null" /> when it uses the one of the environment.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StatusMinutes { get; init; }

    /// <summary>
    /// Gets a value indicating whether the chat of the workspace shows the AI's work; a workspace stored by a release before it existed does not.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowWork { get; init; }

    /// <summary>
    /// Gets a value indicating whether what is written in the chat of the workspace is planned rather than done.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPlanning { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI of the workspace is sandboxed. Off unless set, also for workspaces an older server stored.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSandboxed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the changes of the workspace are tracked with git.
    /// </summary>
    public bool IsTracked { get; init; } = true;

    /// <summary>
    /// Gets the name commits are made with.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CommitName { get; init; }

    /// <summary>
    /// Gets the email that goes with <see cref="CommitName" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CommitEmail { get; init; }

    /// <summary>
    /// Gets the files copied into new side sessions of the workspace.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SessionFiles { get; init; }

    /// <summary>
    /// Gets the account of the provider the workspace works with, or <see langword="null" /> for the sign-in of the server's computer.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Account { get; init; }

    /// <summary>
    /// Gets the script that sets up new side sessions of the workspace.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SessionSetupScript { get; init; }

    /// <summary>
    /// Gets what is kept about a side session, for a workspace that is one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StoredSideSession? Side { get; init; }

    /// <summary>
    /// Gets what the last work was chosen to run with when that is not what the workspace's settings say, for what goes on with it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RunChoice? LastRun { get; init; }

    /// <summary>
    /// Gets what the workspace's settings say, as an earlier release kept it while the session held what was chosen for one message, until the session holds it again.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RunChoice? OwnRun { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session was stored by an older release, before sessions kept the settings the server runs them with, and still has to be given them (<see cref="IPrompterHost.Adopt" />), which the server does when it starts and then clears this.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Adopt { get; init; }

    /// <summary>
    /// Gets the folder of a workspace that has no session yet, so that its first one can be made; it is never stored for a workspace that has one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Folder { get; init; }

    /// <summary>
    /// Gets the provider of a workspace that has no session yet, so that its first one can be made; it is never stored for a workspace that has one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiService? Service { get; init; }

    /// <summary>
    /// Gets where the workspace lives when it is isolated, or <see langword="null" /> when it is not.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IsolatedWorkspace? Isolation { get; init; }
}
