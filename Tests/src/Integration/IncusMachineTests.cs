namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class IncusMachineTests
{
    private readonly string? command = Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS");

    [IncusFact]
    public async Task AMachine_BootsSnapshotsResetsClonesAndIsDeleted()
    {
        Incus incus = new(new CommandRunner(), new IsolationLimits { Cpus = 1, Memory = "1GiB", Disk = "10GiB" }, command!);
        CancellationToken none = CancellationToken.None;
        string name = $"armtest-{Guid.NewGuid():N}"[..16];
        string copy = $"{name}c";
        Assert.Null(await incus.Check(none));
        await incus.PrepareNetwork(52679, none);

        try
        {
            await incus.Create(name, new IsolationLimits().Image, "/tmp/auto-remote-test", none);
            Assert.Equal("/tmp/auto-remote-test", await incus.Owner(name, none));
            await Ready(incus, name);
            await Exec(incus, name, "echo before > /root/note");
            await incus.Snapshot(name, "base", none);
            await Exec(incus, name, "echo after > /root/note");
            Assert.Equal("after", (await Exec(incus, name, "cat /root/note")).Trim());
            Assert.Contains("base", await incus.Snapshots(name, none));

            await incus.Restore(name, "base", none);

            if (!await incus.IsRunning(name, none))
            {
                await incus.Start(name, none);
            }

            await Ready(incus, name);
            Assert.Equal("before", (await Exec(incus, name, "cat /root/note")).Trim());

            await incus.Stop(name, none);
            Assert.False(await incus.IsRunning(name, none));
            Assert.Empty(await incus.Apply(name, none));
            await incus.Start(name, none);
            await Ready(incus, name);
            Assert.True(await incus.FreeSpace(none) > 0);

            await incus.Clone(name, copy, none);
            Assert.Empty(await incus.Snapshots(copy, none));
        }
        finally
        {
            await incus.Delete(name, none);
            await incus.Delete(copy, none).ContinueWith(_ => { });
        }
    }

    private async Task Ready(Incus incus, string name)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            (int code, _) = await new CommandRunner().Run(command!, incus.Exec(name, "/", new Dictionary<string, string>(), ["true"]), CancellationToken.None);

            if (code == 0)
            {
                return;
            }

            await Task.Delay(3000);
        }

        throw new TimeoutException("The machine did not come up.");
    }

    private async Task<string> Exec(Incus incus, string name, string script)
    {
        (int code, string output) = await new CommandRunner().Run(command!, incus.Exec(name, "/", new Dictionary<string, string>(), ["sh", "-c", script]), CancellationToken.None);
        Assert.True(code == 0, output);
        return output;
    }
}
