namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class IsolationTests : IDisposable
{
    private readonly Mock<IIncus> incus = new();

    private readonly Mock<ICommandRunner> runner = new();

    private readonly Mock<ILog> log = new();

    private readonly Mock<IFilesProgram> files = new();

    private readonly TempFolder temp = new();

    private readonly ConcurrentQueue<string> ran = new();

    private readonly Mock<IMachineMounts> mounts = new();

    private readonly TestTime time = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));

    private readonly Isolation isolation;

    private readonly Guid id = Guid.NewGuid();

    private readonly IsolatedWorkspace machine = new("arm-one", "/data/isolated/one/work");

    // A machine kept in the server's own data folder, as every one it made is.
    private readonly IsolatedWorkspace own;

    private readonly HashSet<string> mounted = [];

    private bool running;

    private string owner;

    public IsolationTests()
    {
        runner.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync((string command, IReadOnlyList<string> arguments, CancellationToken _) => Answer($"{command} {string.Join(' ', arguments)}"));
        files.Setup(x => x.Version).Returns("9.9.9");
        files.Setup(x => x.Extract(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((string folder, CancellationToken _) => Path.Combine(folder, "9.9.9"));
        incus.Setup(x => x.Exec(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<IReadOnlyList<string>>()))
            .Returns((string name, string folder, IReadOnlyDictionary<string, string> environment, IReadOnlyList<string> program) => ["exec", name, "--cwd", folder, .. environment.Select(pair => $"--env={pair.Key}={pair.Value}"), "--", .. program]);
        runner.Setup(x => x.Feed(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((0, string.Empty));
        own = new("arm-own", Path.Combine(temp.Path, "isolated", "one", "work"));
        owner = temp.Path;
        incus.Setup(x => x.Owner(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => owner);
        incus.Setup(x => x.IsRunning(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => running);
        incus.Setup(x => x.Start(It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback(() => running = true);
        incus.Setup(x => x.Stop(It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback(() => running = false);
        incus.Setup(x => x.Apply(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        incus.Setup(x => x.Images(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        incus.Setup(x => x.ImageMade(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(time.GetUtcNow());
        mounts.Setup(x => x.Mount(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback((string _, string folder, CancellationToken _) => mounted.Add(folder));
        mounts.Setup(x => x.Unmount(It.IsAny<string>())).Callback((string folder) => mounted.Remove(folder)).Returns(Task.CompletedTask);
        mounts.Setup(x => x.IsHealthy(It.IsAny<string>())).Returns((string folder) => mounted.Contains(folder));
        isolation = new Isolation(_ => incus.Object, runner.Object, log.Object, files.Object, _ => mounts.Object, time);
        isolation.Open(new ServerConfig { Key = "k", DataFolder = temp.Path, IncusCommand = "incus" });
    }

    public void Dispose()
    {
        isolation.Dispose();
        temp.Dispose();
    }

    // Commands that hold one of these fail.
    private List<string> Failing { get; } = [];

    private (int, string) Answer(string line)
    {
        ran.Enqueue(line);
        return (Failing.Any(line.Contains) ? 1 : 0, string.Empty);
    }

    [Fact]
    public async Task Make_GivesTheNoticeWhenIncusIsMissingAndCreatesNothing()
    {
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync("Incus is not installed.");

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => isolation.Make(id, Path.GetTempPath(), CancellationToken.None));

        Assert.Equal("Incus is not installed.", exception.Message);
        incus.Verify(x => x.Create(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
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

    // Stands in for incus: writes down what it is started with, one argument a line.
    private string FakeIncus()
    {
        string path = temp.Combine("fake-incus");
        File.WriteAllText(path, "#!/bin/sh\nprintf '%s\\n' \"$@\"\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    [Fact]
    public async Task Start_RunsTheCommandInTheMachineWithItsVariablesAndTemporaryFolderAsTheMachineSeesThem()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        isolation.Open(new ServerConfig { Key = "k", DataFolder = temp.Path, IncusCommand = FakeIncus() });
        isolation.Attach(id, machine);

        using Process process = isolation.Start(new PromptToolCommand
        {
            WorkspaceFolder = machine.MountFolder,
            WorkingFolder = "sub",
            Command = "echo $NAME",
            TempFolder = "/data/isolated/one/.temp/work",
            Variables = new Dictionary<string, string?> { ["NAME"] = "value", ["FOLDER"] = $"{machine.MountFolder}/a", ["GONE"] = null }
        });
        string[] got = (await process.StandardOutput.ReadToEndAsync()).TrimEnd('\n').Split('\n');
        await process.WaitForExitAsync();

        Assert.Equal(0, process.ExitCode);
        Assert.Equal(["exec", "arm-one", "--cwd", "/work/work/sub"], got[..4]);
        string[] variables = [.. got.Where(line => line.StartsWith("--env=", StringComparison.Ordinal))];
        Assert.Equal(["--env=NAME=value", "--env=FOLDER=/work/work/a", "--env=LIVEAI_TEMP=/work/.temp/work"], variables[..3]);
        Assert.StartsWith("--env=AUTO_REMOTE_RUN=", Assert.Single(variables[3..]), StringComparison.Ordinal);
        Assert.Equal(["/bin/sh", "-c", "echo $NAME"], got[^3..]);
    }

    [Fact]
    public void Start_RefusesAWorkspaceThatIsNotIsolatedSoNothingOfItsAiRunsOnTheServer()
    {
        isolation.Attach(id, machine);

        Assert.Throws<InvalidOperationException>(() => isolation.Start(new PromptToolCommand { WorkspaceFolder = "/home/user/project", WorkingFolder = ".", Command = "true" }));
        Assert.False(isolation.Confines("/home/user/project"));
        Assert.True(isolation.Confines(machine.MountFolder));
    }

    [Fact]
    public void TempFolder_IsAnEmptyFolderBesideTheWorkspaceInItsMachineAndNoneForOthers()
    {
        string folder = Directory.CreateDirectory(Path.Combine(temp.Path, "one", "app")).FullName;
        isolation.Attach(id, new IsolatedWorkspace("arm-one", folder));
        string expected = Path.Combine(temp.Path, "one", ".temp", "app");

        Assert.Equal(expected, isolation.TempFolder(folder));
        File.WriteAllText(Path.Combine(expected, "left.txt"), "x");

        Assert.Equal(expected, isolation.TempFolder(folder));
        Assert.Empty(Directory.GetFileSystemEntries(expected));
        Assert.Null(isolation.TempFolder(temp.Path));
    }

    // Making a machine stops where its files are copied, which needs a real one, after it was given the file program.
    private async Task Equipped()
    {
        Failing.Add("/tmp/");
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        string host = Directory.CreateDirectory(temp.Combine("host")).FullName;
        await Assert.ThrowsAsync<RequestException>(() => isolation.Make(id, host, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMachine_IsGivenTheFileProgramOfThisVersionUnlessItHasIt(bool has)
    {
        if (!has)
        {
            Failing.Add("test -f /opt/liveai/9.9.9/Markwardt.LiveAi.Files.dll");
        }

        await Equipped();

        Assert.Equal("dotnet /opt/liveai/9.9.9/Markwardt.LiveAi.Files.dll", isolation.FileToolCommand);
        Assert.Contains(ran, line => line.Contains("apt-get install -y -qq dotnet-runtime-10.0", StringComparison.Ordinal));
        string source = Path.Combine(temp.Path, "isolated", "files", "9.9.9");
        string[] pushed = [.. ran.Where(line => line.Contains("/opt/liveai/ ", StringComparison.Ordinal) || line.EndsWith("/opt/liveai/", StringComparison.Ordinal))];
        files.Verify(x => x.Extract(Path.Combine(temp.Path, "isolated", "files"), It.IsAny<CancellationToken>()), has ? Times.Never : Times.Once);

        if (has)
        {
            Assert.Empty(pushed);
        }
        else
        {
            Assert.Matches($"^incus file push --recursive --create-dirs {Regex.Escape(source)} arm-[0-9a-f]+/opt/liveai/$", Assert.Single(pushed));
        }
    }

    [Theory]
    [InlineData("dotnet --list-runtimes", "The .NET runtime could not be installed")]
    [InlineData("/opt/liveai/", "The file program could not be copied into")]
    public async Task AMachine_ThatCannotBeGivenTheFileProgramIsLoggedAndStillMade(string failing, string logged)
    {
        Failing.Add(failing);

        await Equipped();

        log.Verify(x => x.Write(It.Is<string>(line => line.StartsWith(logged, StringComparison.Ordinal))), Times.Once);
        Assert.Contains(ran, line => line.Contains("/tmp/", StringComparison.Ordinal));
    }

    // Commands in a machine succeed, except the search for one still running.
    private void Quiet() => Failing.Add("ls /run/auto-remote-");

    // The variables the machine is given are of no matter to these.
    private async Task Up()
    {
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        isolation.Attach(id, own);
        await isolation.Use(id, CancellationToken.None);
    }

    [Fact]
    public void Attach_LeavesAStoppedMachineStopped()
    {
        isolation.Attach(id, own);

        incus.Verify(x => x.Start(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(mounted);
    }

    [Fact]
    public void Attach_MountsAMachineThatStillRuns()
    {
        running = true;

        isolation.Attach(id, own);

        Assert.Equal(own.Root, Assert.Single(mounted));
        incus.Verify(x => x.Start(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Use_StartsAStoppedMachineWithTheRulesAndLimitsOfNowAndMountsIt()
    {
        await Up();
        await isolation.Use(Path.Combine(own.MountFolder, "sub"), CancellationToken.None);

        incus.Verify(x => x.PrepareNetwork(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
        incus.Verify(x => x.Apply("arm-own", It.IsAny<CancellationToken>()), Times.Once);
        incus.Verify(x => x.Start("arm-own", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(own.Root, Assert.Single(mounted));
    }

    [Fact]
    public async Task Use_LeavesAWorkspaceThatIsNotIsolatedAlone()
    {
        await isolation.Use(Guid.NewGuid(), CancellationToken.None);
        await isolation.Use("/home/user/project", CancellationToken.None);

        incus.Verify(x => x.Start(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("/another/data")]
    [InlineData(null)]
    public async Task Use_NeverTouchesAMachineThisServerDidNotMake(string? mark)
    {
        owner = mark!;
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        isolation.Attach(id, own);

        await Assert.ThrowsAsync<RequestException>(() => isolation.Use(id, CancellationToken.None));

        incus.Verify(x => x.Start(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        incus.Verify(x => x.Claim(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(mounted);
    }

    [Fact]
    public async Task Use_MarksAMachineFromBeforeTheyWereMarked()
    {
        owner = string.Empty;

        await Up();

        incus.Verify(x => x.Claim("arm-own", temp.Path, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task AWorkspaceOfACopiedDataFolder_IsLeftToTheOriginal()
    {
        owner = string.Empty;
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        incus.Setup(x => x.Exists(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        isolation.Attach(id, machine);

        await Assert.ThrowsAsync<RequestException>(() => isolation.Use(id, CancellationToken.None));
        await isolation.Delete(id, CancellationToken.None);

        incus.Verify(x => x.Delete(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        mounts.Verify(x => x.Unmount(It.IsAny<string>()), Times.Never);
        Assert.False(isolation.Contains(machine.MountFolder));
    }

    [Fact]
    public async Task AMachineUnusedLongEnough_IsClosedUnmountedAndStopped()
    {
        Quiet();
        List<Guid> closed = [];
        isolation.Guard(_ => false, workspace => Task.Run(() => closed.Add(workspace)));
        await Up();

        time.Advance(TimeSpan.FromMinutes(59));
        await isolation.Tend(CancellationToken.None);
        incus.Verify(x => x.Stop(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        time.Advance(TimeSpan.FromMinutes(1));
        await isolation.Tend(CancellationToken.None);

        incus.Verify(x => x.Stop("arm-own", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(id, Assert.Single(closed));
        Assert.Empty(mounted);

        await isolation.Use(id, CancellationToken.None);

        incus.Verify(x => x.Start("arm-own", It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.Single(mounted);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AMachineWithWorkOrACommandGoing_IsKeptUp(bool work, bool command)
    {
        if (!command)
        {
            Quiet();
        }

        isolation.Guard(_ => work, _ => Task.CompletedTask);
        await Up();

        time.Advance(TimeSpan.FromHours(2));
        await isolation.Tend(CancellationToken.None);

        incus.Verify(x => x.Stop(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Single(mounted);
    }

    [Fact]
    public async Task IsChanging_OnlyWhileWorkGoesOrSomethingWasJustDone()
    {
        bool work = true;
        isolation.Guard(_ => work, _ => Task.CompletedTask);
        await Up();

        Assert.True(isolation.IsChanging(own.MountFolder));
        work = false;
        Assert.False(isolation.IsChanging(own.MountFolder));
        isolation.Touched(id);
        Assert.True(isolation.IsChanging(own.MountFolder));
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.False(isolation.IsChanging(own.MountFolder));
    }

    [Fact]
    public async Task AMachineStoppedFromOutside_IsLeftStopped()
    {
        await Up();
        mounted.Clear();
        running = false;

        await isolation.Tend(CancellationToken.None);

        incus.Verify(x => x.Start(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(mounted);
    }

    [Fact]
    public async Task ADroppedMount_IsMountedAgain()
    {
        await Up();
        mounted.Clear();

        await isolation.Tend(CancellationToken.None);

        Assert.Single(mounted);
    }

    [Fact]
    public async Task SetGitCredential_KeepsTheSecretOffTheCommandLine()
    {
        await Up();

        await isolation.SetGitCredential(id, "example.com/repo.git", "me", "s3cret value", CancellationToken.None);

        runner.Verify(x => x.Feed("incus", It.Is<IReadOnlyList<string>>(arguments => !arguments.Any(argument => argument.Contains("s3cret", StringComparison.Ordinal))), "example.com\nhttps://me:s3cret%20value@example.com\n", It.IsAny<CancellationToken>()), Times.Once);
        Assert.DoesNotContain(ran, line => line.Contains("s3cret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Make_RefusesWhenTheDiskIsTooFull()
    {
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        incus.Setup(x => x.FreeSpace(It.IsAny<CancellationToken>())).ReturnsAsync(5L << 30);
        string host = Directory.CreateDirectory(temp.Combine("host")).FullName;

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => isolation.Make(id, host, CancellationToken.None));

        Assert.Contains("Only 5 GiB is free", exception.Message, StringComparison.Ordinal);
        incus.Verify(x => x.Create(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Make_PublishesABaseImageWhenThereIsNoneAndMakesTheWorkspaceFromIt()
    {
        Failing.Add("/tmp/");
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        incus.Setup(x => x.ImageMade(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((DateTimeOffset?)null);
        string published = string.Empty;
        incus.Setup(x => x.Publish(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback((string _, string alias, DateTimeOffset _, CancellationToken _) => published = alias);
        string host = Directory.CreateDirectory(temp.Combine("host")).FullName;

        await Assert.ThrowsAsync<RequestException>(() => isolation.Make(id, host, CancellationToken.None));

        Assert.StartsWith("auto-remote-base-", published, StringComparison.Ordinal);
        incus.Verify(x => x.Create(It.Is<string>(name => name.StartsWith("arm-base-", StringComparison.Ordinal)), "images:ubuntu/24.04", temp.Path, It.IsAny<CancellationToken>()), Times.Once);
        incus.Verify(x => x.Create(It.Is<string>(name => !name.StartsWith("arm-base-", StringComparison.Ordinal)), published, temp.Path, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(ran, line => line.Contains("build-essential", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Make_SetsEachMachineUpByItselfWhenTheImageCannotBeKept()
    {
        Failing.Add("/tmp/");
        incus.Setup(x => x.Check(It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        incus.Setup(x => x.ImageMade(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((DateTimeOffset?)null);
        incus.Setup(x => x.Publish(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("no room"));
        string host = Directory.CreateDirectory(temp.Combine("host")).FullName;

        await Assert.ThrowsAsync<RequestException>(() => isolation.Make(id, host, CancellationToken.None));

        incus.Verify(x => x.Create(It.Is<string>(name => !name.StartsWith("arm-base-", StringComparison.Ordinal)), "images:ubuntu/24.04", temp.Path, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(2, ran.Count(line => line.Contains("build-essential", StringComparison.Ordinal)));
    }
}
