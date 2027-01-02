namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Gives the commits an AI or a script makes with its own git the name and email set for the workspace. Git processes that inherit <see cref="Environment" /> read an index of one configuration file per workspace folder, so neither a repository's configuration nor the git of the user at their own terminal is changed. In a virtual machine the index is included from the machine's own git configuration.
/// </summary>
internal interface IAgentCommits
{
    /// <summary>
    /// Gets the variables that make git processes read the name and email, empty before <see cref="Open" />.
    /// </summary>
    IReadOnlyDictionary<string, string> Environment { get; }

    /// <summary>
    /// Starts using the index in the server's data folder.
    /// </summary>
    /// <param name="dataFolder">The data folder.</param>
    void Open(string dataFolder);

    /// <summary>
    /// Sets who makes the commits in a workspace or session from now on, as their author and committer: whom it or the server settings name, or git's own when neither does or the workspace is not tracked.
    /// </summary>
    /// <param name="workspace">The workspace or session.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once it is set; one whose folder is no repository, or whose configuration cannot be written, is left as it is.</returns>
    Task Write(WorkspaceInfo workspace, CancellationToken cancellation);

    /// <summary>
    /// Takes a folder that is no longer a workspace out of the index.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once it is gone from it.</returns>
    Task Forget(string folder, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class AgentCommits(IGitService git, ICommitScope scope, Action<string, string>? export = null) : IAgentCommits
{
    private readonly Dictionary<string, string> environment = [];

    private readonly SemaphoreSlim writing = new(1, 1);

    private string? index;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Environment => environment;

    /// <inheritdoc />
    public void Open(string dataFolder)
    {
        index = Path.GetFullPath(Path.Combine(dataFolder, "credit.gitconfig"));
        int count = int.TryParse(System.Environment.GetEnvironmentVariable("GIT_CONFIG_COUNT"), out int given) && export is not null ? given : 0;
        environment[$"GIT_CONFIG_KEY_{count}"] = "include.path";
        environment[$"GIT_CONFIG_VALUE_{count}"] = index;
        environment["GIT_CONFIG_COUNT"] = (count + 1).ToString(CultureInfo.InvariantCulture);

        foreach ((string name, string value) in environment)
        {
            export?.Invoke(name, value);
        }
    }

    /// <inheritdoc />
    public async Task Write(WorkspaceInfo workspace, CancellationToken cancellation)
    {
        string folder = workspace.Folder;
        await writing.WaitAsync(cancellation);

        try
        {
            if (await Folders(folder, cancellation) is not (string own, string common))
            {
                return;
            }

            string file = Path.Combine(own, "auto-remote", "credit");

            if (!workspace.IsTracked || scope.For(folder) is not { } person)
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }

                return;
            }

            // Made anew, since an earlier release also wrote co-authors and hooks to it.
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Delete(file);

            foreach (string role in new[] { "author", "committer" })
            {
                await Set(folder, file, $"{role}.name", person.Name, cancellation);
                await Set(folder, file, $"{role}.email", person.Email, cancellation);
            }

            string pattern = Pattern(own);

            if (git.IsIsolated(folder))
            {
                // The machine is the workspace's own, so its git configuration may name the index.
                string inside = Path.Combine(common, "auto-remote", "index");
                await Set(folder, inside, $"includeIf.gitdir:{pattern}.path", file, cancellation);
                await git.Run(folder, ["config", "--global", "--replace-all", "include.path", inside, "auto-remote/index$"], cancellation);
            }
            else if (index is not null)
            {
                await Set(folder, index, $"includeIf.gitdir:{pattern}.path", file, cancellation);
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            writing.Release();
        }
    }

    /// <inheritdoc />
    public async Task Forget(string folder, CancellationToken cancellation)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            if (index is not null && File.Exists(index) && await Folders(folder, cancellation) is (string own, _))
            {
                await git.Run(folder, ["config", "--file", index, "--remove-section", $"includeIf.gitdir:{Pattern(own)}"], cancellation);
            }
        }
        finally
        {
            writing.Release();
        }
    }

    private string Pattern(string own) => own.Replace("\\", "/", StringComparison.Ordinal).Replace("[", "\\[", StringComparison.Ordinal).Replace("*", "\\*", StringComparison.Ordinal).Replace("?", "\\?", StringComparison.Ordinal);

    private async Task Set(string folder, string file, string key, string value, CancellationToken cancellation)
        => await git.Run(folder, ["config", "--file", file, key, value], cancellation);

    private async Task<(string Own, string Common)?> Folders(string folder, CancellationToken cancellation)
    {
        GitOutput own = await git.Run(folder, ["rev-parse", "--absolute-git-dir"], cancellation);
        GitOutput common = await git.Run(folder, ["rev-parse", "--path-format=absolute", "--git-common-dir"], cancellation);
        return own.ExitCode == 0 && common.ExitCode == 0 ? (own.Output.Trim(), common.Output.Trim()) : null;
    }
}
