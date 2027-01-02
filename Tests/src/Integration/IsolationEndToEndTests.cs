namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class IsolationEndToEndTests
{
    private readonly string? command = Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS");

    [IncusFact]
    public async Task AnIsolatedWorkspace_RunsGitAndCommandsInItsMachineAndKeepsTheHostFolderUntouched()
    {
        CancellationToken none = CancellationToken.None;
        string data = Path.Combine(Path.GetTempPath(), "autoremote-iso-" + Guid.NewGuid().ToString("N"));
        string host = Path.Combine(data, "host");
        Directory.CreateDirectory(host);
        await File.WriteAllTextAsync(Path.Combine(host, "seed.txt"), "seed");
        CommandRunner runner = new();
        Isolation isolation = new(config => new Incus(runner, new IsolationLimits { Cpus = 1, Memory = "2GiB", Disk = "10GiB" }, config.IncusCommand), runner, Mock.Of<ILog>());
        isolation.Open(new ServerConfig { Key = "k", DataFolder = data, Port = 52679, IncusCommand = command! });
        Guid id = Guid.NewGuid();
        GitService git = new(isolation);
        WorkspaceFileBrowser files = new();

        try
        {
            IsolatedWorkspace machine = await isolation.Make(id, host, none);
            WorkspaceInfo workspace = new() { Id = id, Folder = machine.MountFolder, IsIsolated = true };

            Assert.Equal("seed", await File.ReadAllTextAsync(Path.Combine(machine.MountFolder, "seed.txt")));
            Assert.False((await git.Status(machine.MountFolder, none)).IsRepo);

            (int code, string output) = await isolation.Run(id, machine.Inside, "git init -q && git config user.email a@b.c && git config user.name A && git add -A && git commit -q -m first && ln -s /etc/passwd link", none);
            Assert.True(code == 0, output);
            Assert.True((await git.Status(machine.MountFolder, none)).IsRepo);
            Assert.False(Directory.Exists(Path.Combine(host, ".git")));
            Assert.Equal(machine.MountFolder, (await git.Run(machine.MountFolder, ["rev-parse", "--show-toplevel"], none)).Output.Trim());
            Assert.Equal("host", Path.GetFileName(machine.MountFolder));

            using (Process lasting = isolation.Start(new PromptToolCommand { WorkspaceFolder = machine.MountFolder, WorkingFolder = machine.MountFolder, Command = "sleep 600" }))
            {
                await Task.Delay(3000, none);
                lasting.Kill(true);
                await Task.Delay(5000, none);
                Assert.Equal(string.Empty, (await Shell(isolation, id, "pgrep -f '[s]leep 600' || true")).Trim());
            }

            using (Process process = isolation.Start(new PromptToolCommand { WorkspaceFolder = machine.MountFolder, WorkingFolder = machine.MountFolder, Command = "echo made > made.txt; hostname" }))
            {
                string hostname = (await process.StandardOutput.ReadToEndAsync(none)).Trim();
                await process.WaitForExitAsync(none);
                Assert.Equal(machine.Instance, hostname);
            }

            Assert.False(File.Exists(Path.Combine(host, "made.txt")));
            Assert.Equal("made", (await File.ReadAllTextAsync(Path.Combine(machine.MountFolder, "made.txt"))).Trim());
            Assert.Equal((await Shell(isolation, id, "cat /etc/passwd")).Trim(), (await files.Read(workspace, "link", null, none)).Text!.Trim());

            await isolation.Snapshot(id, "base", none);
            await isolation.Run(id, machine.Inside, "echo changed > made.txt", none);
            await isolation.Reset(id, "base", none);
            await WaitForMount(machine.MountFolder);
            Assert.Equal("made", (await File.ReadAllTextAsync(Path.Combine(machine.MountFolder, "made.txt"))).Trim());
        }
        finally
        {
            await isolation.Delete(id, none);
            isolation.Dispose();
            Directory.Delete(data, true);
        }
    }

    [IncusFact]
    public async Task AnIsolatedWorkspace_CannotReachTheHostItsNetworkOrAnotherMachineOrEscapeThroughALink()
    {
        CancellationToken none = CancellationToken.None;
        string data = Path.Combine(Path.GetTempPath(), "autoremote-iso-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(data, "outside");
        Directory.CreateDirectory(outside);
        string canary = Path.Combine(outside, "canary.txt");
        await File.WriteAllTextAsync(canary, "host secret");
        string host = Path.Combine(data, "host");
        Directory.CreateDirectory(host);
        CommandRunner runner = new();
        Isolation isolation = new(config => new Incus(runner, new IsolationLimits { Cpus = 1, Memory = "2GiB", Disk = "10GiB" }, config.IncusCommand), runner, Mock.Of<ILog>());
        isolation.Open(new ServerConfig { Key = "k", DataFolder = data, Port = 52679, IncusCommand = command! });
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        TcpListener listener = new(IPAddress.Any, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            IsolatedWorkspace one = await isolation.Make(first, host, none);
            IsolatedWorkspace two = await isolation.Make(second, host, none);
            string otherAddress = (await Shell(isolation, second, "hostname -I")).Trim().Split(' ')[0];
            Assert.StartsWith("10.77.0.", otherAddress, StringComparison.Ordinal);
            await Shell(isolation, second, "nohup python3 -m http.server 8000 >/dev/null 2>&1 &");
            await Task.Delay(3000);

            Assert.Equal(0, await Connect(isolation, second, otherAddress, 8000));
            Assert.Equal(0, await Connect(isolation, first, "1.1.1.1", 443));
            Assert.NotEqual(0, await Connect(isolation, first, otherAddress, 8000));
            Assert.NotEqual(0, await Connect(isolation, first, "10.77.0.1", port));
            Assert.NotEqual(0, await Connect(isolation, first, "10.77.0.1", 22));

            foreach (IPAddress address in NetworkInterface.GetAllNetworkInterfaces().SelectMany(item => item.GetIPProperties().UnicastAddresses).Select(item => item.Address).Where(item => item.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(item) && !item.ToString().StartsWith("10.77.", StringComparison.Ordinal)))
            {
                Assert.NotEqual(0, await Connect(isolation, first, address.ToString(), port));
            }

            await Shell(isolation, first, $"ln -s {canary} {one.Inside}/file-link && ln -s {outside} {one.Inside}/folder-link && ln -s ../../../../etc/hostname {one.Inside}/relative-link");
            IStore store = (IStore)typeof(Prompter).Assembly.GetType("Markwardt.LiveAi.DiskStore")!.GetMethod("Open", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [one.MountFolder, true])!;

            // Links are followed inside the machine, so one that leads to a file of the machine reads that file and never the host's.
            await using (Stream stream = await store.Open("relative-link", StoreOpenMode.Open, none))
            {
                Assert.Equal(one.Instance, (await new StreamReader(stream).ReadToEndAsync(none)).Trim());
            }

            foreach (string path in new[] { "file-link", "folder-link/canary.txt" })
            {
                await Assert.ThrowsAnyAsync<Exception>(async () =>
                {
                    await using Stream stream = await store.Open(path, StoreOpenMode.Open, none);
                    await new StreamReader(stream).ReadToEndAsync(none);
                });
            }

            // A replacement may swap the link itself for a file of the machine, which is harmless: only the host must stay as it was.
            foreach (string path in new[] { "file-link", "folder-link/new.txt" })
            {
                await Record.ExceptionAsync(async () =>
                {
                    await using Stream stream = await store.Open(path, StoreOpenMode.Replace, none);
                    await stream.WriteAsync("overwritten"u8.ToArray(), none);
                });
            }

            Assert.Equal("host secret", await File.ReadAllTextAsync(canary));
            Assert.False(File.Exists(Path.Combine(outside, "new.txt")));
            Assert.Equal(["canary.txt"], Directory.GetFiles(outside).Select(Path.GetFileName));
            Assert.Equal(string.Empty, (await Shell(isolation, first, "ls /work-does-not-exist 2>/dev/null; true")).Trim());
        }
        finally
        {
            listener.Stop();
            await isolation.Delete(first, none);
            await isolation.Delete(second, none);
            isolation.Dispose();
            Directory.Delete(data, true);
        }
    }

    private async Task<string> Shell(Isolation isolation, Guid id, string script)
    {
        (int code, string output) = await isolation.Run(id, "/work", script, CancellationToken.None);
        Assert.True(code == 0, output);
        return output;
    }

    private async Task<int> Connect(Isolation isolation, Guid id, string address, int port)
        => (await isolation.Run(id, "/work", $"timeout 5 bash -c 'echo > /dev/tcp/{address}/{port}'", CancellationToken.None)).ExitCode;

    private async Task WaitForMount(string folder)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            if (File.Exists(Path.Combine(folder, "made.txt")))
            {
                return;
            }

            await Task.Delay(2000);
        }
    }
}
