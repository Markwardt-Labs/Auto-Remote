namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Isolated workspaces: each has its own Incus virtual machine with its own disk, which holds the workspace's files. The server reaches the files through a mount of the machine's workspace folder, and runs the AI's commands, git and scripts inside the machine, so nothing the AI runs touches the server's computer.
/// </summary>
internal interface IIsolation : IToolProcessStarter
{
    /// <summary>
    /// Gets the command line that starts the file program of Live AI in a machine.
    /// </summary>
    string FileToolCommand { get; }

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
    /// Says how the server tells whether a workspace has work going, and how it lets go of what holds the files of a machine that is about to stop.
    /// </summary>
    /// <param name="inUse">Whether a workspace, or one of its side sessions, has work going.</param>
    /// <param name="closing">Closes what is open in a workspace and its side sessions without work going.</param>
    void Guard(Func<Guid, bool> inUse, Func<Guid, Task> closing);

    /// <summary>
    /// Makes the files of an isolated workspace reachable, starting its virtual machine if it is stopped, and counts it as in use. Does nothing for a workspace that is not isolated.
    /// </summary>
    /// <param name="id">The workspace.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that ends once the files can be reached.</returns>
    /// <exception cref="RequestException">The machine could not be started or its files mounted.</exception>
    Task Use(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Does what <see cref="Use(Guid, CancellationToken)" /> does for the isolated workspace a folder belongs to, if any.
    /// </summary>
    /// <param name="folder">The folder on the host.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that ends once the files can be reached.</returns>
    /// <exception cref="RequestException">The machine could not be started or its files mounted.</exception>
    Task Use(string folder, CancellationToken cancellation);

    /// <summary>
    /// Notes that something changed the files of a workspace.
    /// </summary>
    /// <param name="id">The workspace.</param>
    void Touched(Guid id);

    /// <summary>
    /// Tells whether the files behind a folder of a machine may be changing, which raises no file system events.
    /// </summary>
    /// <param name="folder">The folder on the host.</param>
    /// <returns>Whether work is going there or just was.</returns>
    bool IsChanging(string folder);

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

    /// <summary>
    /// Makes an empty folder for the temporary files of the AI session of an isolated workspace, beside the workspace in its machine.
    /// </summary>
    /// <param name="folder">The folder of the workspace.</param>
    /// <returns>The folder as this server sees it, or <see langword="null" /> when the workspace is not isolated.</returns>
    string? TempFolder(string folder);
}

/// <summary>
/// The default <see cref="IIsolation" />.
/// </summary>
/// <remarks>Machines are started when their files or commands are needed and stopped after a while without, and only ones marked as made by this server's data folder are touched.</remarks>
/// <param name="create">Makes the Incus layer for the settings of the server.</param>
/// <param name="runner">Runs the helper commands that are not Incus.</param>
/// <param name="log">Where the server tells what it does.</param>
/// <param name="files">The program of Live AI that looks through the files in the machines, or <see langword="null" /> for the one this server holds.</param>
/// <param name="mounting">Makes what mounts the files of machines, or <see langword="null" /> for the one that uses Incus.</param>
/// <param name="time">The clock, or <see langword="null" /> for the system's.</param>
internal sealed class Isolation(Func<ServerConfig, IIncus> create, ICommandRunner runner, ILog log, IFilesProgram? files = null, Func<ServerConfig, IMachineMounts>? mounting = null, TimeProvider? time = null) : IIsolation, IDisposable
{
    private readonly string workFolder = "/work";

    private readonly string initialSnapshot = "initial";

    private readonly IFilesProgram files = files ?? new FilesProgram();

    // Incus leaves a program in the machine running when its client is killed, so each one says in the machine whether it is still running and a watcher on the host, which is no child of the client and so outlives it, ends what was started if the client goes first.
    private readonly string tether = "run=$1; incus=$2; machine=$3; cleanup=$4; shift 4; ( ( while kill -0 $$ 2>/dev/null; do sleep 1; done; sleep 1; \"$incus\" exec \"$machine\" -- sh -c \"$cleanup\" sh \"$run\" ) </dev/null >/dev/null 2>&1 & ); exec \"$incus\" \"$@\"";

    private readonly string tracked = "touch \"/run/$AUTO_REMOTE_RUN\" 2>/dev/null; \"$@\"; code=$?; rm -f \"/run/$AUTO_REMOTE_RUN\"; exit $code";

