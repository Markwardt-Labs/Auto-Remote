namespace Markwardt.AutoRemote;

/// <summary>
/// What the server's computer has and lacks for isolated workspaces, and what configuring it did.
/// </summary>
public sealed record IsolationSetup
{
    /// <summary>
    /// Gets a value indicating whether the computer is one the server can configure: a Linux system of the Debian, Red Hat or Arch family.
    /// </summary>
    public required bool IsSupported { get; init; }

    /// <summary>
    /// Gets a value indicating whether everything is in place.
    /// </summary>
    public required bool IsReady { get; init; }

    /// <summary>
    /// Gets the distribution family that was recognized, or <see langword="null" /> when it was not.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Family { get; init; }

    /// <summary>
    /// Gets the requirements and whether each is met.
    /// </summary>
    public IReadOnlyList<SetupCheck> Checks { get; init; } = [];

    /// <summary>
    /// Gets what the configuration printed or why it did not run, or the script of the manual steps, or <see langword="null" /> when neither applies.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Output { get; init; }

    /// <summary>
    /// Gets a value indicating whether the server is about to restart, after pausing the AI work, to take up the access it was just given.
    /// </summary>
    public bool WillRestart { get; init; }

    /// <summary>
    /// Gets the command to run in a terminal on the server's computer when the server could not get administrator rights itself, or <see langword="null" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ManualCommand { get; init; }
}
