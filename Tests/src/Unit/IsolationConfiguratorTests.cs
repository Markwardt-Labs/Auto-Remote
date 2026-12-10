namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class IsolationConfiguratorTests : IDisposable
{
    private readonly Mock<ICommandRunner> runner = new();

    private readonly Mock<IIsolation> isolation = new();

    private readonly Mock<ISystemInfo> system = new();

    private readonly string data = Path.Combine(Path.GetTempPath(), "autoremote-setup-" + Guid.NewGuid().ToString("N"));

    private readonly List<string> ran = [];

    private readonly IsolationConfigurator configurator;

    private int sudo;

    private string ownGroups = "ada";

    private string accountGroups = "ada incus-admin";

    public IsolationConfiguratorTests()
    {
        system.SetupGet(x => x.IsLinux).Returns(true);
        system.SetupGet(x => x.UserName).Returns("ada");
        system.SetupGet(x => x.RestartGivesNewGroups).Returns(true);
        system.Setup(x => x.ReadFile("/etc/os-release")).Returns("ID=ubuntu\nID_LIKE=debian");
        system.Setup(x => x.Exists("/dev/kvm")).Returns(true);
        isolation.Setup(x => x.Status(null, It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true });
        runner.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).Returns((string file, IReadOnlyList<string> arguments, CancellationToken _) =>
        {
            ran.Add($"{file} {string.Join(' ', arguments)}");
            return Task.FromResult(file == "sudo" && arguments[0] == "-n" && arguments[1] == "true" ? (sudo, string.Empty) : file == "uname" ? (0, "x86_64\n") : file == "systemctl" ? (3, string.Empty) : file == "id" ? (0, arguments.Count == 1 ? ownGroups : accountGroups) : (0, "ok"));
        });
        configurator = new IsolationConfigurator(runner.Object, isolation.Object, new SetupPlan(), system.Object);
        configurator.Open(new ServerConfig { Key = "k", DataFolder = data });
    }

    public void Dispose()
    {
        if (Directory.Exists(data))
        {
            Directory.Delete(data, true);
        }
    }

    [Fact]
    public async Task Diagnose_OnAnUnsupportedSystemSaysWhichOnesWork()
    {
        system.Setup(x => x.ReadFile("/etc/os-release")).Returns("ID=alpine");

        IsolationSetup setup = await configurator.Diagnose(CancellationToken.None);

        Assert.False(setup.IsSupported);
        Assert.Contains("Debian, Red Hat and Arch", Assert.Single(setup.Checks).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Diagnose_IsReadyWhenEverythingIsThere()
    {
        IsolationSetup setup = await configurator.Diagnose(CancellationToken.None);

        Assert.True(setup.IsReady);
        Assert.Equal("Debian", setup.Family);
        Assert.All(setup.Checks, check => Assert.True(check.IsMet));
    }

    [Fact]
    public async Task Diagnose_NamesWhatIsMissing()
    {
        system.Setup(x => x.Exists("/dev/kvm")).Returns(false);
        runner.Setup(x => x.Run("incus", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync((1, string.Empty));

        IsolationSetup setup = await configurator.Diagnose(CancellationToken.None);

        Assert.False(setup.IsReady);
        Assert.Contains(setup.Checks, check => check.Name == "Virtualization" && !check.IsMet);
        Assert.Contains(setup.Checks, check => check.Name == "Incus" && !check.IsMet);
    }

    [Fact]
    public async Task Diagnose_ShowsTheFirewallAsOpenOnlyAfterTheSetupRan()
    {
        system.Setup(x => x.ReadFile("/etc/ufw/ufw.conf")).Returns("ENABLED=yes");

        Assert.Contains((await configurator.Diagnose(CancellationToken.None)).Checks, check => check.Name == "Firewall" && !check.IsMet);

        system.Setup(x => x.ReadFile(Path.Combine(data, "isolation-firewall"))).Returns("Ufw");

        Assert.Contains((await configurator.Diagnose(CancellationToken.None)).Checks, check => check.Name == "Firewall" && check.IsMet);
    }

    [Fact]
    public async Task Instructions_GiveTheScriptAndTheCommandThatRunsIt()
    {
        IsolationSetup setup = await configurator.Instructions(CancellationToken.None);

        Assert.Contains("apt-get install", setup.Output, StringComparison.Ordinal);
        Assert.Equal($"sudo sh '{Path.Combine(data, "isolation-setup.sh")}'", setup.ManualCommand);
        Assert.Equal(setup.Output, await File.ReadAllTextAsync(Path.Combine(data, "isolation-setup.sh")));
        Assert.DoesNotContain(ran, call => call.StartsWith("sudo -n sh", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Configure_RunsTheScriptWithSudoWhenNoPasswordIsNeeded()
    {
        IsolationSetup setup = await configurator.Configure(CancellationToken.None);

        Assert.Contains(ran, call => call == $"sudo -n sh {Path.Combine(data, "isolation-setup.sh")}");
        Assert.Null(setup.ManualCommand);
        Assert.Equal("ok", setup.Output);
    }

    [Fact]
    public async Task Configure_GivesTheCommandInsteadWhenSudoNeedsAPassword()
    {
        sudo = 1;

        IsolationSetup setup = await configurator.Configure(CancellationToken.None);

        Assert.NotNull(setup.ManualCommand);
        Assert.Contains("password", setup.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(ran, call => call.StartsWith("sudo -n sh", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Configure_RunsDirectlyWhenTheServerIsRoot()
    {
        system.SetupGet(x => x.IsRoot).Returns(true);

        await configurator.Configure(CancellationToken.None);

        Assert.Contains(ran, call => call == $"sh {Path.Combine(data, "isolation-setup.sh")}");
        Assert.DoesNotContain(ran, call => call.StartsWith("sudo", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Configure_OnAnUnsupportedSystemRunsNothing()
    {
        system.Setup(x => x.ReadFile("/etc/os-release")).Returns("ID=nixos");

        IsolationSetup setup = await configurator.Configure(CancellationToken.None);

        Assert.False(setup.IsSupported);
        Assert.DoesNotContain(ran, call => call.StartsWith("sudo", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(data, "isolation-setup.sh")));
    }

    private async Task<(IsolationSetup Setup, Mock<IUpdatePause> Pause, Mock<IServerRestart> Restart)> ConfigureWithRestart(bool alreadyRequested = false)
    {
        Mock<IUpdatePause> pause = new();
        Mock<IServerRestart> restart = new();
        restart.SetupGet(x => x.IsRequested).Returns(alreadyRequested);
        isolation.Setup(x => x.Status(null, It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = false, Notice = "Not allowed." });
        IsolationConfigurator restarting = new(runner.Object, isolation.Object, new SetupPlan(), system.Object, pause.Object, restart.Object);
        restarting.Open(new ServerConfig { Key = "k", DataFolder = data });
        return (await restarting.Configure(CancellationToken.None), pause, restart);
    }

    [Fact]
    public async Task Configure_PausesTheWorkAndRestartsWhenTheServerNeedsItsNewGroup()
    {
        (IsolationSetup setup, Mock<IUpdatePause> pause, Mock<IServerRestart> restart) = await ConfigureWithRestart();

        Assert.True(setup.WillRestart);
        pause.Verify(x => x.Pause(), Times.Once);
        restart.Verify(x => x.Request(), Times.Once);
    }

    [Fact]
    public async Task Configure_DoesNotRestartWhenTheServerAlreadyHasTheGroup()
    {
        ownGroups = "ada incus-admin";

        (IsolationSetup setup, Mock<IUpdatePause> pause, Mock<IServerRestart> restart) = await ConfigureWithRestart();

        Assert.False(setup.WillRestart);
        pause.Verify(x => x.Pause(), Times.Never);
        restart.Verify(x => x.Request(), Times.Never);
    }

    [Fact]
    public async Task Configure_DoesNotRestartWhenARestartCouldNotGiveTheGroupAndSaysToLogInAgain()
    {
        system.SetupGet(x => x.RestartGivesNewGroups).Returns(false);

        (IsolationSetup setup, Mock<IUpdatePause> pause, Mock<IServerRestart> restart) = await ConfigureWithRestart();

        Assert.False(setup.WillRestart);
        Assert.Contains("Log out and back in", setup.Output, StringComparison.Ordinal);
        pause.Verify(x => x.Pause(), Times.Never);
        restart.Verify(x => x.Request(), Times.Never);
    }

    [Fact]
    public async Task Configure_DoesNotRestartWhenTheAccountStillLacksTheGroup()
    {
        accountGroups = "ada";

        (IsolationSetup setup, Mock<IUpdatePause> _, Mock<IServerRestart> restart) = await ConfigureWithRestart();

        Assert.False(setup.WillRestart);
        restart.Verify(x => x.Request(), Times.Never);
    }

    [Fact]
    public async Task Configure_OnlyTellsTheUserWhenARestartIsAlreadyOnItsWay()
    {
        (IsolationSetup setup, Mock<IUpdatePause> pause, Mock<IServerRestart> _) = await ConfigureWithRestart(true);

        Assert.False(setup.WillRestart);
        Assert.Contains("Restart the server", setup.Output, StringComparison.Ordinal);
        pause.Verify(x => x.Pause(), Times.Never);
    }
}
