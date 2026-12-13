namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Gives the commits an AI or a script makes with its own git the names of the work it does. Git processes that inherit <see cref="Environment" /> read an index of one configuration file per workspace folder, so neither a repository's configuration nor the git of the user at their own terminal is changed. In a virtual machine the index is included from the machine's own git configuration.
/// </summary>
internal interface IAgentCommits
{
    /// <summary>
    /// Gets the variables that make git processes read the names, empty before <see cref="Open" />.
    /// </summary>
    IReadOnlyDictionary<string, string> Environment { get; }

    /// <summary>
    /// Starts using the index in the server's data folder.
    /// </summary>
    /// <param name="dataFolder">The data folder.</param>
    void Open(string dataFolder);

    /// <summary>
    /// Sets the names of commits made in a folder from now on.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="signature">The names.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once they are set; a folder that is no repository is left alone.</returns>
    Task Write(string folder, CommitSignature signature, CancellationToken cancellation);

    /// <summary>
    /// Leaves commits made in a folder to git again.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once they are cleared.</returns>
    Task Clear(string folder, CancellationToken cancellation);

    /// <summary>
    /// Takes a folder that is no longer a workspace out of the index.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once it is gone from it.</returns>
    Task Forget(string folder, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class AgentCommits(IGitService git, Action<string, string>? export = null) : IAgentCommits
{
    private readonly Dictionary<string, string> environment = [];

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly IReadOnlyList<string> hooks = ["applypatch-msg", "pre-applypatch", "post-applypatch", "pre-commit", "pre-merge-commit", "prepare-commit-msg", "commit-msg", "post-commit", "pre-rebase", "post-checkout", "post-merge", "pre-push", "post-rewrite", "pre-auto-gc"];

    // Git has one place for hooks, so these add the co-authors and then run what the repository itself has.
    private readonly string hook = """
        #!/bin/sh
        name=${0##*/}
        if [ "$name" = prepare-commit-msg ]; then
            git config --get-all autoremote.coauthor | while IFS= read -r person; do
                git interpret-trailers --in-place --if-exists addIfDifferent --trailer "Co-authored-by: $person" "$1"
            done
        fi
        own=$(git config --local --path core.hooksPath || git config --global --path core.hooksPath)
        [ -n "$own" ] || own="$(git rev-parse --git-common-dir)/hooks"
        if [ -x "$own/$name" ]; then
            exec "$own/$name" "$@"
        fi
        exit 0

        """;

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
    public async Task Write(string folder, CommitSignature signature, CancellationToken cancellation)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            if (await Folders(folder, cancellation) is not (string own, string common))
            {
                return;
            }

            string file = Path.Combine(own, "auto-remote", "credit");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Delete(file);

            foreach ((string key, GitPerson? person) in new[] { ("author", signature.Author), ("committer", signature.Committer) })
            {
                if (person is not null)
                {
                    await Set(folder, file, $"{key}.name", person.Name, cancellation);
                    await Set(folder, file, $"{key}.email", person.Email, cancellation);
                }
            }

            if (signature.CoAuthors.Count > 0)
            {
                string scripts = Path.Combine(common, "auto-remote", "hooks");
                await Hooks(scripts, cancellation);
                await Set(folder, file, "core.hooksPath", scripts, cancellation);

                foreach (GitPerson person in signature.CoAuthors)
                {
                    await git.Run(folder, ["config", "--file", file, "--add", "autoremote.coauthor", $"{person.Name} <{person.Email}>"], cancellation);
                }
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

    /// <inheritdoc />
    public async Task Clear(string folder, CancellationToken cancellation)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            if (await Folders(folder, cancellation) is (string own, _))
            {
                File.Delete(Path.Combine(own, "auto-remote", "credit"));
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

    private async Task Hooks(string folder, CancellationToken cancellation)
    {
        Directory.CreateDirectory(folder);

        foreach (string name in hooks)
        {
            string path = Path.Combine(folder, name);

            if (!File.Exists(path))
            {
                await File.WriteAllTextAsync(path, hook.ReplaceLineEndings("\n"), cancellation);

                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
            }
        }
    }
}
