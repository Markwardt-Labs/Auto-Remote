namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The git work of the swarm. On the delegating server it snapshots a workspace without touching its branches, files or index, packs the snapshot, and turns results into branches. It never merges or applies a result: it writes it out for an AI to bring in. On a worker it keeps a bare cache repository per sender and project, and writes the files of a task into a folder that is deliberately not a repository: nothing the AI writes there can configure the git commands the server runs afterwards.
/// </summary>
internal interface ISwarmRepository
{
    /// <summary>
    /// Commits the files of a workspace, uncommitted and untracked ones too but never ignored ones, on top of its current commit without moving anything, and keeps the commit under a hidden reference.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="taskId">The task the snapshot is for.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The snapshot commit, which is the current commit when nothing is uncommitted, and the key of the repository.</returns>
    /// <exception cref="RequestException">The folder is not the root of a git repository with a commit.</exception>
    Task<(string Commit, string RepoKey)> Snapshot(string folder, Guid taskId, CancellationToken cancellation);

    /// <summary>
    /// Keeps a commit as the base of a task under its hidden reference.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the reference is set.</returns>
    Task Pin(string folder, Guid taskId, string commit, CancellationToken cancellation);

    /// <summary>
    /// Keeps the result of a task another one builds on, under a hidden reference of the dependent task.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="taskId">The dependent task.</param>
    /// <param name="dependencyId">The task it builds on.</param>
    /// <param name="commit">The result.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the reference is set.</returns>
    Task PinDependency(string folder, Guid taskId, Guid dependencyId, string commit, CancellationToken cancellation);

    /// <summary>
    /// Packs the base of a task, with the results it builds on, into a git bundle, leaving out the commits the worker already has.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="taskId">The task, whose base is pinned.</param>
    /// <param name="known">Commits the worker has.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The bundle, empty when the worker already has everything.</returns>
    Task<ReadOnlyMemory<byte>> Bundle(string folder, Guid taskId, IReadOnlyList<string> known, CancellationToken cancellation);

    /// <summary>
    /// Gets the address of the project's remote, <c>origin</c>, without any password in it.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The address.</returns>
    /// <exception cref="RequestException">The workspace has no <c>origin</c> remote.</exception>
    Task<string> Remote(string folder, CancellationToken cancellation);

    /// <summary>
    /// Pushes a commit to a branch of the project's remote.
    /// </summary>
    /// <param name="folder">The repository.</param>
    /// <param name="remote">The remote's name or address.</param>
    /// <param name="commit">The commit or reference.</param>
    /// <param name="branch">The branch of the remote.</param>
    /// <param name="cancellation">Cancels the push.</param>
    /// <returns>A task that completes once the push is done.</returns>
    /// <exception cref="RequestException">The remote refused or cannot be reached.</exception>
    Task Push(string folder, string remote, string commit, string branch, CancellationToken cancellation);

    /// <summary>
    /// Deletes branches of the project's remote; a branch that cannot be deleted is left.
    /// </summary>
    /// <param name="folder">The repository.</param>
    /// <param name="branches">The branches.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the attempt is done.</returns>
    Task DeleteRemote(string folder, IReadOnlyList<string> branches, CancellationToken cancellation);

    /// <summary>
    /// Takes the result of a task from a bundle into a new branch of the workspace, checking that it is one commit on the task's base.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="bundle">The bundle.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="baseCommit">The task's base.</param>
    /// <param name="branch">The wanted branch name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The result commit and the branch made for it.</returns>
    /// <exception cref="RequestException">The bundle does not hold such a result.</exception>
    Task<(string Commit, string Branch)> Import(string folder, ReadOnlyMemory<byte> bundle, Guid taskId, string baseCommit, string branch, CancellationToken cancellation);

    /// <summary>
    /// Takes the result of a task from a branch of the project's remote into a new branch of the workspace, checking it as <see cref="Import" /> does.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="remoteBranch">The branch of the remote.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="baseCommit">The task's base.</param>
    /// <param name="branch">The wanted branch name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The result commit and the branch made for it.</returns>
    /// <exception cref="RequestException">The branch cannot be fetched or does not hold such a result.</exception>
    Task<(string Commit, string Branch)> Fetch(string folder, string remoteBranch, Guid taskId, string baseCommit, string branch, CancellationToken cancellation);