    private readonly string cleanup = "[ -f \"/run/$1\" ] || exit 0; for pass in 1 2; do for process in /proc/[0-9]*; do grep -qzx \"AUTO_REMOTE_RUN=$1\" \"$process/environ\" 2>/dev/null && kill -KILL \"${process#/proc/}\" 2>/dev/null; done; done; rm -f \"/run/$1\"";

    private readonly ConcurrentDictionary<Guid, IsolatedWorkspace> workspaces = new();

    // Machines that are up with their files mounted.
    private readonly ConcurrentDictionary<Guid, bool> awake = new();

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> used = new();

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> changed = new();

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> locks = new();

    private readonly SemaphoreSlim shared = new(1, 1);

    private readonly CancellationTokenSource stopping = new();

    private readonly TimeProvider time = time ?? TimeProvider.System;

    private readonly TimeSpan settling = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<Guid, bool> busy = new();

    private ServerConfig? settings;

    private IIncus? incus;

    private IMachineMounts? mounts;

    private IMachineSetup? setup;

    private Func<Guid, bool>? inUse;

    private Func<Guid, Task>? closing;

    private Task? watching;

    private ServerConfig Config => settings ?? throw new InvalidOperationException("Isolation is not set up yet.");

    /// <inheritdoc />
    public void Open(ServerConfig config)
    {
        // The folder marks the machines this server made, so it is written one way.
        settings = config with { DataFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(config.DataFolder)) };
        incus = create(settings);
        mounts?.Dispose();
        mounts = mounting?.Invoke(settings) ?? new MachineMounts(runner, settings);
        setup = new MachineSetup(incus, runner, settings, files, log, time);
        watching ??= Watch();
    }

