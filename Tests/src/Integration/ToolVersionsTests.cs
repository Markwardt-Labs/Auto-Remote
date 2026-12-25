namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class ToolVersionsTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose() => temp.Dispose();

    private string Tool(string body)
    {
        string path = Path.Combine(temp.Path, Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    [Theory]
    [InlineData("echo '2.1.358 (Claude Code)'", "2.1.358")]
    [InlineData("echo 'codex-cli 0.147.0'", "0.147.0")]
    [InlineData("echo 1.0.0-beta.2", "1.0.0-beta.2")]
    [InlineData("echo nothing to tell", null)]
    [InlineData("echo 1.2.3; exit 1", null)]
    public async Task Read_TakesTheNumberAToolTellsAsItsVersion(string body, string? version)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(version, await new ToolVersions().Read(Tool(body), CancellationToken.None));
    }

    [Fact]
    public async Task Read_GivesNothingForAToolThatIsNotThereOrDoesNotAnswerInTime()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        ToolVersions versions = new() { Timeout = TimeSpan.FromMilliseconds(200) };

        Assert.Null(await versions.Read(Path.Combine(temp.Path, "missing"), CancellationToken.None));
        Assert.Null(await versions.Read(string.Empty, CancellationToken.None));
        Assert.Null(await versions.Read(Tool("sleep 30"), CancellationToken.None));
    }
}
