namespace Markwardt.AutoRemote.Tests.Integration;

/// <summary>
/// Looks at where an AI's command ends up without ever sending a signal: were it not apart, a signal would reach whatever runs the tests.
/// </summary>
public sealed class ProcessApartTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose() => temp.Dispose();

    private Process Run(string command)
    {
        ProcessStartInfo start = new("/bin/sh") { WorkingDirectory = temp.Path, RedirectStandardOutput = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(command);
        return Process.Start(start.Apart())!;
    }

    [Fact]
    public async Task Apart_RunsTheCommandWhereItsGroupAndItsParentAreNotTheServers()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using Process process = Run("echo \"$PPID $(cut -d' ' -f5 /proc/$$/stat) $(cut -d' ' -f6 /proc/$$/stat) $$\"");
        string[] found = (await process.StandardOutput.ReadToEndAsync()).Trim().Split(' ');
        await process.WaitForExitAsync();

        (int parent, string group, string session, string shell) = (int.Parse(found[0]), found[1], found[2], found[3]);
        string[] server = (await File.ReadAllTextAsync("/proc/self/stat")).Split(") ")[1].Split(' ');
        Assert.NotEqual(Environment.ProcessId, parent);
        Assert.Equal((shell, shell), (group, session));
        Assert.NotEqual(server[2], group);
    }

    [Theory]
    [InlineData("exit 7", 7)]
    [InlineData("kill -TERM $$", 143)]
    public async Task Apart_ReportsHowTheCommandEnded(string command, int expected)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using Process process = Run(command);
        await process.WaitForExitAsync();

        Assert.Equal(expected, process.ExitCode);
    }

    [Fact]
    public async Task Apart_StoppingTheProcessStopsWhatTheCommandStarted()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using Process process = Run("sleep 60 & echo $!; wait");
        int sleeping = int.Parse((await process.StandardOutput.ReadLineAsync())!);

        process.Kill(true);
        await process.WaitForExitAsync();

        await Gone(sleeping);
    }

    private async Task Gone(int id)
    {
        string path = $"/proc/{id}/stat";

        for (int attempt = 0; attempt < 100 && File.Exists(path) && !(await File.ReadAllTextAsync(path)).Contains(") Z "); attempt++)
        {
            await Task.Delay(50);
        }

        Assert.True(!File.Exists(path) || (await File.ReadAllTextAsync(path)).Contains(") Z "));
    }
}
