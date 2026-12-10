namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Isolated workspaces: each has its own Incus virtual machine with its own disk, which holds the workspace's files. The server reaches the files through a mount of the machine's workspace folder, and runs the AI's commands, git and scripts inside the machine, so nothing the AI or a guest runs touches the server's computer.
/// </summary>
internal interface IIsolation : IToolProcessStarter
{
    /// <summary>
    /// Takes the settings of the server.
    /// </summary>
    /// <param name="config">The settings.</param>
    void Open(ServerConfig config);

    /// <summary>
    /// Tells whether isolation can be used and what the machine of a workspace holds.
    /// </summary>
    /// <param name="workspaceId">The workspace whose snapshots are listed, or <see langword="null" /> for none.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The status, with a notice for the user when Incus cannot be used.</returns>
    Task<IsolationStatus> Status(Guid? workspaceId, CancellationToken cancellation);

    /// <summary>
    /// Creates the virtual machine of a workspace, copies the workspace's folder into it and mounts it.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="hostFolder">The workspace's folder on the server, which is left as it is.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>Where the workspace lives now.</returns>
    /// <exception cref="RequestException">Incus cannot be used or the machine could not be made.</exception>
    Task<IsolatedWorkspace> Make(Guid id, string hostFolder, CancellationToken cancellation);

    /// <summary>
    /// Brings the machine of a workspace that was isolated before back up and mounts it, which is done when the server starts.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="isolated">Where it lives.</param>
    void Attach(Guid id, IsolatedWorkspace isolated);

