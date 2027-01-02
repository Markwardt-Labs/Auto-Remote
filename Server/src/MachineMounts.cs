namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Mounts the files of virtual machines on the host.
/// </summary>
internal interface IMachineMounts : IDisposable
{
    /// <summary>
    /// Mounts the <c>/work</c> folder of a running machine, in place of whatever was mounted there.
    /// </summary>
    /// <param name="instance">The machine.</param>
    /// <param name="folder">Where it is mounted.</param>
    /// <param name="cancellation">Cancels the wait for the mount.</param>
    /// <returns>A task that ends once the files can be reached.</returns>
    /// <exception cref="RequestException">The files could not be mounted, or only in a way that would not be safe.</exception>
    Task Mount(string instance, string folder, CancellationToken cancellation);

    /// <summary>
    /// Unmounts a folder, which does nothing when nothing is mounted there.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>A task that ends once it is unmounted.</returns>
    Task Unmount(string folder);

    /// <summary>
    /// Tells whether something is mounted at a folder.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Whether it is.</returns>
    bool IsMounted(string folder);

    /// <summary>
    /// Tells whether a folder is mounted and what serves the mount still runs.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Whether it is.</returns>
    bool IsHealthy(string folder);
}

/// <summary>
/// Mounts the files of virtual machines with <c>incus file mount</c>, which uses sshfs.
/// </summary>
/// <param name="runner">Runs the programs that unmount.</param>
/// <param name="config">The settings of the server.</param>
internal sealed class MachineMounts(ICommandRunner runner, ServerConfig config) : IMachineMounts
{
    private readonly ConcurrentDictionary<string, Process> mounts = new();

    /// <inheritdoc />
    public async Task Mount(string instance, string folder, CancellationToken cancellation)
    {
        // A dead mount is removed before the folder is touched, which would fail on it.
        if (IsMounted(folder))
        {
            await Unmount(folder);
        }

        Directory.CreateDirectory(folder);
        string shim = Shim();

        ProcessStartInfo start = new(config.IncusCommand) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        start.ArgumentList.Add("file");
        start.ArgumentList.Add("mount");
        start.ArgumentList.Add($"{instance}/work");
        start.ArgumentList.Add(folder);
        start.Environment["PATH"] = $"{shim}{Path.PathSeparator}{start.Environment["PATH"]}";
        Process process = Process.Start(start) ?? throw new RequestException("The files of the virtual machine could not be mounted.");
        _ = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        mounts[folder] = process;

        for (int attempt = 0; attempt < 80; attempt++)
        {
            if (IsMounted(folder))
            {
                if (FollowsLinks(folder))
                {
                    return;
                }

                await Unmount(folder);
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

    /// <inheritdoc />
    public async Task Unmount(string folder)
    {
        if (mounts.TryRemove(folder, out Process? process))
        {
            Kill(process);
        }

        if (!IsMounted(folder))
        {
            return;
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

    /// <inheritdoc />
    public bool IsMounted(string folder) => File.Exists("/proc/self/mountinfo") && File.ReadLines("/proc/self/mountinfo").Any(line => line.Split(' ') is { Length: > 4 } parts && parts[4] == folder);

    /// <inheritdoc />
    public bool IsHealthy(string folder) => IsMounted(folder) && !(mounts.TryGetValue(folder, out Process? mount) && mount.HasExited);

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (string folder in mounts.Keys.ToList())
        {
            _ = Unmount(folder);
        }
    }

    // sshfs resolves symbolic links inside the machine with this, so a link the machine's AI makes never leads to a file of the host. Nothing is cached, since what runs in the machine changes files behind the mount's back.
    private string Shim()
    {
        string bin = Path.Combine(config.DataFolder, "isolated", "bin");
        string sshfs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Where(folder => folder != bin).Select(folder => Path.Combine(folder, "sshfs")).FirstOrDefault(File.Exists)
            ?? throw new RequestException("Isolated workspaces need sshfs, which is not installed on this server.");
        string shim = Path.Combine(bin, "sshfs");
        Directory.CreateDirectory(bin);
        File.WriteAllText(shim, $"#!/bin/sh\nexec '{sshfs.Replace("'", "'\\''")}' -o follow_symlinks -o dir_cache=no -o attr_timeout=0 -o entry_timeout=0 -o negative_timeout=0 \"$@\"\n");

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
}
