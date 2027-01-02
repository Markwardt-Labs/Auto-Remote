namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class FilesProgramTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly FilesProgram program = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task Extract_WritesTheWholeProgramToAFolderOfItsVersionAndRemovesOthers()
    {
        string folder = temp.Combine("files");
        Directory.CreateDirectory(Path.Combine(folder, "1.0.0"));
        Directory.CreateDirectory(Path.Combine(folder, "partial"));

        string target = await program.Extract(folder, CancellationToken.None);

        Assert.Equal(Path.Combine(folder, program.Version), target);
        Assert.DoesNotContain('+', program.Version);
        Assert.Equal([target], Directory.GetFileSystemEntries(folder));
        Assert.True(new FileInfo(Path.Combine(target, "Markwardt.LiveAi.Files.dll")).Length > 0);
        Assert.True(File.Exists(Path.Combine(target, "Markwardt.LiveAi.Files.runtimeconfig.json")));
    }

    [Fact]
    public async Task Extract_LeavesAProgramThatIsThereAlready()
    {
        string folder = temp.Combine("files");
        string target = await program.Extract(folder, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(target, "mark"), "x");

        Assert.Equal(target, await program.Extract(folder, CancellationToken.None));

        Assert.True(File.Exists(Path.Combine(target, "mark")));
    }

    [Fact]
    public async Task Extract_RunsWithTheRuntimeOfTheServer()
    {
        string target = await program.Extract(temp.Combine("files"), CancellationToken.None);
        ProcessStartInfo start = new("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(target, "Markwardt.LiveAi.Files.dll"));

        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        string errors = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.DoesNotContain("Could not load file or assembly", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("You must install", errors, StringComparison.Ordinal);
    }
}
