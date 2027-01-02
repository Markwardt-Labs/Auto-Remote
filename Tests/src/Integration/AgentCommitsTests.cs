namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class AgentCommitsTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private readonly AgentCommits agents;

    private WorkspaceInfo workspace = null!;

    private GitPerson? person = new("Boss", "boss@example.com");

    public AgentCommitsTests()
    {
        agents = new AgentCommits(git, new CommitScope(_ => person));
        agents.Open(temp.Path);
    }

    public async Task InitializeAsync()
    {
        workspace = new WorkspaceInfo { Id = Guid.NewGuid(), Folder = Directory.CreateDirectory(temp.Combine("app")).FullName };
        await Git(workspace.Folder, "init", "--initial-branch=main");
        await Git(workspace.Folder, "config", "user.name", "Repository");
        await Git(workspace.Folder, "config", "user.email", "repository@example.com");
        await Git(workspace.Folder, "commit", "--allow-empty", "-m", "first");
    }

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    private async Task<string> Git(string folder, params string[] arguments)
    {
        GitOutput output = await git.Run(folder, arguments, CancellationToken.None);
        Assert.True(output.ExitCode == 0, output.Error);
        return output.Output.Trim();
    }

    // Commits as the AI does, with a git of its own that got the variables of the server.
    private async Task<string> Commit(string folder)
    {
        ProcessStartInfo start = new("git", ["commit", "--allow-empty", "-m", "by the AI"]) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };

        foreach ((string name, string value) in agents.Environment)
        {
            start.Environment[name] = value;
        }

        using Process process = Process.Start(start)!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        return await Git(folder, "log", "-1", "--format=%an <%ae>, %cn <%ce>%n%b");
    }

    [Fact]
    public async Task Write_MakesTheCommitsOfTheAiThoseOfTheSetPersonUntilThereIsNone()
    {
        await agents.Write(workspace, CancellationToken.None);

        Assert.Equal("Boss <boss@example.com>, Boss <boss@example.com>", await Commit(workspace.Folder));

        person = new GitPerson("Other", "other@example.com");
        await agents.Write(workspace, CancellationToken.None);

        Assert.Equal("Other <other@example.com>, Other <other@example.com>", await Commit(workspace.Folder));

        person = null;
        await agents.Write(workspace, CancellationToken.None);

        Assert.Equal("Repository <repository@example.com>, Repository <repository@example.com>", await Commit(workspace.Folder));
    }

    [Fact]
    public async Task Write_LeavesTheCommitsOfAWorkspaceThatIsNotTrackedToGit()
    {
        await agents.Write(workspace, CancellationToken.None);

        await agents.Write(workspace with { IsTracked = false }, CancellationToken.None);

        Assert.Equal("Repository <repository@example.com>, Repository <repository@example.com>", await Commit(workspace.Folder));
    }

    [Fact]
    public async Task Write_OfAWorktreeSaysNothingAboutTheRepositoryItBelongsTo()
    {
        string side = temp.Combine("side");
        await Git(workspace.Folder, "worktree", "add", "-b", "side", side);

        await agents.Write(new WorkspaceInfo { Id = Guid.NewGuid(), Folder = side }, CancellationToken.None);

        Assert.Equal("Boss <boss@example.com>, Boss <boss@example.com>", await Commit(side));
        Assert.Equal("Repository <repository@example.com>, Repository <repository@example.com>", await Commit(workspace.Folder));
    }

    [Fact]
    public async Task Write_ReplacesWhatAnEarlierReleaseWroteWithItsCoAuthorsAndHooks()
    {
        string folder = Directory.CreateDirectory(Path.Combine(workspace.Folder, ".git", "auto-remote", "hooks")).FullName;
        string hook = Path.Combine(folder, "commit-msg");
        await File.WriteAllTextAsync(hook, "#!/bin/sh\nprintf '\\nCo-authored-by: Ada <ada@example.com>\\n' >> \"$1\"\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string credit = Path.Combine(workspace.Folder, ".git", "auto-remote", "credit");
        await Git(workspace.Folder, "config", "--file", credit, "author.name", "Ada");
        await Git(workspace.Folder, "config", "--file", credit, "auto-remote.coauthor", "Ada <ada@example.com>");
        await Git(workspace.Folder, "config", "--file", credit, "core.hooksPath", folder);

        await agents.Write(workspace, CancellationToken.None);

        Assert.Equal("Boss <boss@example.com>, Boss <boss@example.com>", await Commit(workspace.Folder));
        Assert.Equal(["author.email", "author.name", "committer.email", "committer.name"], (await Git(workspace.Folder, "config", "--file", credit, "--name-only", "--list")).Split('\n').Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Write_LeavesAFolderThatIsNoRepositoryAsItIs()
    {
        string folder = Directory.CreateDirectory(temp.Combine("plain")).FullName;

        await agents.Write(new WorkspaceInfo { Id = Guid.NewGuid(), Folder = folder }, CancellationToken.None);

        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }
}
