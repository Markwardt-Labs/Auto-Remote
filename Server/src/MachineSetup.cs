namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Puts into a virtual machine what an isolated workspace needs, and keeps an image with it made, so that it is not installed for each workspace again.
/// </summary>
internal interface IMachineSetup
{
    /// <summary>
    /// Gets the program in a machine that finds, searches and moves files for the AI.
    /// </summary>
    string FileToolCommand { get; }

    /// <summary>
    /// Gives the image with everything installed, which is made first when there is none or it is old.
    /// </summary>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>Its name, or <see langword="null" /> when it could not be published, and each machine has to be set up by itself.</returns>
    /// <exception cref="RequestException">A machine could not be set up.</exception>
    Task<string?> BaseImage(CancellationToken cancellation);

    /// <summary>
    /// Waits until a started machine takes commands.
    /// </summary>
    /// <param name="instance">The machine.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that ends once it does.</returns>
    /// <exception cref="RequestException">It did not in time.</exception>
    Task Wait(string instance, CancellationToken cancellation);

    /// <summary>
    /// Installs the tools a workspace is worked on with.
    /// </summary>
    /// <param name="instance">The machine.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that ends once they are installed.</returns>
    /// <exception cref="RequestException">They could not be installed.</exception>
    Task Install(string instance, CancellationToken cancellation);

    /// <summary>
    /// Makes the commits made in a machine have the name they have on the host.
    /// </summary>
    /// <param name="instance">The machine.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that ends once it is set.</returns>
    Task Identify(string instance, CancellationToken cancellation);

    /// <summary>
    /// Gives a machine the file program of the server's version, unless it has it.
    /// </summary>
    /// <param name="instance">The machine.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that ends once the machine is equipped; what could not be done is logged.</returns>
    Task Equip(string instance, CancellationToken cancellation);
}

/// <summary>
/// Sets machines up with shell commands run in them.
/// </summary>
/// <param name="incus">Runs the machines.</param>
/// <param name="runner">Runs the commands.</param>
/// <param name="config">The settings of the server.</param>
/// <param name="files">The file program.</param>
/// <param name="log">Where progress and what could not be done are written.</param>
/// <param name="time">The clock that tells the age of the image.</param>
internal sealed class MachineSetup(IIncus incus, ICommandRunner runner, ServerConfig config, IFilesProgram files, ILog log, TimeProvider time) : IMachineSetup
{
    private readonly string aliasPrefix = "auto-remote-base-";

    // Old enough that its packages are behind, which a fresh one takes care of.
    private readonly TimeSpan imageLifetime = TimeSpan.FromDays(30);

    private readonly string tools = "set -e; mkdir -p /work; for i in 1 2 3 4 5 6 7 8 9 10; do getent hosts archive.ubuntu.com >/dev/null 2>&1 && break; sleep 2; done; apt-get update -qq; DEBIAN_FRONTEND=noninteractive apt-get install -y -qq git ca-certificates curl sudo build-essential; git config --global --add safe.directory '*'";

    private readonly string sdk = "DEBIAN_FRONTEND=noninteractive apt-get install -y -qq dotnet-sdk-10.0 || DEBIAN_FRONTEND=noninteractive apt-get install -y -qq dotnet-sdk-8.0 || true";

    // A copy of a machine with the same identifier would ask the network for the same address.
    private readonly string generalize = "apt-get clean; command -v cloud-init >/dev/null 2>&1 && cloud-init clean --logs; truncate -s 0 /etc/machine-id; [ -L /var/lib/dbus/machine-id ] || rm -f /var/lib/dbus/machine-id; sync";

    private string FilesFolder => $"/opt/liveai/{files.Version}";

    /// <inheritdoc />
    public string FileToolCommand => $"dotnet {FilesFolder}/Markwardt.LiveAi.Files.dll";

