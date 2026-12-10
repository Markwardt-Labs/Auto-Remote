namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class IncusTests
{
    private readonly Mock<ICommandRunner> runner = new();

    private readonly List<string> calls = [];

    private readonly Incus incus;

    public IncusTests()
    {
        runner.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).Returns((string file, IReadOnlyList<string> arguments, CancellationToken _) =>
        {
            calls.Add($"{file} {string.Join(' ', arguments)}");
            return Task.FromResult((0, arguments.Contains("show") ? string.Join('\n', calls) : "snap0\nsnap1\n"));
        });
        incus = new Incus(runner.Object, new IsolationLimits { Cpus = 2, Memory = "4GiB", Disk = "20GiB" });
    }

    [Fact]
    public async Task Create_MakesAVirtualMachineWithItsOwnDiskOnTheIsolatedBridgeWithLimits()
    {
        await incus.Create("arm-one", CancellationToken.None);

        Assert.Equal("incus init images:ubuntu/24.04 arm-one --vm --network armbr0 -c limits.cpu=2 -c limits.memory=4GiB -d root,size=20GiB", calls[0]);
        Assert.Equal("incus config device set arm-one eth0 security.port_isolation=true", calls[1]);
        Assert.Equal("incus start arm-one", calls[2]);
        Assert.DoesNotContain(calls, call => call.Contains("disk add", StringComparison.Ordinal) || call.Contains("source=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PrepareNetwork_RejectsTheHostTheLocalNetworksAndTheServerPort()
    {
        await incus.PrepareNetwork(52679, CancellationToken.None);

        Assert.Contains(calls, call => call.StartsWith("incus network create armbr0 ", StringComparison.Ordinal));

        foreach (string destination in new[] { "10.77.0.1", "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16" })
        {
            Assert.Contains(calls, call => call.Contains($"rule add armbr0-isolated egress action=reject destination={destination}", StringComparison.Ordinal));
        }

        Assert.Contains(calls, call => call.EndsWith("protocol=tcp destination_port=52679", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PrepareNetwork_FailsWhenARuleIsNotInPlace()
    {
        runner.Setup(x => x.Run("incus", It.Is<IReadOnlyList<string>>(arguments => arguments.Contains("show")), It.IsAny<CancellationToken>())).ReturnsAsync((0, "egress: []"));

        await Assert.ThrowsAsync<IOException>(() => incus.PrepareNetwork(52679, CancellationToken.None));
    }

    [Fact]
    public async Task SnapshotsAndResets_UseTheSnapshotCommands()
    {
        await incus.Snapshot("arm-one", "before", CancellationToken.None);
        await incus.Restore("arm-one", "before", CancellationToken.None);

        Assert.Equal(["incus exec arm-one -- sync", "incus snapshot create arm-one before", "incus snapshot restore arm-one before", "incus start arm-one"], calls);
        Assert.Equal(["snap0", "snap1"], await incus.Snapshots("arm-one", CancellationToken.None));
    }

    [Fact]
    public async Task CloneAndDelete_CopyOnlyTheInstanceAndRemoveTheDisk()
    {
        await incus.Clone("arm-one", "arm-two", CancellationToken.None);
        await incus.Delete("arm-one", CancellationToken.None);

        Assert.Equal(["incus copy arm-one arm-two --instance-only", "incus delete arm-one --force"], calls);
    }

    [Fact]
    public async Task AFailedCommand_RaisesWhatIncusSaid()
    {
        runner.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync((1, "Instance not found"));

        IOException failure = await Assert.ThrowsAsync<IOException>(() => incus.Delete("none", CancellationToken.None));

        Assert.Contains("Instance not found", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Exec_RunsTheProgramInTheMachineInItsFolderWithTheVariables() =>
        Assert.Equal(["exec", "arm-one", "--cwd", "/work", "--env", "A=1", "--", "git", "status"], incus.Exec("arm-one", "/work", new Dictionary<string, string> { ["A"] = "1" }, ["git", "status"]));

    [Fact]
    public async Task Check_AcceptsAWorkingIncus() => Assert.Null(await incus.Check(CancellationToken.None));

    [Fact]
    public async Task Check_TellsTheUserWhenIncusIsNotInstalled()
    {
        runner.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new Win32Exception(2));

        string? notice = await incus.Check(CancellationToken.None);

        Assert.Contains("not installed", notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Check_TellsTheUserWhenTheirAccountMayNotUseIncus()
    {
        runner.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync((1, "Error: Get \"http://unix.socket/1.0\": permission denied"));

        string? notice = await incus.Check(CancellationToken.None);

        Assert.Contains("incus-admin", notice, StringComparison.Ordinal);
    }
}
