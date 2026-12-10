namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The virtual machines of isolated workspaces, run by Incus: each has its own disk and sits on a bridge of its own that reaches the internet but neither the host, the local network nor the server's port.
/// </summary>
internal interface IIncus
{
    /// <summary>
    /// Tells whether Incus can be used from here.
    /// </summary>
    /// <param name="cancellation">Cancels the check.</param>
    /// <returns>The notice to show the user when it cannot, or <see langword="null" /> when it can.</returns>
    Task<string?> Check(CancellationToken cancellation);

    /// <summary>
    /// Creates the bridge and its network rules, which is safe to repeat.
    /// </summary>
    /// <param name="serverPort">The server's own port, which must stay unreachable from the machines.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the bridge is ready.</returns>
    Task PrepareNetwork(int serverPort, CancellationToken cancellation);

    /// <summary>
    /// Creates and starts the virtual machine of a workspace.
    /// </summary>
    /// <param name="name">The machine's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the machine is running.</returns>
    Task Create(string name, CancellationToken cancellation);

    /// <summary>
    /// Tells whether a machine of a name exists.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns><see langword="true" /> when it does.</returns>
    Task<bool> Exists(string name, CancellationToken cancellation);

    /// <summary>
    /// Takes a snapshot of the machine.
    /// </summary>
    /// <param name="name">The machine's name.</param>
    /// <param name="snapshot">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the snapshot exists.</returns>
    Task Snapshot(string name, string snapshot, CancellationToken cancellation);

    /// <summary>
    /// Resets the machine to a snapshot.
    /// </summary>
    /// <param name="name">The machine's name.</param>
    /// <param name="snapshot">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the machine was reset.</returns>
    Task Restore(string name, string snapshot, CancellationToken cancellation);

    /// <summary>
    /// Lists the snapshots of the machine.
    /// </summary>
    /// <param name="name">The machine's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The names of the snapshots, oldest first.</returns>
    Task<IReadOnlyList<string>> Snapshots(string name, CancellationToken cancellation);

    /// <summary>
    /// Deletes a snapshot of the machine.
    /// </summary>
    /// <param name="name">The machine's name.</param>
    /// <param name="snapshot">The snapshot's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the snapshot is gone.</returns>
    Task DeleteSnapshot(string name, string snapshot, CancellationToken cancellation);

    /// <summary>
    /// Copies a machine into a new one, with its disk and snapshots left behind.
    /// </summary>
    /// <param name="name">The machine to copy.</param>
    /// <param name="copy">The new machine's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the copy runs.</returns>
    Task Clone(string name, string copy, CancellationToken cancellation);

    /// <summary>
    /// Deletes the machine and its disk.
    /// </summary>
    /// <param name="name">The machine's name.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the machine is gone.</returns>
    Task Delete(string name, CancellationToken cancellation);

    /// <summary>
    /// Gives the command line that runs a program inside the machine, for the places that start git, scripts and the AI.
    /// </summary>
    /// <param name="name">The machine's name.</param>
    /// <param name="folder">The working folder inside the machine.</param>
    /// <param name="environment">The variables to set for the program.</param>
    /// <param name="program">The program and its arguments.</param>
    /// <returns>The arguments for the Incus executable.</returns>
    IReadOnlyList<string> Exec(string name, string folder, IReadOnlyDictionary<string, string> environment, IReadOnlyList<string> program);
}

/// <summary>
/// The default <see cref="IIncus" />, which drives the <c>incus</c> command.
/// </summary>
/// <param name="runner">Runs the command.</param>
/// <param name="limits">How the machines are sized.</param>
/// <param name="command">The Incus executable.</param>
internal sealed class Incus(ICommandRunner runner, IsolationLimits limits, string command = "incus") : IIncus
{
    /// <inheritdoc />
    public async Task<string?> Check(CancellationToken cancellation)
    {
        (int code, string output) result;

        try
        {
            result = await runner.Run(command, ["info"], cancellation);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            return "Isolated workspaces need Incus, which is not installed on this server. Install it (for example with 'sudo apt install incus' and 'sudo incus admin init --minimal') and add the server's user to the incus-admin group.";
        }

        if (result.code == 0)
        {
            return null;
        }

        return result.output.Contains("permission", StringComparison.OrdinalIgnoreCase) || result.output.Contains("denied", StringComparison.OrdinalIgnoreCase)
            ? "Isolated workspaces need Incus, but the server's user may not use it. Add that user to the incus-admin group and restart the server."
            : $"Isolated workspaces need Incus, but it is not ready: {result.output.Trim()}";
    }