    /// <inheritdoc />
    public async Task<string?> BaseImage(CancellationToken cancellation)
    {
        // Images of another server on this computer are left alone.
        string own = $"{aliasPrefix}{Hash(config.DataFolder)}-";
        string alias = own + Hash(string.Join('\n', config.Isolation.Image, config.Isolation.Disk, tools, sdk, generalize, files.Version));

        if (await incus.ImageMade(alias, cancellation) is { } made && time.GetUtcNow() - made < imageLifetime)
        {
            return alias;
        }

        string builder = $"arm-base-{Hash(config.DataFolder)[..8]}";
        await Remove(builder, cancellation);

        try
        {
            log.Write("Making the base image of isolated workspaces");
            await incus.Create(builder, config.Isolation.Image, config.DataFolder, cancellation);
            await Wait(builder, cancellation);
            await Install(builder, cancellation);
            await Equip(builder, cancellation);
            await Run(builder, generalize, cancellation);

            try
            {
                await incus.Stop(builder, cancellation);
                await incus.Publish(builder, alias, time.GetUtcNow(), cancellation);
            }
            catch (IOException exception)
            {
                log.Write($"The base image could not be kept, so each workspace is set up by itself: {exception.Message}");
                return null;
            }

            foreach (string old in (await incus.Images(cancellation)).Where(name => name != alias && name.StartsWith(own, StringComparison.Ordinal)))
            {
                try
                {
                    await incus.DeleteImage(old, cancellation);
                }
                catch (IOException exception)
                {
                    log.Write($"The old image {old} could not be deleted: {exception.Message}");
                }
            }

            return alias;
        }
        finally
        {
            await Remove(builder, CancellationToken.None);
        }
    }

    /// <inheritdoc />
    public async Task Wait(string instance, CancellationToken cancellation)
    {
        for (int attempt = 0; attempt < 90; attempt++)
        {
            if ((await Run(instance, "true", cancellation)).ExitCode == 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(2), time, cancellation);
        }

        throw new RequestException("The virtual machine did not start in time.");
    }

    /// <inheritdoc />
    public async Task Install(string instance, CancellationToken cancellation)
    {
        (int code, string output) = await Run(instance, tools, cancellation);

        if (code != 0)
        {
            throw new RequestException($"The virtual machine could not be set up (does it have network access? on a host with a firewall such as ufw the bridge needs DHCP, DNS and routing allowed): {output.Trim()}");
        }

        await Run(instance, sdk, cancellation);
    }

    /// <inheritdoc />
    public async Task Identify(string instance, CancellationToken cancellation)
    {
        foreach (string key in new[] { "user.name", "user.email" })
        {
            (int found, string value) = await runner.Run("git", ["config", "--global", key], cancellation);

            if (found == 0 && value.Trim().Length > 0)
            {
                await runner.Run(config.IncusCommand, incus.Exec(instance, "/", new Dictionary<string, string> { ["AR_VALUE"] = value.Trim() }, ["sh", "-c", $"git config --global {key} \"$AR_VALUE\""]), cancellation);
            }
        }
    }

    // Live AI looks through and moves files with its own program inside the machine, which has to be of the version the server runs and needs the .NET runtime.
    /// <inheritdoc />
    public async Task Equip(string instance, CancellationToken cancellation)
    {
        string runtime = "dotnet --list-runtimes 2>/dev/null | grep -Eq '^Microsoft\\.NETCore\\.App [1-9][0-9]\\.'";

        if ((await Run(instance, $"{runtime} || {{ apt-get update -qq; DEBIAN_FRONTEND=noninteractive apt-get install -y -qq dotnet-runtime-10.0; }} >/dev/null 2>&1; {runtime}", cancellation)).ExitCode != 0)
        {
            log.Write($"The .NET runtime could not be installed in {instance}, so its AI cannot find, search or copy files.");
        }

        if ((await Run(instance, $"test -f {FilesFolder}/Markwardt.LiveAi.Files.dll", cancellation)).ExitCode == 0)
        {
            return;
        }

        string folder = await files.Extract(Path.Combine(config.DataFolder, "isolated", "files"), cancellation);
        (int code, string output) = await runner.Run(config.IncusCommand, ["file", "push", "--recursive", "--create-dirs", folder, $"{instance}/opt/liveai/"], cancellation);

        if (code != 0)
        {
            log.Write($"The file program could not be copied into {instance}: {output.Trim()}");
        }
    }

    private Task<(int ExitCode, string Output)> Run(string instance, string script, CancellationToken cancellation) =>
        runner.Run(config.IncusCommand, incus.Exec(instance, "/", new Dictionary<string, string>(), ["sh", "-c", script]), cancellation);

    // Only a builder this server made is removed, such as one a restart left behind.
    private async Task Remove(string builder, CancellationToken cancellation)
    {
        if (await incus.Owner(builder, cancellation) == config.DataFolder)
        {
            await incus.Delete(builder, cancellation);
        }
    }

    private string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
}
