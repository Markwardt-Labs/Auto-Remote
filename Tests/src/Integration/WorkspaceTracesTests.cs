namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class WorkspaceTracesTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    public void Dispose() => temp.Dispose();

    private async Task<string> Git(string folder, params string[] arguments)
    {
        GitOutput output = await git.Run(folder, arguments, CancellationToken.None);
        Assert.True(output.ExitCode == 0, output.Error);
        return output.Output.Trim();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Remove_TakesOutWhatTheServerAddedAndLeavesTheUsersFiles(bool sharedRepository)
    {
        string folder = Directory.CreateDirectory(temp.Combine("app")).FullName;
        await Git(folder, "init");
        File.WriteAllText(Path.Combine(folder, "mine.txt"), "x");
        await Git(folder, "add", ".");
        await Git(folder, "commit", "-m", "first");
        await Git(folder, "update-ref", "refs/auto-remote/backup/1/main", "HEAD");
        Directory.CreateDirectory(Path.Combine(folder, ".git", "auto-remote"));
        Directory.CreateDirectory(Path.Combine(folder, ".auto-remote-attachments"));
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = folder };
        List<WorkspaceInfo> all = [workspace];

        if (sharedRepository)
        {
            await Git(folder, "worktree", "add", temp.Combine("other"));
            all.Add(new WorkspaceInfo { Id = Guid.NewGuid(), Folder = temp.Combine("other") });
        }

        Mock<IWorkspaceManager> workspaces = new();
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Workspaces = all, Groups = [] });
        AgentCommits agents = new(git);
        agents.Open(temp.Path);
        await agents.Write(folder, new CommitSignature { Author = new GitPerson("A", "a@example.com") }, CancellationToken.None);

        await new WorkspaceTraces(workspaces.Object, git, agents, Mock.Of<ILog>()).Remove(workspace, CancellationToken.None);

        Assert.False(Directory.Exists(Path.Combine(folder, ".auto-remote-attachments")));
        Assert.DoesNotContain("includeIf", File.ReadAllText(temp.Combine("credit.gitconfig")));
        Assert.Equal(sharedRepository, Directory.Exists(Path.Combine(folder, ".git", "auto-remote")));
        Assert.Equal(sharedRepository, (await Git(folder, "for-each-ref", "refs/auto-remote")).Length > 0);
        Assert.Equal("x", File.ReadAllText(Path.Combine(folder, "mine.txt")));
    }
}