    /// <inheritdoc />
    public async Task PrepareNetwork(int serverPort, CancellationToken cancellation)
    {
        string acl = $"{limits.Bridge}-isolated";
        string host = limits.BridgeAddress.Split('/')[0];
        string[] destinations = [host, "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "100.64.0.0/10", "fc00::/7", "fe80::/10", .. HostAddresses()];

        // The ACL comes first, since a network cannot refer to one that does not exist. Making what is already there fails, which the check below tells apart from a real failure.
        await Run(cancellation, true, "network", "acl", "create", acl);

        foreach (string destination in destinations)
        {
            await Run(cancellation, true, "network", "acl", "rule", "add", acl, "egress", "action=reject", $"destination={destination}");
        }

        await Run(cancellation, true, "network", "acl", "rule", "add", acl, "egress", "action=reject", "protocol=tcp", $"destination_port={serverPort}");
        await Run(cancellation, true, "network", "create", limits.Bridge, $"ipv4.address={limits.BridgeAddress}", "ipv4.nat=true", "ipv6.address=none", $"security.acls={acl}", "security.acls.default.egress.action=allow");
        await Run(cancellation, false, "network", "set", limits.Bridge, "ipv6.address=none", $"security.acls={acl}", "security.acls.default.egress.action=allow");
        string rules = await Run(cancellation, false, "network", "acl", "show", acl);

        // Without every rule in place a machine would reach what it must not, so none is made then.
        if (destinations.FirstOrDefault(destination => !rules.Contains(destination, StringComparison.OrdinalIgnoreCase)) is { } missing)
        {
            throw new IOException($"The network of isolated workspaces could not be restricted: there is no rule for {missing}.");
        }
    }

    /// <inheritdoc />
    public async Task<bool> Exists(string name, CancellationToken cancellation) => (await runner.Run(command, ["info", name], cancellation)).ExitCode == 0;

    /// <inheritdoc />
    public async Task Create(string name, CancellationToken cancellation)
    {
        await Run(cancellation, false, "init", limits.Image, name, "--vm", "--network", limits.Bridge, "-c", $"limits.cpu={limits.Cpus}", "-c", $"limits.memory={limits.Memory}", "-d", $"root,size={limits.Disk}");
        await Run(cancellation, false, "config", "device", "set", name, "eth0", "security.port_isolation=true");
        await Run(cancellation, false, "start", name);
    }

    /// <inheritdoc />
    public async Task Snapshot(string name, string snapshot, CancellationToken cancellation)
    {
        await Run(cancellation, true, "exec", name, "--", "sync");
        await Run(cancellation, false, "snapshot", "create", name, snapshot);
    }

    /// <inheritdoc />
    public async Task Restore(string name, string snapshot, CancellationToken cancellation)
    {
        await Run(cancellation, false, "snapshot", "restore", name, snapshot);
        await Run(cancellation, true, "start", name);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> Snapshots(string name, CancellationToken cancellation)
    {
        string output = await Run(cancellation, false, "snapshot", "list", name, "--format", "csv");
        return [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => line.Split(',')[0])];
    }

    /// <inheritdoc />
    public Task DeleteSnapshot(string name, string snapshot, CancellationToken cancellation) => Run(cancellation, false, "snapshot", "delete", name, snapshot);

    /// <inheritdoc />
    public Task Clone(string name, string copy, CancellationToken cancellation) => Run(cancellation, false, "copy", name, copy, "--instance-only");

    /// <inheritdoc />
    public Task Delete(string name, CancellationToken cancellation) => Run(cancellation, false, "delete", name, "--force");

    /// <inheritdoc />
    public IReadOnlyList<string> Exec(string name, string folder, IReadOnlyDictionary<string, string> environment, IReadOnlyList<string> program) =>
        ["exec", name, "--cwd", folder, .. environment.SelectMany(pair => (string[])["--env", $"{pair.Key}={pair.Value}"]), "--", .. program];

    // The host's own addresses outside the private ranges, which a machine must not reach either.
    private IEnumerable<string> HostAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .SelectMany(item => item.GetIPProperties().UnicastAddresses)
        .Select(item => item.Address)
        .Where(item => item.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(item))
        .Select(item => item.ToString())
        .Distinct();

    private async Task<string> Run(CancellationToken cancellation, bool tolerant, params string[] arguments)
    {
        (int code, string output) = await runner.Run(command, arguments, cancellation);

        if (code != 0 && !tolerant)
        {
            throw new IOException($"incus {arguments[0]} failed: {output.Trim()}");
        }

        return output;
    }
}