    /// <summary>
    /// Unmounts and deletes the machine of a workspace.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the machine is gone.</returns>
    Task Delete(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Takes a snapshot of the machine of a workspace.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="name">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the snapshot exists.</returns>
    Task Snapshot(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Resets the machine of a workspace, and with it every file, to a snapshot.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="name">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the machine runs again with the files of the snapshot.</returns>
    Task Reset(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Deletes a snapshot of the machine of a workspace.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="name">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the snapshot is gone.</returns>
    Task DeleteSnapshot(Guid id, string name, CancellationToken cancellation);

    /// <summary>
    /// Stores a git credential inside the machine of a workspace, where no other workspace can use it.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="address">The host or the address of the repository the credential is for.</param>
    /// <param name="user">The user name.</param>
    /// <param name="secret">The password or token.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the credential is stored.</returns>
    Task SetGitCredential(Guid id, string address, string user, string secret, CancellationToken cancellation);

    /// <summary>
    /// Runs a command in the machine of a workspace and waits for it.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="folder">The folder to run in, as a path in the machine.</param>
    /// <param name="command">The command line for a POSIX shell.</param>
    /// <param name="cancellation">Cancels the command.</param>
    /// <returns>The exit code and what the command printed.</returns>
    Task<(int ExitCode, string Output)> Run(Guid id, string folder, string command, CancellationToken cancellation);

    /// <summary>
    /// Tells whether a folder is inside an isolated workspace.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns><see langword="true" /> if a command started there must run in the machine.</returns>
    bool Contains(string folder);

    /// <summary>
    /// Tells whether an isolated workspace's files are mounted and its machine is not being made or reset, so work may run in it.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <returns><see langword="true" /> when it is ready.</returns>
    bool IsReady(Guid id);

    /// <summary>
    /// Turns a path that a program in a machine reported into the path on the host.
    /// </summary>
    /// <param name="folder">The folder the program ran for.</param>
    /// <param name="path">The path it reported.</param>
    /// <returns>The host path, the path unchanged for a folder that is not isolated, or <see langword="null" /> when it leads out of the workspace.</returns>
    string? FromMachine(string folder, string path);

    /// <summary>
    /// Moves a process that was meant to run on the server into the machine of the workspace it works in, or leaves it as it is when it works elsewhere.
    /// </summary>
    /// <param name="start">What would be started.</param>
    /// <returns>What to start instead.</returns>
    ProcessStartInfo Place(ProcessStartInfo start);
}

/// <summary>
/// The default <see cref="IIsolation" />.
/// </summary>
/// <param name="create">Makes the Incus layer for the settings of the server.</param>
/// <param name="runner">Runs the helper commands that are not Incus.</param>
/// <param name="log">Where the server tells what it does.</param>
internal sealed class Isolation(Func<ServerConfig, IIncus> create, ICommandRunner runner, ILog log) : IIsolation, IDisposable
{
    private readonly string workFolder = "/work";

    private readonly string initialSnapshot = "initial";

    // Incus leaves a program in the machine running when its client is killed, so each one says in the machine whether it is still running and a watcher on the host, which is no child of the client and so outlives it, ends what was started if the client goes first.
    private readonly string tether = "run=$1; incus=$2; machine=$3; cleanup=$4; shift 4; ( ( while kill -0 $$ 2>/dev/null; do sleep 1; done; sleep 1; \"$incus\" exec \"$machine\" -- sh -c \"$cleanup\" sh \"$run\" ) </dev/null >/dev/null 2>&1 & ); exec \"$incus\" \"$@\"";

    private readonly string tracked = "touch \"/run/$AUTO_REMOTE_RUN\" 2>/dev/null; \"$@\"; code=$?; rm -f \"/run/$AUTO_REMOTE_RUN\"; exit $code";

    private readonly string cleanup = "[ -f \"/run/$1\" ] || exit 0; for pass in 1 2; do for process in /proc/[0-9]*; do grep -qzx \"AUTO_REMOTE_RUN=$1\" \"$process/environ\" 2>/dev/null && kill -KILL \"${process#/proc/}\" 2>/dev/null; done; done; rm -f \"/run/$1\"";

    private readonly ConcurrentDictionary<Guid, IsolatedWorkspace> workspaces = new();

    private readonly ConcurrentDictionary<string, Process> mounts = new();

    private readonly SemaphoreSlim gate = new(1, 1);

    private readonly CancellationTokenSource stopping = new();

    private ServerConfig? settings;

    private IIncus? incus;

    private readonly ConcurrentDictionary<Guid, bool> busy = new();

    private bool networkReady;

    private Task? watching;

    private ServerConfig Config => settings ?? throw new InvalidOperationException("Isolation is not set up yet.");

    /// <inheritdoc />
    public void Open(ServerConfig config)
    {
        settings = config;
        incus = create(config);
        watching ??= Watch();
    }

    /// <inheritdoc />
    public async Task<IsolationStatus> Status(Guid? workspaceId, CancellationToken cancellation)
    {
        string? notice = await Machines().Check(cancellation);
        IReadOnlyList<string> snapshots = notice is null && workspaceId is { } id && workspaces.TryGetValue(id, out IsolatedWorkspace? isolated) ? await Machines().Snapshots(isolated.Instance, cancellation) : [];
        return new IsolationStatus { Available = notice is null, Notice = notice, IsIsolated = workspaceId is { } known && workspaces.ContainsKey(known), Snapshots = snapshots };
    }

    /// <inheritdoc />
    public async Task<IsolatedWorkspace> Make(Guid id, string hostFolder, CancellationToken cancellation)
    {
        if (await Machines().Check(cancellation) is { } notice)
        {
            throw new RequestException(notice);
        }

        if (!Directory.Exists(hostFolder))
        {
            throw new RequestException($"The folder '{hostFolder}' does not exist.");
        }

        // The mount keeps the folder's name, which is the workspace's name.
        IsolatedWorkspace isolated = new($"arm-{id:N}"[..16], Path.Combine(Config.DataFolder, "isolated", id.ToString("N"), Path.GetFileName(Path.TrimEndingDirectorySeparator(hostFolder))));

        if (workspaces.ContainsKey(id) || !busy.TryAdd(id, true))
        {
            throw new RequestException("The workspace is already being made isolated.");
        }

        try
        {
            using (await Lock(cancellation))
            {
                if (!networkReady)
                {
                    await Machines().PrepareNetwork(Config.Port, cancellation);
                    networkReady = true;
                }

                // A machine of this name that no workspace has is left over from an attempt the server did not finish.
                if (await Machines().Exists(isolated.Instance, cancellation))
                {
                    log.Write($"Removing the unfinished machine {isolated.Instance}");
                    await Machines().Delete(isolated.Instance, cancellation);
                }

                try
                {
                    log.Write($"Making the isolated workspace {isolated.Instance}");
                    await Machines().Create(isolated.Instance, cancellation);
                    await WaitUntilReady(isolated.Instance, cancellation);
                    await Provision(isolated.Instance, cancellation);
                    await Push(isolated.Instance, hostFolder, cancellation);
                    await Mount(isolated, cancellation);
                    await Machines().Snapshot(isolated.Instance, initialSnapshot, cancellation);
                }
                catch
                {
                    await Discard(isolated);
                    throw;
                }
            }

            workspaces[id] = isolated;
            return isolated;
        }
        finally
        {
            busy.TryRemove(id, out _);
        }
    }

    /// <inheritdoc />
    public bool IsReady(Guid id) => workspaces.TryGetValue(id, out IsolatedWorkspace? isolated) && !busy.ContainsKey(id) && IsMounted(isolated.MountFolder);

    /// <inheritdoc />
    public bool Confines(string workspaceFolder) => Locate(workspaceFolder) is not null;

    /// <inheritdoc />
    public string? FromMachine(string folder, string path)
    {
        if (Locate(folder) is not { } isolated)
        {
            return path;
        }

        string? mapped = !Path.IsPathRooted(path) ? Path.Combine(folder, path) : path == workFolder ? isolated.MountFolder : path.StartsWith(workFolder + "/", StringComparison.Ordinal) ? isolated.MountFolder + path[workFolder.Length..] : null;
        string? full = mapped is null ? null : Path.GetFullPath(mapped);
        return full is not null && (full == isolated.MountFolder || full.StartsWith(isolated.MountFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal)) ? full : null;
    }

    /// <inheritdoc />
    public void Attach(Guid id, IsolatedWorkspace isolated)
    {
        workspaces[id] = isolated;
        _ = Revive(isolated);
    }

    /// <inheritdoc />
    public async Task Delete(Guid id, CancellationToken cancellation)
    {
        if (!workspaces.TryGetValue(id, out IsolatedWorkspace? isolated))
        {
            return;
        }

        // Forgetting a machine that cannot be deleted now would leave it behind for good.
        if (await Machines().Check(cancellation) is { } notice)
        {
            throw new RequestException($"The virtual machine cannot be deleted. {notice}");
        }

        workspaces.TryRemove(id, out _);
        await Unmount(isolated.MountFolder);

        if (await Machines().Exists(isolated.Instance, cancellation))
        {
            await Machines().Delete(isolated.Instance, cancellation);
        }

        TryDelete(Path.GetDirectoryName(isolated.MountFolder)!);
    }

    /// <inheritdoc />
    public async Task Snapshot(Guid id, string name, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);
        await Machines().Snapshot(isolated.Instance, Checked(name), cancellation);
    }

    /// <inheritdoc />
    public async Task Reset(Guid id, string name, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);

        string checkedName = Checked(name);

        if (!busy.TryAdd(id, true))
        {
            throw new RequestException("The workspace's virtual machine is busy.");
        }

        try
        {
            using (await Lock(cancellation))
            {
                await Unmount(isolated.MountFolder);
                await Machines().Restore(isolated.Instance, checkedName, cancellation);
                await WaitUntilReady(isolated.Instance, cancellation);
                await Mount(isolated, cancellation);
            }
        }
        finally
        {
            busy.TryRemove(id, out _);
        }
    }

    /// <inheritdoc />
    public Task DeleteSnapshot(Guid id, string name, CancellationToken cancellation) => Machines().DeleteSnapshot(Find(id).Instance, Checked(name), cancellation);

    /// <inheritdoc />
    public async Task SetGitCredential(Guid id, string address, string user, string secret, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);
        string host = Uri.TryCreate(address.Contains("://", StringComparison.Ordinal) ? address : $"https://{address}", UriKind.Absolute, out Uri? uri) ? uri.Authority : throw new RequestException("The host of the repository is not valid.");
        string line = $"{uri.Scheme}://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(secret)}@{host}";
        IReadOnlyList<string> arguments = Machines().Exec(isolated.Instance, "/root", new Dictionary<string, string> { ["AR_CREDENTIAL"] = line, ["AR_HOST"] = host }, ["sh", "-c", "umask 077; git config --global credential.helper store; grep -v \"@$AR_HOST\\$\" ~/.git-credentials > ~/.git-credentials.new 2>/dev/null; printf '%s\\n' \"$AR_CREDENTIAL\" >> ~/.git-credentials.new; mv ~/.git-credentials.new ~/.git-credentials"]);
        (int code, string output) = await runner.Run(Config.IncusCommand, arguments, cancellation);

        if (code != 0)
        {
            throw new RequestException($"The credential could not be stored: {output.Trim()}");
        }
    }

