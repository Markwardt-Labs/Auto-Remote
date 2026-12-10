namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Checks what the server's computer needs for isolated workspaces and installs and configures it, which takes administrator rights.
/// </summary>
internal interface IIsolationConfigurator
{
    /// <summary>
    /// Takes the settings the checks and the setup use.
    /// </summary>
    /// <param name="config">The server's settings.</param>
    void Open(ServerConfig config);

    /// <summary>
    /// Checks the computer without changing anything.
    /// </summary>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The requirements and whether each is met.</returns>
    Task<IsolationSetup> Diagnose(CancellationToken cancellation);

    /// <summary>
    /// Writes the setup script and gives it with the command that runs it, for a user who wants to configure the computer by hand.
    /// </summary>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The state, the script as the output and the command to run it.</returns>
    Task<IsolationSetup> Instructions(CancellationToken cancellation);

    /// <summary>
    /// Runs the setup script with administrator rights when the server's user may get them without a password, and otherwise says which command to run in a terminal.
    /// </summary>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>What was done and the state afterwards.</returns>
    Task<IsolationSetup> Configure(CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class IsolationConfigurator(ICommandRunner runner, IIsolation isolation, ISetupPlan plan, ISystemInfo system, IUpdatePause? pause = null, IServerRestart? restart = null) : IIsolationConfigurator
{
    private readonly string supportedNames = "Debian, Red Hat and Arch based Linux systems";

    private ServerConfig? settings;

    private ServerConfig Config => settings ?? throw new InvalidOperationException("The setup is not opened yet.");

    /// <inheritdoc />
    public void Open(ServerConfig config) => settings = config;

    /// <inheritdoc />
    public async Task<IsolationSetup> Diagnose(CancellationToken cancellation)
    {
        SetupFamily? family = system.IsLinux ? plan.FamilyOf(system.ReadFile("/etc/os-release") ?? string.Empty) : null;

        if (family is null)
        {
            return new IsolationSetup { IsSupported = false, IsReady = false, Checks = [new SetupCheck { Name = "System", IsMet = false, Detail = $"Isolated workspaces can be set up on {supportedNames} only." }] };
        }

        SetupFirewall firewall = await FirewallOf(cancellation);
        bool incus = (await runner.Run(Config.IncusCommand, ["--version"], cancellation)).ExitCode == 0;
        bool sshfs = (await runner.Run("sh", ["-c", "command -v sshfs"], cancellation)).ExitCode == 0;
        string? notice = incus ? await Notice(cancellation) : null;
        bool firewallDone = firewall == SetupFirewall.None || system.ReadFile(Marker) == firewall.ToString();
        List<SetupCheck> checks =
        [
            new() { Name = "Virtualization", IsMet = system.Exists("/dev/kvm"), Detail = system.Exists("/dev/kvm") ? null : "No /dev/kvm: virtualization is off in the firmware or not available here, which a configuration cannot fix." },
            new() { Name = "Incus", IsMet = incus, Detail = incus ? null : "Not installed." },
            new() { Name = "Access", IsMet = incus && notice is null, Detail = incus ? notice : "Needs Incus." },
            new() { Name = "sshfs", IsMet = sshfs, Detail = sshfs ? null : "Not installed." },
            new() { Name = "Firewall", IsMet = firewallDone, Detail = firewall == SetupFirewall.None ? null : firewallDone ? $"Opened for {firewall}." : $"{firewall} blocks the machines' network until it is opened." }
        ];

        return new IsolationSetup { IsSupported = true, IsReady = checks.All(check => check.IsMet), Family = Name(family.Value), Checks = checks };
    }

    /// <inheritdoc />
    public async Task<IsolationSetup> Instructions(CancellationToken cancellation)
    {
        IsolationSetup before = await Diagnose(cancellation);

        if (!before.IsSupported)
        {
            return before with { Output = before.Checks[0].Detail };
        }

        (string file, string script, SetupFirewall _) = await Prepare(cancellation);
        return before with { Output = script, ManualCommand = $"sudo sh '{file.Replace("'", "'\\''")}'" };
    }

    /// <inheritdoc />
    public async Task<IsolationSetup> Configure(CancellationToken cancellation)
    {
        IsolationSetup before = await Diagnose(cancellation);

        if (!before.IsSupported)
        {
            return before with { Output = before.Checks[0].Detail };
        }

        (string file, string _, SetupFirewall firewall) = await Prepare(cancellation);
        string manual = $"sudo sh '{file.Replace("'", "'\\''")}'";

        if (!system.IsRoot && (await runner.Run("sudo", ["-n", "true"], cancellation)).ExitCode != 0)
        {
            return before with { Output = "Administrator rights need a password. Run the command in a terminal on the server's computer, then check again.", ManualCommand = manual };
        }

        (int code, string output) = system.IsRoot ? await runner.Run("sh", [file], cancellation) : await runner.Run("sudo", ["-n", "sh", file], cancellation);

        if (code == 0 && firewall != SetupFirewall.None)
        {
            await File.WriteAllTextAsync(Marker, firewall.ToString(), cancellation);
        }

        IsolationSetup after = await Diagnose(cancellation);
        string tail = string.Join('\n', output.Trim().Split('\n').TakeLast(40));

        if (code != 0)
        {
            return after with { Output = tail, ManualCommand = manual };
        }

        if (!await NeedsRestart(after, cancellation))
        {
            return after with { Output = tail };
        }

        if (!system.RestartGivesNewGroups || pause is null || restart is null || restart.IsRequested)
        {
            return after with { Output = system.RestartGivesNewGroups ? $"{tail}\nRestart the server so it picks up its new group." : $"{tail}\nThe server's user was added to incus-admin, but this server was not started by a system service, so restarting it would not give it the group. Log out and back in on the server's computer, then start the server again." };
        }

        // Not cancelled with the request: the restart goes on when the client leaves while the work pauses.
        await pause.Pause();
        restart.Request();
        return after with { Output = $"{tail}\nThe AI work is paused and the server restarts to pick up its new group; the work resumes afterwards.", WillRestart = true };
    }

    private async Task<(string File, string Script, SetupFirewall Firewall)> Prepare(CancellationToken cancellation)
    {
        SetupFamily family = plan.FamilyOf(system.ReadFile("/etc/os-release") ?? string.Empty)!.Value;
        SetupFirewall firewall = await FirewallOf(cancellation);
        string architecture = (await runner.Run("uname", ["-m"], cancellation)).Output.Trim();
        string file = Path.Combine(Config.DataFolder, "isolation-setup.sh");
        string script = plan.Script(family, system.UserName, architecture, firewall, Config.IncusCommand);
        Directory.CreateDirectory(Config.DataFolder);
        await File.WriteAllTextAsync(file, script, cancellation);
        return (file, script, firewall);
    }

    private async Task<bool> NeedsRestart(IsolationSetup state, CancellationToken cancellation)
    {
        if (state.Checks.All(check => check.Name != "Access" || check.IsMet))
        {
            return false;
        }

        string own = (await runner.Run("id", ["-nG"], cancellation)).Output;
        string account = (await runner.Run("id", ["-nG", system.UserName], cancellation)).Output;
        return !own.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("incus-admin") && account.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("incus-admin");
    }

    private string Marker => Path.Combine(Config.DataFolder, "isolation-firewall");

    private string Name(SetupFamily family) => family switch
    {
        SetupFamily.Debian => "Debian",
        SetupFamily.RedHat => "Red Hat",
        _ => "Arch"
    };

    private async Task<string?> Notice(CancellationToken cancellation) => (await isolation.Status(null, cancellation)).Notice;

    private async Task<SetupFirewall> FirewallOf(CancellationToken cancellation)
    {
        if (system.ReadFile("/etc/ufw/ufw.conf") is { } ufw && ufw.Split('\n').Any(line => line.Trim() == "ENABLED=yes"))
        {
            return SetupFirewall.Ufw;
        }

        return (await runner.Run("systemctl", ["is-active", "--quiet", "firewalld"], cancellation)).ExitCode == 0 ? SetupFirewall.Firewalld : SetupFirewall.None;
    }
}
