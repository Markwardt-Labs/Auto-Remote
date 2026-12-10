namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What the setup needs to know about the computer it runs on.
/// </summary>
internal interface ISystemInfo
{
    /// <summary>
    /// Gets a value indicating whether the computer runs Linux.
    /// </summary>
    bool IsLinux { get; }

    /// <summary>
    /// Gets a value indicating whether the server runs as the administrator.
    /// </summary>
    bool IsRoot { get; }

    /// <summary>
    /// Gets a value indicating whether a restarted server gets the groups its user has been added to since it started, which is so only when a system service manager starts it; a user service, a terminal and the server's own relaunch keep the groups of what started them.
    /// </summary>
    bool RestartGivesNewGroups { get; }

    /// <summary>
    /// Gets the name of the user the server runs as.
    /// </summary>
    string UserName { get; }

    /// <summary>
    /// Tells whether a file or folder exists.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns><see langword="true" /> when it exists.</returns>
    bool Exists(string path);

    /// <summary>
    /// Reads a text file.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The text, or <see langword="null" /> when the file cannot be read.</returns>
    string? ReadFile(string path);
}

/// <inheritdoc />
internal sealed class SystemInfo : ISystemInfo
{
    /// <inheritdoc />
    public bool IsLinux => OperatingSystem.IsLinux();

    /// <inheritdoc />
    public bool RestartGivesNewGroups => OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("INVOCATION_ID")) && ReadFile("/proc/self/cgroup") is { } groups && groups.Contains("/system.slice/", StringComparison.Ordinal);

    /// <inheritdoc />
    public bool IsRoot => Environment.UserName == "root";

    /// <inheritdoc />
    public string UserName => Environment.UserName;

    /// <inheritdoc />
    public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <inheritdoc />
    public string? ReadFile(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