    /// <inheritdoc />
    public async Task<(int ExitCode, string Output)> Run(Guid id, string folder, string command, CancellationToken cancellation) => await runner.Run(Config.IncusCommand, Machines().Exec(Find(id).Instance, folder, new Dictionary<string, string>(), ["sh", "-c", command]), cancellation);

    /// <inheritdoc />
    public bool Contains(string folder) => Locate(folder) is not null;

    /// <inheritdoc />
    public ProcessStartInfo Place(ProcessStartInfo start)
    {
        if (Locate(start.WorkingDirectory) is not { } isolated)
        {
            return start;
        }

        Dictionary<string, string> environment = [];

        foreach (KeyValuePair<string, string?> pair in start.Environment)
        {
            if (pair.Value is not null && pair.Key is not ("PATH" or "HOME" or "USER" or "LOGNAME" or "SHELL" or "PWD" or "OLDPWD") && Environment.GetEnvironmentVariable(pair.Key) != pair.Value)
            {
                environment[pair.Key] = Mapped(isolated, pair.Value);
            }
        }

        IReadOnlyList<string> program = [Path.IsPathRooted(start.FileName) ? Path.GetFileName(start.FileName) : start.FileName, .. start.ArgumentList.Select(argument => Mapped(isolated, argument))];
        ProcessStartInfo placed = Tethered(isolated, Mapped(isolated, start.WorkingDirectory), environment, program);
        placed.RedirectStandardInput = start.RedirectStandardInput;
        placed.RedirectStandardOutput = start.RedirectStandardOutput;
        placed.RedirectStandardError = start.RedirectStandardError;
        placed.StandardOutputEncoding = start.StandardOutputEncoding;
        placed.StandardErrorEncoding = start.StandardErrorEncoding;

        return placed;
    }