    /// <inheritdoc />
    public void Guard(Func<Guid, bool> inUse, Func<Guid, Task> closing)
    {
        this.inUse = inUse;
        this.closing = closing;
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
            await RequireSpace(await Task.Run(() => Size(hostFolder), cancellation), cancellation);
            string? image;

            using (await Take(shared, cancellation))
            {
                await Machines().PrepareNetwork(Config.Port, cancellation);
                image = await Setup().BaseImage(cancellation);
            }

            // A machine of this name that no workspace has is left over from an attempt the server did not finish.
            if (await Machines().Exists(isolated.Instance, cancellation))
            {
                if (await Machines().Owner(isolated.Instance, cancellation) != Config.DataFolder)
                {
                    throw new RequestException($"A virtual machine named {isolated.Instance} already exists that this server did not make. Delete it with 'incus delete {isolated.Instance} --force' if it is not needed.");
                }

                log.Write($"Removing the unfinished machine {isolated.Instance}");
                await Machines().Delete(isolated.Instance, cancellation);
            }

            try
            {
                log.Write($"Making the isolated workspace {isolated.Instance}");
                await Machines().Create(isolated.Instance, image ?? Config.Isolation.Image, Config.DataFolder, cancellation);
                await Setup().Wait(isolated.Instance, cancellation);

                if (image is null)
                {
                    await Setup().Install(isolated.Instance, cancellation);
                }

                await Setup().Identify(isolated.Instance, cancellation);
                await Setup().Equip(isolated.Instance, cancellation);
                await Push(isolated.Instance, hostFolder, cancellation);
                await Mounts().Mount(isolated.Instance, isolated.Root, cancellation);
                await Machines().Snapshot(isolated.Instance, initialSnapshot, cancellation);
            }
            catch
            {
                await Discard(isolated);
                throw;
            }

            workspaces[id] = isolated;
            used[id] = time.GetUtcNow();
            awake[id] = true;
            return isolated;
        }
        finally
        {
            busy.TryRemove(id, out _);
        }
    }

    /// <inheritdoc />
    public async Task Use(Guid id, CancellationToken cancellation)
    {
        if (!workspaces.TryGetValue(id, out IsolatedWorkspace? isolated))
        {
            return;
        }

        used[id] = time.GetUtcNow();

        if (awake.ContainsKey(id) && Mounts().IsHealthy(isolated.Root))
        {
            return;
        }

        using (await Take(id, cancellation))
        {
            if (workspaces.ContainsKey(id) && !(awake.ContainsKey(id) && Mounts().IsHealthy(isolated.Root)))
            {
                await Wake(id, isolated, cancellation);
            }

            used[id] = time.GetUtcNow();
        }
    }

    /// <inheritdoc />
    public Task Use(string folder, CancellationToken cancellation) => Find(folder) is { } id ? Use(id, cancellation) : Task.CompletedTask;

    /// <inheritdoc />
    public void Touched(Guid id) => changed[id] = time.GetUtcNow();

    /// <inheritdoc />
    public bool IsChanging(string folder) => Find(folder) is { } id && awake.ContainsKey(id) && (InUse(id) || (changed.TryGetValue(id, out DateTimeOffset last) && time.GetUtcNow() - last < settling));

    /// <inheritdoc />
    public string FileToolCommand => Setup().FileToolCommand;

    /// <inheritdoc />
    public string? TempFolder(string folder)
    {
        if (Locate(folder) is not { } isolated)
        {
            return null;
        }

        string temporary = Path.Combine(isolated.Root, ".temp", Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));

        if (Directory.Exists(temporary))
        {
            Directory.Delete(temporary, true);
        }

        return Directory.CreateDirectory(temporary).FullName;
    }

    /// <inheritdoc />
    public bool Confines(string workspaceFolder) => Locate(workspaceFolder) is not null;

    /// <inheritdoc />
    public string? FromMachine(string folder, string path)
    {
        if (Locate(folder) is not { } isolated)
        {
            return path;
        }

        string? mapped = !Path.IsPathRooted(path) ? Path.Combine(folder, path) : path == workFolder ? isolated.Root : path.StartsWith(workFolder + "/", StringComparison.Ordinal) ? isolated.Root + path[workFolder.Length..] : null;
        string? full = mapped is null ? null : Path.GetFullPath(mapped);
        return full is not null && (full == isolated.Root || full.StartsWith(isolated.Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) ? full : null;
    }

    /// <inheritdoc />
    public void Attach(Guid id, IsolatedWorkspace isolated)
    {
        workspaces[id] = isolated;
        _ = Adopt(id, isolated);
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

        using (await Take(id, cancellation))
        {
            bool exists = await Machines().Exists(isolated.Instance, cancellation);

            if (exists ? await Refusal(isolated, cancellation) is { } refusal : !IsOwnFolder(isolated))
            {
                log.Write($"The virtual machine {isolated.Instance} of the deleted workspace is not this server's and is left alone.");
                workspaces.TryRemove(id, out _);
                return;
            }

            workspaces.TryRemove(id, out _);
            awake.TryRemove(id, out _);
            await Mounts().Unmount(isolated.Root);

            if (exists)
            {
                await Machines().Delete(isolated.Instance, cancellation);
            }

            TryDelete(isolated.Root);
        }
    }

    /// <inheritdoc />
    public async Task Snapshot(Guid id, string name, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);
        string checkedName = Checked(name);
        await RequireOwn(isolated, cancellation);
        await RequireSpace(0, cancellation);
        await Machines().Snapshot(isolated.Instance, checkedName, cancellation);
    }

    /// <inheritdoc />
    public async Task Reset(Guid id, string name, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);
        string checkedName = Checked(name);
        await RequireOwn(isolated, cancellation);

        if (!busy.TryAdd(id, true))
        {
            throw new RequestException("The workspace's virtual machine is busy.");
        }

        try
        {
            using (await Take(id, cancellation))
            {
                awake.TryRemove(id, out _);
                await Mounts().Unmount(isolated.Root);
                await Machines().Restore(isolated.Instance, checkedName, cancellation);
                // Restoring brings back the settings of the time of the snapshot, among them the mark and the limits.
                await Machines().Claim(isolated.Instance, Config.DataFolder, cancellation);
                await Wake(id, isolated, cancellation);
            }

            Touched(id);
        }
        finally
        {
            busy.TryRemove(id, out _);
        }
    }

    /// <inheritdoc />
    public async Task DeleteSnapshot(Guid id, string name, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);
        string checkedName = Checked(name);
        await RequireOwn(isolated, cancellation);
        await Machines().DeleteSnapshot(isolated.Instance, checkedName, cancellation);
    }

    /// <inheritdoc />
    public async Task SetGitCredential(Guid id, string address, string user, string secret, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);
        string host = Uri.TryCreate(address.Contains("://", StringComparison.Ordinal) ? address : $"https://{address}", UriKind.Absolute, out Uri? uri) ? uri.Authority : throw new RequestException("The host of the repository is not valid.");
        string line = $"{uri.Scheme}://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(secret)}@{host}";
        await Use(id, cancellation);
        // The secret goes in through standard input, as every user of the computer can read command lines.
        IReadOnlyList<string> arguments = Machines().Exec(isolated.Instance, "/root", new Dictionary<string, string>(), ["sh", "-c", "IFS= read -r AR_HOST; IFS= read -r AR_CREDENTIAL; umask 077; git config --global credential.helper store; grep -v \"@$AR_HOST\\$\" ~/.git-credentials > ~/.git-credentials.new 2>/dev/null; printf '%s\\n' \"$AR_CREDENTIAL\" >> ~/.git-credentials.new; mv ~/.git-credentials.new ~/.git-credentials"]);
        (int code, string output) = await runner.Feed(Config.IncusCommand, arguments, $"{host}\n{line}\n", cancellation);

        if (code != 0)
        {
            throw new RequestException($"The credential could not be stored: {output.Trim()}");
        }
    }

    /// <inheritdoc />
    public async Task<(int ExitCode, string Output)> Run(Guid id, string folder, string command, CancellationToken cancellation)
    {
        IsolatedWorkspace isolated = Find(id);
        await Use(id, cancellation);
        return await runner.Run(Config.IncusCommand, Machines().Exec(isolated.Instance, folder, new Dictionary<string, string>(), ["sh", "-c", command]), cancellation);
    }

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
        Count(isolated);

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
    public Process Start(PromptToolCommand command)
    {
        IsolatedWorkspace isolated = Locate(command.WorkspaceFolder) ?? throw new InvalidOperationException("The workspace is not isolated.");
        string folder = Mapped(isolated, Path.GetFullPath(Path.Combine(command.WorkspaceFolder, command.WorkingFolder)));
        Count(isolated);
        Dictionary<string, string> variables = command.Variables.Where(variable => variable.Value is not null).ToDictionary(variable => variable.Key, variable => Mapped(isolated, variable.Value!));

        if (command.TempFolder is { } temporary)
        {
            variables["LIVEAI_TEMP"] = Mapped(isolated, temporary);
        }

        ProcessStartInfo start = Tethered(isolated, folder, variables, ["/bin/sh", "-c", command.Command]);
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        Process process = new() { StartInfo = start.Apart() };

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

        foreach (Guid id in awake.Keys)
        {
            if (workspaces.TryGetValue(id, out IsolatedWorkspace? isolated))
            {
                _ = Mounts().Unmount(isolated.Root);
            }
        }

        mounts?.Dispose();
    }

    /// <summary>
    /// Goes over the machines that are up: mounts again what dropped, and stops those that have gone unused.
    /// </summary>
    /// <param name="cancellation">Cancels the pass.</param>
    /// <returns>A task that ends once each was seen to.</returns>
    public async Task Tend(CancellationToken cancellation)
    {
        TimeSpan idle = TimeSpan.FromMinutes(Config.Isolation.IdleMinutes);

        foreach (Guid id in awake.Keys.Where(id => !busy.ContainsKey(id)).ToList())
        {
            if (!workspaces.TryGetValue(id, out IsolatedWorkspace? isolated))
            {
                continue;
            }

            try
            {
                if (!Mounts().IsHealthy(isolated.Root))
                {
                    await Recover(id, isolated, cancellation);
                }
                else if (InUse(id))
                {
                    used[id] = changed[id] = time.GetUtcNow();
                }
                else if (idle > TimeSpan.Zero && Unused(id) >= idle)
                {
                    await Sleep(id, isolated, idle, cancellation);
                }
            }
            catch (Exception exception) when (exception is RequestException or IOException or Win32Exception)
            {
                log.Write($"The isolated workspace {isolated.Instance} could not be looked after: {exception.Message}");
            }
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

    private IMachineMounts Mounts() => mounts ?? throw new InvalidOperationException("Isolation is not set up yet.");

    private IMachineSetup Setup() => setup ?? throw new InvalidOperationException("Isolation is not set up yet.");

    private IsolatedWorkspace Find(Guid id) => workspaces.TryGetValue(id, out IsolatedWorkspace? isolated) ? isolated : throw new RequestException("The workspace is not isolated.");

    private Guid? Find(string folder) => Locate(folder) is { } isolated ? workspaces.FirstOrDefault(pair => pair.Value == isolated).Key : null;

    private bool InUse(Guid id) => busy.ContainsKey(id) || inUse?.Invoke(id) == true;

    private TimeSpan Unused(Guid id) => time.GetUtcNow() - used.GetValueOrDefault(id);

    // A copy of a data folder still names the mount folders and machines of the original, which are the original's.
    private bool IsOwnFolder(IsolatedWorkspace isolated) => isolated.Root.StartsWith(Path.Combine(Config.DataFolder, "isolated") + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private async Task<string?> Refusal(IsolatedWorkspace isolated, CancellationToken cancellation)
    {
        string? owner = await Machines().Owner(isolated.Instance, cancellation);

        if (owner is null)
        {
            return $"The virtual machine {isolated.Instance} could not be found.";
        }

        // A machine from before they were marked is this server's when the workspace is kept in its own data folder.
        if (owner.Length == 0 && IsOwnFolder(isolated))
        {
            await Machines().Claim(isolated.Instance, Config.DataFolder, cancellation);
            return null;
        }

        return owner == Config.DataFolder && IsOwnFolder(isolated) ? null : $"The virtual machine {isolated.Instance} belongs to another data folder of Auto Remote and is left alone.";
    }

    private async Task RequireOwn(IsolatedWorkspace isolated, CancellationToken cancellation)
    {
        if (await Refusal(isolated, cancellation) is { } refusal)
        {
            throw new RequestException(refusal);
        }
    }

    private async Task Wake(Guid id, IsolatedWorkspace isolated, CancellationToken cancellation)
    {
        awake.TryRemove(id, out _);

        if (await Machines().Check(cancellation) is { } notice)
        {
            throw new RequestException(notice);
        }

        await RequireOwn(isolated, cancellation);

        try
        {
            // The rules and limits are given again each time, so that a change of the settings or of the host's addresses reaches old machines.
            using (await Take(shared, cancellation))
            {
                await Machines().PrepareNetwork(Config.Port, cancellation);
            }

            bool running = await Machines().IsRunning(isolated.Instance, cancellation);

            foreach (string failure in await Machines().Apply(isolated.Instance, cancellation))
            {
                log.Write($"A setting could not be changed on {isolated.Instance}: {failure}");
            }

            if (!running)
            {
                log.Write($"Starting the virtual machine {isolated.Instance}");
                await Machines().Start(isolated.Instance, cancellation);
            }

            await Setup().Wait(isolated.Instance, cancellation);
            await Setup().Equip(isolated.Instance, cancellation);
            await Mounts().Mount(isolated.Instance, isolated.Root, cancellation);
        }
        catch (Exception exception) when (exception is IOException or Win32Exception)
        {
            throw new RequestException($"The workspace's virtual machine could not be started: {exception.Message}");
        }

        used[id] = time.GetUtcNow();
        awake[id] = true;
    }

    // A machine still up when the server starts is mounted at once; one that is stopped waits until it is needed.
    private async Task Adopt(Guid id, IsolatedWorkspace isolated)
    {
        try
        {
            using (await Take(id, stopping.Token))
            {
                if (await Refusal(isolated, stopping.Token) is { } refusal)
                {
                    log.Write(refusal);
                }
                else if (await Machines().IsRunning(isolated.Instance, stopping.Token))
                {
                    await Wake(id, isolated, stopping.Token);
                }
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or OperationCanceledException or Win32Exception)
        {
            log.Write($"Could not bring the isolated workspace {isolated.Instance} up: {exception.Message}");
        }
    }

    private async Task Recover(Guid id, IsolatedWorkspace isolated, CancellationToken cancellation)
    {
        using (await Take(id, cancellation))
        {
            if (!awake.ContainsKey(id) || Mounts().IsHealthy(isolated.Root))
            {
                return;
            }

            if (await Machines().IsRunning(isolated.Instance, cancellation))
            {
                log.Write($"Mounting {isolated.Instance} again");
                await Mounts().Mount(isolated.Instance, isolated.Root, cancellation);
            }
            else
            {
                // Stopped from outside the server, which is left so until the workspace is needed.
                awake.TryRemove(id, out _);
                await Mounts().Unmount(isolated.Root);
            }
        }
    }

    private async Task Sleep(Guid id, IsolatedWorkspace isolated, TimeSpan idle, CancellationToken cancellation)
    {
        // A command still running in the machine, such as one the AI left going, keeps it up.
        if ((await runner.Run(Config.IncusCommand, Machines().Exec(isolated.Instance, "/", new Dictionary<string, string>(), ["sh", "-c", "ls /run/auto-remote-* >/dev/null 2>&1"]), cancellation)).ExitCode == 0)
        {
            used[id] = time.GetUtcNow();
            return;
        }

        // Outside the lock, since what is being closed may be waiting to use the machine.
        if (closing is not null)
        {
            await closing(id);
        }

        using (await Take(id, cancellation))
        {
            // Taken from the awake before looking again, so that a use that comes now waits for the lock and starts the machine.
            if (!awake.TryRemove(id, out _))
            {
                return;
            }

            if (Unused(id) < idle || InUse(id))
            {
                awake[id] = true;
                return;
            }

            log.Write($"Stopping the unused virtual machine {isolated.Instance}");
            await Mounts().Unmount(isolated.Root);
            await Machines().Stop(isolated.Instance, cancellation);
        }
    }

    private async Task RequireSpace(long extra, CancellationToken cancellation)
    {
        long minimum = Bytes(Config.Isolation.MinimumFreeDisk) + extra;

        if (await Machines().FreeSpace(cancellation) is { } free && free < minimum)
        {
            throw new RequestException($"Only {Gibibytes(free)} is free where virtual machines are stored, and {Gibibytes(minimum)} is needed. Free some space, or lower isolation.minimumFreeDisk in the server's settings.");
        }
    }

    private string Gibibytes(long bytes) => $"{(bytes / (double)(1L << 30)).ToString("0.#", CultureInfo.InvariantCulture)} GiB";

    private long Bytes(string size)
    {
        Match match = Regex.Match(size, "^\\s*([0-9]+(?:\\.[0-9]+)?)\\s*(?:([KMGT])(i)?)?B?\\s*$", RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            throw new RequestException($"isolation.minimumFreeDisk is '{size}', which is not a size such as 10GiB.");
        }

        double scale = match.Groups[3].Success ? 1024 : 1000;
        int power = match.Groups[2].Success ? "KMGT".IndexOf(char.ToUpperInvariant(match.Groups[2].Value[0]), StringComparison.Ordinal) + 1 : 0;
        return (long)(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * Math.Pow(scale, power));
    }

    private long Size(string folder)
    {
        EnumerationOptions options = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        long total = 0;

        foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*", options))
        {
            try
            {
                total += file.Length;
            }
            catch (IOException)
            {
            }
        }

        return total;
    }

    private void Count(IsolatedWorkspace isolated)
    {
        if (Find(isolated.MountFolder) is { } id)
        {
            used[id] = time.GetUtcNow();
        }
    }

    private IsolatedWorkspace? Locate(string folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return workspaces.Values.FirstOrDefault(isolated => full == isolated.Root || full.StartsWith(isolated.Root + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private string Mapped(IsolatedWorkspace isolated, string text) => text.Replace(isolated.Root, workFolder, StringComparison.Ordinal);

    private string Checked(string name) => Regex.IsMatch(name, "^[A-Za-z0-9][A-Za-z0-9_.-]{0,62}$") ? name : throw new RequestException("A snapshot name uses letters, digits, dots, dashes and underscores, and is at most 63 characters.");

    private Task<IDisposable> Take(Guid id, CancellationToken cancellation) => Take(locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1)), cancellation);

    private async Task<IDisposable> Take(SemaphoreSlim gate, CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        return new Release(gate);
    }

    private async Task Push(string instance, string hostFolder, CancellationToken cancellation)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(hostFolder));
        (int code, string output) = await runner.Run(Config.IncusCommand, ["file", "push", "--recursive", "--create-dirs", Path.TrimEndingDirectorySeparator(hostFolder), $"{instance}/tmp/"], cancellation);

        if (code != 0)
        {
            throw new RequestException($"The files could not be copied into the virtual machine: {output.Trim()}");
        }

        (code, output) = await runner.Run(Config.IncusCommand, Machines().Exec(instance, "/", new Dictionary<string, string> { ["AR_NAME"] = name }, ["sh", "-c", "mkdir -p \"/work/$AR_NAME\" && cp -a \"/tmp/$AR_NAME/.\" \"/work/$AR_NAME/\" && chown -R root:root /work && rm -rf \"/tmp/$AR_NAME\""]), cancellation);

        if (code != 0)
        {
            throw new RequestException($"The files could not be placed in the virtual machine: {output.Trim()}");
        }
    }

    private async Task Discard(IsolatedWorkspace isolated)
    {
        await Mounts().Unmount(isolated.Root);

        try
        {
            await Machines().Delete(isolated.Instance, CancellationToken.None);
        }
        catch (IOException)
        {
        }

        TryDelete(isolated.Root);
    }

    private void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Mounts().IsMounted(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task Watch()
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), time, stopping.Token);
                await Tend(stopping.Token);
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