    /// <summary>
    /// Describes the changes between two commits: a summary per file and the patch, of one file when a path is given, cut at a limit.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="baseCommit">The commit before.</param>
    /// <param name="resultCommit">The commit after.</param>
    /// <param name="path">The only file whose patch is wanted, or <see langword="null" />.</param>
    /// <param name="limit">The most characters of patch.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The description.</returns>
    Task<string> Changes(string folder, string baseCommit, string resultCommit, string? path, int limit, CancellationToken cancellation);

    /// <summary>
    /// Writes a result out for an AI to read, into a folder that is made anew: all its files in <c>files</c>, which is no repository and holds no links, the list of what it changed in <c>changes.txt</c>, the diff in <c>changes.diff</c> and the report in <c>report.md</c>.
    /// </summary>
    /// <param name="repository">The repository that holds both commits.</param>
    /// <param name="folder">The folder to write.</param>
    /// <param name="baseCommit">The commit the work started from.</param>
    /// <param name="resultCommit">The commit holding its changes.</param>
    /// <param name="report">The report of the work.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The changed files, one line each with how it changed.</returns>
    Task<IReadOnlyList<string>> Materialize(string repository, string folder, string baseCommit, string resultCommit, string report, CancellationToken cancellation);

    /// <summary>
    /// Deletes the hidden references of a task, those of what it builds on included, and its result branch, unless the branch is checked out.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="branch">The result branch, or <see langword="null" />.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once done.</returns>
    Task Release(string folder, Guid taskId, string? branch, CancellationToken cancellation);

    /// <summary>
    /// Takes the base of a task, with the results it builds on, into a worker's cache repository, making the repository when needed.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="bundle">The bundle, which may be empty.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="baseCommit">The base.</param>
    /// <param name="dependencies">The results it builds on.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns><see langword="false" /> when the cache lacks commits the bundle builds on.</returns>
    /// <exception cref="RequestException">The bundle is damaged or does not hold what the task needs.</exception>
    Task<bool> Receive(string cache, ReadOnlyMemory<byte> bundle, Guid taskId, string baseCommit, IReadOnlyList<SwarmDependency> dependencies, CancellationToken cancellation);

    /// <summary>
    /// Fetches the base of a task from the project's remote into a worker's cache repository.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="url">The remote's address, which must be a network address.</param>
    /// <param name="branch">The branch holding the base.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="baseCommit">The base.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the base is there.</returns>
    /// <exception cref="RequestException">The address is not allowed, the remote cannot be reached or does not hold the base.</exception>
    Task FetchBase(string cache, string url, string branch, Guid taskId, string baseCommit, CancellationToken cancellation);

    /// <summary>
    /// Fetches a result a task builds on from the project's remote into a worker's cache repository.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="url">The remote's address, which must be a network address.</param>
    /// <param name="branch">The branch holding the result.</param>
    /// <param name="taskId">The dependent task.</param>
    /// <param name="dependencyId">The task it builds on.</param>
    /// <param name="commit">The result.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the result is there.</returns>
    /// <exception cref="RequestException">The address is not allowed, the remote cannot be reached or does not hold the result.</exception>
    Task FetchDependency(string cache, string url, string branch, Guid taskId, Guid dependencyId, string commit, CancellationToken cancellation);

    /// <summary>
    /// Writes the files of a commit into a new folder, which does not become a repository; symbolic links become plain files holding their target.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="folder">The new folder.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the files are written.</returns>
    Task Export(string cache, string folder, string commit, CancellationToken cancellation);

    /// <summary>
    /// Commits the files of a task's folder, ignored ones aside, as one commit on its base.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="folder">The task's folder.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="baseCommit">The base.</param>
    /// <param name="message">The commit message.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The commit, or <see langword="null" /> when nothing changed.</returns>
    Task<string?> Collect(string cache, string folder, Guid taskId, string baseCommit, string message, CancellationToken cancellation);

    /// <summary>
    /// Packs the result commit of a task into a bundle that builds on its base.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="baseCommit">The base.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The bundle.</returns>
    Task<ReadOnlyMemory<byte>> BundleResult(string cache, Guid taskId, string baseCommit, CancellationToken cancellation);