    /// <inheritdoc />
    public Process Start(string workspaceFolder, string workingFolder, string command)
    {
        ProcessStartInfo start = new("/bin/sh") { WorkingDirectory = workspaceFolder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(command);

        if (Locate(workspaceFolder) is { } isolated)
        {
            string folder = Path.IsPathRooted(workingFolder) ? Mapped(isolated, workingFolder) : Path.GetRelativePath("/", Path.Combine(workFolder, workingFolder));
            string inside = Path.IsPathRooted(folder) ? folder : $"/{folder}";
            ProcessStartInfo placed = Tethered(isolated, inside, new Dictionary<string, string>(), ["/bin/sh", "-c", command]);
            placed.RedirectStandardInput = true;
            placed.RedirectStandardOutput = true;
            placed.RedirectStandardError = true;

            start = placed;
        }
        else
        {
            start.WorkingDirectory = workingFolder;
        }

        Process process = new() { StartInfo = start };

        try
        {
            process.Start();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            throw new InvalidOperationException($"The command could not be started: {exception.Message}");
        }

        return process;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        stopping.Cancel();

        foreach (Process process in mounts.Values)
        {
            Kill(process);
        }

        foreach (IsolatedWorkspace isolated in workspaces.Values)
        {
            _ = Unmount(isolated.MountFolder);
        }
    }

    private ProcessStartInfo Tethered(IsolatedWorkspace isolated, string folder, IReadOnlyDictionary<string, string> environment, IReadOnlyList<string> program)
    {
        string run = $"auto-remote-{Guid.NewGuid():N}";
        Dictionary<string, string> marked = new(environment) { ["AUTO_REMOTE_RUN"] = run };
        ProcessStartInfo start = new("/bin/sh");

        foreach (string argument in (string[])["-c", tether, "sh", run, Config.IncusCommand, isolated.Instance, cleanup, .. Machines().Exec(isolated.Instance, folder, marked, ["sh", "-c", tracked, "sh", .. program])])
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private IIncus Machines() => incus ?? throw new InvalidOperationException("Isolation is not set up yet.");

    private IsolatedWorkspace Find(Guid id) => workspaces.TryGetValue(id, out IsolatedWorkspace? isolated) ? isolated : throw new RequestException("The workspace is not isolated.");

    private IsolatedWorkspace? Locate(string folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return workspaces.Values.FirstOrDefault(isolated => full == isolated.MountFolder || full.StartsWith(isolated.MountFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private string Mapped(IsolatedWorkspace isolated, string text) => text.Replace(isolated.MountFolder, workFolder, StringComparison.Ordinal);

    private string Checked(string name) => Regex.IsMatch(name, "^[A-Za-z0-9][A-Za-z0-9_.-]{0,62}$") ? name : throw new RequestException("A snapshot name uses letters, digits, dots, dashes and underscores, and is at most 63 characters.");

    private async Task<IDisposable> Lock(CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        return new Release(gate);
    }

    private async Task WaitUntilReady(string instance, CancellationToken cancellation)
    {
        for (int attempt = 0; attempt < 90; attempt++)
        {
            (int code, _) = await runner.Run(Config.IncusCommand, Machines().Exec(instance, "/", new Dictionary<string, string>(), ["true"]), cancellation);

            if (code == 0)
            {
                return;
            }

            await Task.Delay(2000, cancellation);
        }

        throw new RequestException("The virtual machine did not start in time.");
    }

    private async Task Provision(string instance, CancellationToken cancellation)
    {
        string script = "set -e; mkdir -p /work; for i in 1 2 3 4 5 6 7 8 9 10; do getent hosts archive.ubuntu.com >/dev/null 2>&1 && break; sleep 2; done; apt-get update -qq; DEBIAN_FRONTEND=noninteractive apt-get install -y -qq git ca-certificates curl sudo build-essential; git config --global --add safe.directory '*'";
        (int code, string output) = await runner.Run(Config.IncusCommand, Machines().Exec(instance, "/", new Dictionary<string, string>(), ["sh", "-c", script]), cancellation);

        if (code != 0)
        {
            throw new RequestException($"The virtual machine could not be set up (does it have network access? on a host with a firewall such as ufw the bridge needs DHCP, DNS and routing allowed): {output.Trim()}");
        }

        await runner.Run(Config.IncusCommand, Machines().Exec(instance, "/", new Dictionary<string, string>(), ["sh", "-c", "DEBIAN_FRONTEND=noninteractive apt-get install -y -qq dotnet-sdk-10.0 || DEBIAN_FRONTEND=noninteractive apt-get install -y -qq dotnet-sdk-8.0 || true"]), cancellation);

        // Commits in the machine are made under the same name as on the host.
        foreach (string key in new[] { "user.name", "user.email" })
        {
            (int found, string value) = await runner.Run("git", ["config", "--global", key], cancellation);

            if (found == 0 && value.Trim().Length > 0)
            {
                await runner.Run(Config.IncusCommand, Machines().Exec(instance, "/", new Dictionary<string, string> { ["AR_VALUE"] = value.Trim() }, ["sh", "-c", $"git config --global {key} \"$AR_VALUE\""]), cancellation);
            }
        }
    }

    private async Task Push(string instance, string hostFolder, CancellationToken cancellation)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(hostFolder));
        (int code, string output) = await runner.Run(Config.IncusCommand, ["file", "push", "--recursive", "--create-dirs", Path.TrimEndingDirectorySeparator(hostFolder), $"{instance}/tmp/"], cancellation);

        if (code != 0)
        {
            throw new RequestException($"The files could not be copied into the virtual machine: {output.Trim()}");
        }

        (code, output) = await runner.Run(Config.IncusCommand, Machines().Exec(instance, "/", new Dictionary<string, string> { ["AR_NAME"] = name }, ["sh", "-c", "mkdir -p /work && cp -a \"/tmp/$AR_NAME/.\" /work/ && chown -R root:root /work && rm -rf \"/tmp/$AR_NAME\""]), cancellation);

        if (code != 0)
        {
            throw new RequestException($"The files could not be placed in the virtual machine: {output.Trim()}");
        }
    }

    private bool IsMounted(string folder) => File.ReadLines("/proc/self/mountinfo").Any(line => line.Split(' ') is { Length: > 4 } parts && parts[4] == folder);

    // sshfs resolves symbolic links inside the machine with this, so a link the machine's AI makes never leads to a file of the host.
    private string Shim()
    {
        string bin = Path.Combine(Config.DataFolder, "isolated", "bin");
        string sshfs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Where(folder => folder != bin).Select(folder => Path.Combine(folder, "sshfs")).FirstOrDefault(File.Exists)
            ?? throw new RequestException("Isolated workspaces need sshfs, which is not installed on this server.");
        string shim = Path.Combine(bin, "sshfs");
        Directory.CreateDirectory(bin);
        File.WriteAllText(shim, $"#!/bin/sh\nexec '{sshfs.Replace("'", "'\\''")}' -o follow_symlinks \"$@\"\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(shim, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return bin;
    }

    private bool FollowsLinks(string folder) => Directory.EnumerateDirectories("/proc").Any(process =>
    {
        try
        {
            string[] arguments = File.ReadAllText(Path.Combine(process, "cmdline")).Split('\0');
            return arguments.Contains(folder) && arguments.Contains("follow_symlinks");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    });

    private async Task Mount(IsolatedWorkspace isolated, CancellationToken cancellation)
    {
        // A dead mount is removed before the folder is touched, which would fail on it.
        if (IsMounted(isolated.MountFolder))
        {
            await Unmount(isolated.MountFolder);
        }

        Directory.CreateDirectory(isolated.MountFolder);
        string shim = Shim();

        ProcessStartInfo start = new(Config.IncusCommand) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        start.ArgumentList.Add("file");
        start.ArgumentList.Add("mount");
        start.ArgumentList.Add($"{isolated.Instance}/work");
        start.ArgumentList.Add(isolated.MountFolder);
        start.Environment["PATH"] = $"{shim}{Path.PathSeparator}{start.Environment["PATH"]}";
        Process process = Process.Start(start) ?? throw new RequestException("The files of the virtual machine could not be mounted.");
        _ = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        mounts[isolated.MountFolder] = process;

        for (int attempt = 0; attempt < 80; attempt++)
        {
            if (IsMounted(isolated.MountFolder))
            {
                if (FollowsLinks(isolated.MountFolder))
                {
                    return;
                }

                await Unmount(isolated.MountFolder);
                throw new RequestException("The files of the virtual machine were mounted without resolving links inside it, which would not be safe. Incus must use the sshfs on the server's PATH.");
            }

            if (process.HasExited)
            {
                throw new RequestException($"The files of the virtual machine could not be mounted (sshfs is needed): {(await errors).Trim()}");
            }

            await Task.Delay(250, cancellation);
        }

        Kill(process);
        throw new RequestException("The files of the virtual machine were not mounted in time.");
    }

    private async Task Unmount(string folder)
    {
        if (mounts.TryRemove(folder, out Process? process))
        {
            Kill(process);
        }

        foreach (string command in new[] { "fusermount3", "fusermount" })
        {
            try
            {
                (int code, _) = await runner.Run(command, ["-u", "-z", folder], CancellationToken.None);

                if (code == 0)
                {
                    return;
                }
            }
            catch (Exception exception) when (exception is Win32Exception or IOException)
            {
            }
        }
    }

    private void Kill(Process process)
    {
        try
        {
            process.Kill(true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
        }
    }

    private async Task Discard(IsolatedWorkspace isolated)
    {
        await Unmount(isolated.MountFolder);

        try
        {
            await Machines().Delete(isolated.Instance, CancellationToken.None);
        }
        catch (IOException)
        {
        }

        TryDelete(Path.GetDirectoryName(isolated.MountFolder)!);
    }

    private void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !IsMounted(Path.Combine(folder, "work")))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task Revive(IsolatedWorkspace isolated)
    {
        try
        {
            using (await Lock(stopping.Token))
            {
                await runner.Run(Config.IncusCommand, ["start", isolated.Instance], stopping.Token);
                await WaitUntilReady(isolated.Instance, stopping.Token);
                await Mount(isolated, stopping.Token);
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or OperationCanceledException or Win32Exception)
        {
            log.Write($"Could not bring the isolated workspace {isolated.Instance} up: {exception.Message}");
        }
    }

    private async Task Watch()
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stopping.Token);

                foreach ((Guid _, IsolatedWorkspace isolated) in workspaces.Where(pair => !busy.ContainsKey(pair.Key) && (!IsMounted(pair.Value.MountFolder) || (mounts.TryGetValue(pair.Value.MountFolder, out Process? mount) && mount.HasExited))).ToList())
                {
                    log.Write($"Mounting {isolated.Instance} again");
                    await Revive(isolated);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
