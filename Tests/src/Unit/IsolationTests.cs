namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class IsolationTests
{
    private readonly Mock<IIncus> incus = new();

    private readonly Mock<ICommandRunner> runner = new();

    private readonly Isolation isolation;

    private readonly Guid id = Guid.NewGuid();

    private readonly IsolatedWorkspace machine = new("arm-one", "/data/isolated/one/work");

    public IsolationTests()
    {
        runner.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync((0, string.Empty));
        incus.Setup(x => x.Exec(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<IReadOnlyList<string>>()))
            .Returns((string name, string folder, IReadOnlyDictionary<string, string> environment, IReadOnlyList<string> program) => ["exec", name, "--cwd", folder, .. environment.Select(pair => $"--env={pair.Key}={pair.Value}"), "--", .. program]);
        isolation = new Isolation(_ => incus.Object, runner.Object, Mock.Of<ILog>());
        isolation.Open(new ServerConfig { Key = "k", DataFolder = Path.Combine(Path.GetTempPath(), "autoremote-" + Guid.NewGuid().ToString("N")), IncusCommand = "incus" });
    }

    [Fact]
    public async Task Make_GivesTheNoticeWhenIncusIsMissingAndCreatesNothing()
    {
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync("Incus is not installed.");

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => isolation.Make(id, Path.GetTempPath(), CancellationToken.None));

        Assert.Equal("Incus is not installed.", exception.Message);
        incus.Verify(x => x.Create(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Status_ReportsTheNoticeAndNoSnapshotsWhenIncusIsMissing()
    {
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync("Incus is not installed.");

        IsolationStatus status = await isolation.Status(id, CancellationToken.None);

        Assert.False(status.Available);
        Assert.Equal("Incus is not installed.", status.Notice);
        Assert.Empty(status.Snapshots);
    }

    [Fact]
    public async Task Status_ListsTheSnapshotsOfAnIsolatedWorkspace()
    {
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        incus.Setup(x => x.Snapshots("arm-one", It.IsAny<CancellationToken>())).ReturnsAsync(["clean"]);
        isolation.Attach(id, machine);

        IsolationStatus status = await isolation.Status(id, CancellationToken.None);

        Assert.True(status.Available);
        Assert.True(status.IsIsolated);
        Assert.Equal("clean", Assert.Single(status.Snapshots));
    }

    [Fact]
    public void Place_LeavesAProcessOutsideEveryMountAlone()
    {
        isolation.Attach(id, machine);
        ProcessStartInfo start = new("git") { WorkingDirectory = "/home/user/project" };

        Assert.Same(start, isolation.Place(start));
        Assert.False(isolation.Contains("/home/user/project"));
    }

    [Fact]
    public void Place_RunsAProcessInsideAMountInsideItsMachineWithHostPathsMapped()
    {
        isolation.Attach(id, machine);
        ProcessStartInfo start = new("/usr/bin/git") { WorkingDirectory = $"{machine.MountFolder}/sub", RedirectStandardOutput = true };
        start.ArgumentList.Add("status");
        start.ArgumentList.Add(machine.MountFolder);

        ProcessStartInfo placed = isolation.Place(start);

        Assert.True(isolation.Contains(machine.MountFolder));
        Assert.Equal("/bin/sh", placed.FileName);
        List<string> arguments = [.. placed.ArgumentList];
        string run = arguments[3];
        Assert.Equal([run, "incus", "arm-one"], arguments[3..6]);
        List<string> exec = arguments[arguments.LastIndexOf("exec")..];
        Assert.Equal(["exec", "arm-one", "--cwd", "/work/work/sub", $"--env=AUTO_REMOTE_RUN={run}", "--", "sh", "-c"], exec[..8]);
        Assert.Equal(["sh", "git", "status", "/work/work"], exec[9..]);
        Assert.True(placed.RedirectStandardOutput);
    }

    [Fact]
    public void TheSessionsOfAnIsolatedWorkspaceSitBesideItInsideTheSameMount()
    {
        isolation.Attach(id, machine);

        Assert.Equal("/data/isolated/one/.sessions", machine.Sessions);
        Assert.Equal("/work/work", machine.Inside);
        Assert.True(isolation.Contains($"{machine.Sessions}/a/b"));
        Assert.Equal("/data/isolated/one/.sessions/a", isolation.FromMachine(machine.MountFolder, "/work/.sessions/a"));
    }

    [Fact]
    public async Task Snapshot_RefusesANameThatCouldBeAnOption()
    {
        isolation.Attach(id, machine);

        await Assert.ThrowsAsync<RequestException>(() => isolation.Snapshot(id, "--force", CancellationToken.None));
        incus.Verify(x => x.Snapshot(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Snapshot_RefusesAWorkspaceThatIsNotIsolated()
    {
        await Assert.ThrowsAsync<RequestException>(() => isolation.Snapshot(id, "clean", CancellationToken.None));
    }
}