    /// <summary>
    /// Pushes the result commit of a task to a branch of the project's remote.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="url">The remote's address.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="cancellation">Cancels the push.</param>
    /// <returns>A task that completes once the push is done.</returns>
    /// <exception cref="RequestException">The address is not allowed or the push failed.</exception>
    Task PushResult(string cache, string url, Guid taskId, string branch, CancellationToken cancellation);

    /// <summary>
    /// Removes what a worker's cache keeps for one task.
    /// </summary>
    /// <param name="cache">The cache repository.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once done.</returns>
    Task Forget(string cache, Guid taskId, CancellationToken cancellation);

    /// <summary>
    /// Checks whether a commit is in a repository.
    /// </summary>
    /// <param name="folder">The repository.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    Task<bool> Has(string folder, string commit, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class SwarmRepository(IGitService git) : ISwarmRepository
{
    private readonly ConcurrentDictionary<string, bool> caches = new(StringComparer.Ordinal);

    private readonly int maxBundle = 256 * 1024 * 1024;

    private readonly TimeSpan transferTimeout = TimeSpan.FromMinutes(30);

    private readonly Regex hash = new("^[0-9a-f]{40}([0-9a-f]{24})?$", RegexOptions.CultureInvariant);

    private readonly Regex scp = new(@"^[A-Za-z0-9_][A-Za-z0-9_.-]*@[A-Za-z0-9][A-Za-z0-9.-]*:[^:\\]", RegexOptions.CultureInvariant);

    // What configures an AI tool in a project can start programs, so it never travels into a task or back from one.
    private readonly string[] toolDirectories = [".opencode", ".claude", ".codex"];

    private readonly string[] toolFiles = ["opencode.json", "opencode.jsonc", ".mcp.json"];

    private readonly Dictionary<string, string> identity = new() { ["GIT_AUTHOR_NAME"] = "Auto Remote", ["GIT_AUTHOR_EMAIL"] = "auto-remote@localhost", ["GIT_COMMITTER_NAME"] = "Auto Remote", ["GIT_COMMITTER_EMAIL"] = "auto-remote@localhost" };

    /// <summary>
    /// Gets a value indicating whether workers also fetch from local paths, which only tests turn on: a sender naming a local path could otherwise have a worker send it any repository of the worker.
    /// </summary>
    internal bool AllowLocalRemotes { get; init; }

    /// <inheritdoc />
    public async Task<(string Commit, string RepoKey)> Snapshot(string folder, Guid taskId, CancellationToken cancellation)
    {
        GitOutput top = await Git(folder, ["rev-parse", "--show-toplevel"], cancellation);

        if (top.ExitCode != 0 || !SameFolder(top.Output.Trim(), folder))
        {
            throw new RequestException("Delegating needs a workspace that is the root of a git repository.");
        }

        GitOutput current = await Git(folder, ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], cancellation);

        if (current.ExitCode != 0)
        {
            throw new RequestException("Delegating needs a git repository with at least one commit.");
        }

        string head = current.Output.Trim();
        string tree = await WorkingTree(folder, await IndexPath(folder, cancellation), null, cancellation);
        string commit = tree == await Text(folder, ["rev-parse", "HEAD^{tree}"], null, cancellation) ? head : await Text(folder, ["commit-tree", tree, "-p", head, "-m", "Uncommitted changes for delegation (Auto Remote)"], identity, cancellation);
        string key = (await Text(folder, ["rev-list", "--max-parents=0", "HEAD"], null, cancellation)).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).First();
        await Pin(folder, taskId, commit, cancellation);
        return (commit, key);
    }

    /// <inheritdoc />
    public Task Pin(string folder, Guid taskId, string commit, CancellationToken cancellation) => Text(folder, ["update-ref", BaseReference(taskId), Commit(commit)], null, cancellation);

    /// <inheritdoc />
    public Task PinDependency(string folder, Guid taskId, Guid dependencyId, string commit, CancellationToken cancellation) => Text(folder, ["update-ref", DependencyReference(taskId, dependencyId), Commit(commit)], null, cancellation);

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> Bundle(string folder, Guid taskId, IReadOnlyList<string> known, CancellationToken cancellation)
    {
        List<string> excluded = [];

        foreach (string commit in known.Where(commit => hash.IsMatch(commit)))
        {
            if (await Has(folder, commit, cancellation))
            {
                excluded.Add(commit);
            }
        }

        List<string> dependencies = await References(folder, DependencyReferences(taskId), cancellation);
        return await Pack(folder, [BaseReference(taskId), .. dependencies, .. excluded.Count > 0 ? (IEnumerable<string>)["--not", .. excluded] : []], cancellation);
    }

    /// <inheritdoc />
    public async Task<string> Remote(string folder, CancellationToken cancellation)
    {
        GitOutput result = await Git(folder, ["remote", "get-url", "origin"], cancellation);

        if (result.ExitCode != 0 || result.Output.Trim() is not { Length: > 0 } url)
        {
            throw new RequestException("This workspace has no origin remote, which the git remote mode needs.");
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https" && address.UserInfo.Length > 0)
        {
            return new UriBuilder(address) { UserName = string.Empty, Password = string.Empty }.Uri.ToString();
        }

        return url;
    }

    /// <inheritdoc />
    public Task Push(string folder, string remote, string commit, string branch, CancellationToken cancellation) => Text(folder, ["push", "--force", remote, $"{commit}:refs/heads/{branch}"], null, cancellation, transferTimeout);

    /// <inheritdoc />
    public async Task DeleteRemote(string folder, IReadOnlyList<string> branches, CancellationToken cancellation)
    {
        foreach (string branch in branches)
        {
            await Git(folder, ["push", "origin", $":refs/heads/{branch}"], cancellation, transferTimeout);
        }
    }

    /// <inheritdoc />
    public async Task<(string Commit, string Branch)> Import(string folder, ReadOnlyMemory<byte> bundle, Guid taskId, string baseCommit, string branch, CancellationToken cancellation)
    {
        using TemporaryFile file = new(".bundle");
        await File.WriteAllBytesAsync(file.Path, bundle, cancellation);
        await Text(folder, ["bundle", "verify", file.Path], null, cancellation);
        await Text(folder, ["fetch", "--no-tags", "--no-write-fetch-head", file.Path, $"+refs/results/{taskId:N}:{ResultReference(taskId)}"], null, cancellation, transferTimeout);
        return await Adopt(folder, taskId, baseCommit, branch, cancellation);
    }

    /// <inheritdoc />
    public async Task<(string Commit, string Branch)> Fetch(string folder, string remoteBranch, Guid taskId, string baseCommit, string branch, CancellationToken cancellation)
    {
        await Text(folder, ["fetch", "--no-tags", "--no-write-fetch-head", "origin", $"+refs/heads/{remoteBranch}:{ResultReference(taskId)}"], null, cancellation, transferTimeout);
        return await Adopt(folder, taskId, baseCommit, branch, cancellation);
    }

    /// <inheritdoc />
    public async Task<string> Changes(string folder, string baseCommit, string resultCommit, string? path, int limit, CancellationToken cancellation)
    {
        Dictionary<string, string> literal = new() { ["GIT_LITERAL_PATHSPECS"] = "1" };
        string summary = await Text(folder, ["diff", "--stat", "--no-ext-diff", Commit(baseCommit), Commit(resultCommit)], literal, cancellation, null, true);
        string patch = await Text(folder, ["diff", "--no-ext-diff", "--no-textconv", baseCommit, resultCommit, "--", .. path is null ? (string[])[] : [path]], literal, cancellation, null, true);
        string shown = patch.Length > limit ? $"{patch[..limit]}\n... the patch goes on for {patch.Length - limit} more characters; ask for one file at a time." : patch;
        return $"{summary}\n\n{shown}".Trim();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> Materialize(string repository, string folder, string baseCommit, string resultCommit, string report, CancellationToken cancellation)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        Directory.CreateDirectory(folder);
        await Export(await Text(repository, ["rev-parse", "--absolute-git-dir"], null, cancellation), Path.Combine(folder, "files"), resultCommit, cancellation);
        string list = await Text(repository, ["-c", "core.quotePath=false", "diff", "--name-status", "-M", "--no-ext-diff", Commit(baseCommit), Commit(resultCommit)], null, cancellation, null, true);
        await File.WriteAllTextAsync(Path.Combine(folder, "changes.txt"), list, cancellation);
        // Written by git itself, which keeps the bytes of every file as they are.
        await Text(repository, ["-c", "core.quotePath=false", "diff", "--binary", "-M", "--no-color", "--no-ext-diff", "--no-textconv", "--src-prefix=a/", "--dst-prefix=b/", $"--output={Path.Combine(folder, "changes.diff")}", baseCommit, resultCommit], null, cancellation, transferTimeout);
        await File.WriteAllTextAsync(Path.Combine(folder, "report.md"), report.TrimEnd() + "\n", cancellation);
        return list.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <inheritdoc />
    public async Task Release(string folder, Guid taskId, string? branch, CancellationToken cancellation)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        await Git(folder, ["update-ref", "-d", BaseReference(taskId)], cancellation);
        await Git(folder, ["update-ref", "-d", ResultReference(taskId)], cancellation);

        foreach (string reference in await References(folder, DependencyReferences(taskId), cancellation))
        {
            await Git(folder, ["update-ref", "-d", reference], cancellation);
        }

        if (branch is not null && branch.StartsWith("swarm/", StringComparison.Ordinal))
        {
            await Git(folder, ["branch", "-D", branch], cancellation);
        }
    }

    /// <inheritdoc />
    public async Task<bool> Receive(string cache, ReadOnlyMemory<byte> bundle, Guid taskId, string baseCommit, IReadOnlyList<SwarmDependency> dependencies, CancellationToken cancellation)
    {
        Own(cache);
        await Prepare(cache, cancellation);
        List<(string Source, string Target, string Commit)> wanted =
        [
            (BaseReference(taskId), WorkerReference(taskId), Commit(baseCommit)),
            .. dependencies.Where(dependency => dependency.ResultCommit is not null).Select(dependency => (DependencyReference(taskId, dependency.TaskId), WorkerDependencyReference(taskId, dependency.TaskId), Commit(dependency.ResultCommit!)))
        ];
        HashSet<string> carried = [];

        if (!bundle.IsEmpty)
        {
            using TemporaryFile file = new(".bundle");
            await File.WriteAllBytesAsync(file.Path, bundle, cancellation);
            GitOutput verified = await Git(cache, ["bundle", "verify", file.Path], cancellation);

            if (verified.ExitCode != 0)
            {
                return verified.Error.Contains("prerequisite", StringComparison.OrdinalIgnoreCase) ? false : throw new RequestException($"The bundle is not usable: {Failure(verified)}");
            }

            // A bundle leaves out the references whose commits the worker was known to have.
            HashSet<string> held = [.. (await Text(cache, ["bundle", "list-heads", file.Path], null, cancellation)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[(line.IndexOf(' ') + 1)..].Trim())];
            carried = [.. wanted.Where(entry => held.Contains(entry.Source)).Select(entry => entry.Source)];

            if (carried.Count > 0)
            {
                await Text(cache, ["fetch", "--no-tags", "--no-write-fetch-head", file.Path, .. wanted.Where(entry => carried.Contains(entry.Source)).Select(entry => $"+{entry.Source}:{entry.Target}")], null, cancellation, transferTimeout);
            }
        }

        foreach ((string source, string target, string commit) in wanted)
        {
            if (!carried.Contains(source))
            {
                if (!await Has(cache, commit, cancellation))
                {
                    return false;
                }

                await Text(cache, ["update-ref", target, commit], null, cancellation);
            }

            await Expect(cache, target, commit, cancellation);
        }

        return true;
    }

    /// <inheritdoc />
    public async Task FetchBase(string cache, string url, string branch, Guid taskId, string baseCommit, CancellationToken cancellation)
    {
        Own(cache);
        RequireAllowed(url);
        await Prepare(cache, cancellation);
        await Text(cache, ["fetch", "--no-tags", "--no-write-fetch-head", "--no-recurse-submodules", url, $"+refs/heads/{branch}:{WorkerReference(taskId)}"], null, cancellation, transferTimeout);
        await Expect(cache, WorkerReference(taskId), baseCommit, cancellation);
    }

    /// <inheritdoc />
    public async Task FetchDependency(string cache, string url, string branch, Guid taskId, Guid dependencyId, string commit, CancellationToken cancellation)
    {
        Own(cache);
        RequireAllowed(url);
        await Prepare(cache, cancellation);
        string reference = WorkerDependencyReference(taskId, dependencyId);
        await Text(cache, ["fetch", "--no-tags", "--no-write-fetch-head", "--no-recurse-submodules", url, $"+refs/heads/{branch}:{reference}"], null, cancellation, transferTimeout);
        await Expect(cache, reference, commit, cancellation);
    }

    /// <inheritdoc />
    public async Task Export(string cache, string folder, string commit, CancellationToken cancellation)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            throw new RequestException($"The folder '{folder}' is not empty.");
        }

        Directory.CreateDirectory(folder);
        using TemporaryFile index = new(".index");
        Dictionary<string, string> environment = Detached(cache, folder, index.Path);
        // A workspace's own repository makes links, which could lead the file tools of whoever reads the folder anywhere.
        List<string> plain = ["-c", "core.symlinks=false", "-c", "core.fsmonitor=false", "-c", $"core.hooksPath={Path.Combine(Path.GetFullPath(cache), "no-hooks")}"];
        await Text(folder, [.. plain, "read-tree", Commit(commit)], environment, cancellation);
        await Text(folder, [.. plain, "checkout-index", "--all", "--force"], environment, cancellation, transferTimeout);
        RemoveNamed(folder, name => IsToolConfiguration(name));
    }

    /// <inheritdoc />
    public async Task<string?> Collect(string cache, string folder, Guid taskId, string baseCommit, string message, CancellationToken cancellation)
    {
        Own(cache);
        if (!Directory.Exists(folder))
        {
            throw new RequestException("The folder of the task is gone.");
        }

        // git looks into a nested repository while adding files and runs whatever its configuration says, so none may be left.
        RemoveNamed(folder, name => string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase));
        using TemporaryFile index = new(".index");
        Dictionary<string, string> environment = Detached(cache, folder, index.Path);
        await Text(folder, ["read-tree", Commit(baseCommit)], environment, cancellation);
        List<(string Entry, string Path)> submodules = [.. (await Text(folder, ["ls-files", "--stage", "-z"], environment, cancellation, null, true)).Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(line => line.StartsWith("160000 ", StringComparison.Ordinal)).Select(line => (line[7..line.IndexOf(' ', 7)], line[(line.IndexOf('\t') + 1)..]))];

        // Submodules stay as the base has them: git is kept from looking inside them and their entries are put back unchanged.
        foreach ((_, string path) in submodules)
        {
            await Text(folder, ["update-index", "--force-remove", "--", path], environment, cancellation);
        }

        List<string> excluded = [.. toolDirectories.Select(name => $":(exclude,glob,icase)**/{name}/**"), .. toolDirectories.Concat(toolFiles).Select(name => $":(exclude,glob,icase)**/{name}"), .. submodules.Select(submodule => $":(exclude,literal){submodule.Path}")];
        await Text(folder, ["-c", "core.fsmonitor=false", "-c", $"core.hooksPath={Path.Combine(cache, "no-hooks")}", "add", "-A", "--", ".", .. excluded], environment, cancellation, transferTimeout);

        foreach ((string entry, string path) in submodules)
        {
            await Text(folder, ["update-index", "--add", "--cacheinfo", $"160000,{entry},{path}"], environment, cancellation);
        }

        string tree = await Text(folder, ["write-tree"], environment, cancellation);

        if (tree == await Text(cache, ["rev-parse", $"{baseCommit}^{{tree}}"], null, cancellation))
        {
            return null;
        }

        string commit = await Text(cache, ["commit-tree", tree, "-p", baseCommit, "-m", message], identity, cancellation);
        await Text(cache, ["update-ref", $"refs/results/{taskId:N}", commit], null, cancellation);
        return commit;
    }

    /// <inheritdoc />
    public Task<ReadOnlyMemory<byte>> BundleResult(string cache, Guid taskId, string baseCommit, CancellationToken cancellation)
    {
        Own(cache);
        return Pack(cache, [$"refs/results/{taskId:N}", $"^{Commit(baseCommit)}"], cancellation);
    }

    /// <inheritdoc />
    public Task PushResult(string cache, string url, Guid taskId, string branch, CancellationToken cancellation)
    {
        Own(cache);
        RequireAllowed(url);
        return Push(cache, url, $"refs/results/{taskId:N}", branch, cancellation);
    }

    /// <inheritdoc />
    public async Task Forget(string cache, Guid taskId, CancellationToken cancellation)
    {
        Own(cache);
        if (!Directory.Exists(cache))
        {
            return;
        }

        await Git(cache, ["update-ref", "-d", WorkerReference(taskId)], cancellation);
        await Git(cache, ["update-ref", "-d", $"refs/results/{taskId:N}"], cancellation);

        foreach (string reference in await References(cache, $"refs/task-dependencies/{taskId:N}/", cancellation))
        {
            await Git(cache, ["update-ref", "-d", reference], cancellation);
        }
    }

    /// <inheritdoc />
    public async Task<bool> Has(string folder, string commit, CancellationToken cancellation) => hash.IsMatch(commit) && (await Git(folder, ["cat-file", "-e", $"{commit}^{{commit}}"], cancellation)).ExitCode == 0;

    private void Own(string cache) => caches[Path.GetFullPath(cache)] = true;

    // The caches are bare repositories, which git is only told to work in by name: a workspace laid out as one is refused.
    private Task<GitOutput> Git(string folder, IReadOnlyList<string> arguments, CancellationToken cancellation, TimeSpan? limit = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        Dictionary<string, string> given = environment is null ? [] : new(environment);

        if (caches.ContainsKey(Path.GetFullPath(folder)))
        {
            given.TryAdd("GIT_DIR", Path.GetFullPath(folder));
        }

        return git.Run(folder, arguments, given, cancellation, limit);
    }

    private async Task<List<string>> References(string folder, string prefix, CancellationToken cancellation)
    {
        GitOutput listed = await Git(folder, ["for-each-ref", "--format=%(refname)", prefix], cancellation);
        return listed.ExitCode == 0 ? [.. listed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] : [];
    }

    private async Task Prepare(string cache, CancellationToken cancellation)
    {
        if (File.Exists(Path.Combine(cache, "HEAD")))
        {
            return;
        }

        Directory.CreateDirectory(cache);
        await Text(cache, ["init", "--bare", "--quiet"], null, cancellation);
        await Text(cache, ["config", "core.symlinks", "false"], null, cancellation);
        await Text(cache, ["config", "core.autocrlf", "false"], null, cancellation);
    }

    private async Task<(string Commit, string Branch)> Adopt(string folder, Guid taskId, string baseCommit, string branch, CancellationToken cancellation)
    {
        string commit = await Text(folder, ["rev-parse", "--verify", $"{ResultReference(taskId)}^{{commit}}"], null, cancellation);
        string parents = await Text(folder, ["rev-list", "--parents", "-n", "1", commit], null, cancellation);

        if (!parents.Split(' ').Skip(1).SequenceEqual([Commit(baseCommit)]))
        {
            throw new RequestException("The result does not build on the code of the task, so it was not taken.");
        }

        string[] changed = (await Text(folder, ["diff", "--name-only", "--no-renames", "-z", Commit(baseCommit), commit], null, cancellation, null, true)).Split('\0', StringSplitOptions.RemoveEmptyEntries);

        if (changed.FirstOrDefault(path => path.Split('/').Any(IsToolConfiguration)) is { } configuration)
        {
            throw new RequestException($"The result changes the configuration of an AI tool ({configuration}), which could run commands on this machine, so it was not taken.");
        }

        string name = branch;

        for (int suffix = 2; (await Git(folder, ["rev-parse", "--verify", "--quiet", $"refs/heads/{name}"], cancellation)).ExitCode == 0; suffix++)
        {
            name = $"{branch}-{suffix}";
        }

        await Text(folder, ["update-ref", $"refs/heads/{name}", commit], null, cancellation);
        return (commit, name);
    }

    private async Task Expect(string cache, string reference, string commit, CancellationToken cancellation)
    {
        if (await Text(cache, ["rev-parse", "--verify", $"{reference}^{{commit}}"], null, cancellation) != commit)
        {
            throw new RequestException("The code that arrived is not the code of the task.");
        }
    }

    private async Task<ReadOnlyMemory<byte>> Pack(string folder, IReadOnlyList<string> revisions, CancellationToken cancellation)
    {
        using TemporaryFile file = new(".bundle");
        GitOutput made = await Git(folder, ["bundle", "create", file.Path, .. revisions], cancellation, transferTimeout);

        if (made.ExitCode != 0)
        {
            return made.Error.Contains("empty bundle", StringComparison.OrdinalIgnoreCase) ? ReadOnlyMemory<byte>.Empty : throw new RequestException(Failure(made));
        }

        if (new FileInfo(file.Path).Length > maxBundle)
        {
            throw new RequestException($"The code is larger than the {maxBundle / 1024 / 1024} MB a package may hold.");
        }

        return await File.ReadAllBytesAsync(file.Path, cancellation);
    }

    private void RequireAllowed(string url)
    {
        bool network = url.StartsWith("https://", StringComparison.Ordinal) || url.StartsWith("http://", StringComparison.Ordinal) || url.StartsWith("ssh://", StringComparison.Ordinal) || url.StartsWith("git://", StringComparison.Ordinal) || scp.IsMatch(url);

        if (url.StartsWith('-') || url.Contains("::", StringComparison.Ordinal) || !network && !AllowLocalRemotes)
        {
            throw new RequestException("The remote of the project is not a network address, so this worker does not fetch from it.");
        }
    }

    // Only the server's own cache configures git here: no configuration of the user is read, so nothing the task's files name can start a program the user configured.
    private Dictionary<string, string> Detached(string cache, string folder, string index) => new() { ["GIT_DIR"] = Path.GetFullPath(cache), ["GIT_WORK_TREE"] = Path.GetFullPath(folder), ["GIT_INDEX_FILE"] = index, ["GIT_CONFIG_GLOBAL"] = Path.Combine(Path.GetFullPath(cache), "no-global-config"), ["GIT_CONFIG_NOSYSTEM"] = "1" };

    private bool IsToolConfiguration(string name) => toolDirectories.Concat(toolFiles).Contains(name, StringComparer.OrdinalIgnoreCase);

    // Symbolic links are removed when they match but never followed.
    private void RemoveNamed(string folder, Func<string, bool> matches)
    {
        foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
        {
            bool directory = entry is DirectoryInfo && entry.LinkTarget is null;

            if (matches(entry.Name))
            {
                if (directory)
                {
                    ((DirectoryInfo)entry).Delete(true);
                }
                else
                {
                    entry.Delete();
                }
            }
            else if (directory)
            {
                RemoveNamed(entry.FullName, matches);
            }
        }
    }

    private async Task<string> IndexPath(string folder, CancellationToken cancellation) => await Text(folder, ["rev-parse", "--path-format=absolute", "--git-path", "index"], null, cancellation);

    private void CopyIndex(string index, string copy)
    {
        if (File.Exists(index))
        {
            File.Copy(index, copy, true);
        }
    }

    private async Task<string> WorkingTree(string folder, string index, Dictionary<string, string>? extra, CancellationToken cancellation)
    {
        using TemporaryFile copy = new(".index");
        CopyIndex(index, copy.Path);
        Dictionary<string, string> environment = new(extra ?? []) { ["GIT_INDEX_FILE"] = copy.Path };
        await Text(folder, ["add", "-A"], environment, cancellation, transferTimeout);
        return await Text(folder, ["write-tree"], environment, cancellation);
    }

    private async Task<string> Text(string folder, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellation, TimeSpan? timeout = null, bool raw = false)
    {
        GitOutput result = await Git(folder, arguments, cancellation, timeout, environment);

        if (result.ExitCode != 0)
        {
            throw new RequestException(Failure(result)) { IsTemporary = true };
        }

        return raw ? result.Output : result.Output.Trim();
    }

    private string Failure(GitOutput result) => (result.Error.Trim().Length > 0 ? result.Error : result.Output).Trim() is { Length: > 0 } text ? text : "Git failed.";

    private string Commit(string commit) => hash.IsMatch(commit) ? commit : throw new RequestException("A commit of the package is not valid.");

    private bool SameFolder(string first, string second) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private string BaseReference(Guid taskId) => $"refs/auto-remote/tasks/{taskId:N}";

    private string ResultReference(Guid taskId) => $"refs/auto-remote/results/{taskId:N}";

    private string WorkerReference(Guid taskId) => $"refs/tasks/{taskId:N}";

    private string DependencyReferences(Guid taskId) => $"refs/auto-remote/dependencies/{taskId:N}/";

    private string DependencyReference(Guid taskId, Guid dependencyId) => $"{DependencyReferences(taskId)}{dependencyId:N}";

    private string WorkerDependencyReference(Guid taskId, Guid dependencyId) => $"refs/task-dependencies/{taskId:N}/{dependencyId:N}";

    private sealed class TemporaryFile(string extension) : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"auto-remote-swarm-{Guid.NewGuid():N}{extension}");

        public void Dispose() => File.Delete(Path);
    }
}
