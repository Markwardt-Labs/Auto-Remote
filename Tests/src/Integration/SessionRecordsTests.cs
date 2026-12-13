namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class SessionRecordsTests : IDisposable
{
    public SessionRecordsTests()
    {
        workspace = new() { Id = Guid.NewGuid(), Folder = temp.Combine("app"), SessionId = current };
        Use(workspace);
        workspaces.Setup(x => x.Sides()).Returns([]);
        host.Setup(x => x.Get()).Returns(new AiEnvironment { ClaudeConfigFolder = temp.Combine("claude"), CodexConfigFolder = temp.Combine("codex") });
        host.Setup(x => x.SessionStore).Returns(temp.Combine("liveai"));
        host.Setup(x => x.Prompter).Returns(prompter.Object);
        prompter.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. stored]);
        prompter.Setup(x => x.Delete(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((string id, CancellationToken _) =>
        {
            deleted.Add(id);
            return true;
        });
        records = new(host.Object, workspaces.Object);
    }

    private readonly TempFolder temp = new();

    private readonly string current = Guid.NewGuid().ToString("N");

    private readonly WorkspaceInfo workspace;

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPrompterHost> host = new();

    private readonly Mock<IPrompter> prompter = new();

    private readonly List<PromptSessionInfo> stored = [];

    private readonly List<string> deleted = [];

    private readonly SessionRecords records;

    public void Dispose() => temp.Dispose();

    private void Use(params WorkspaceInfo[] all) => workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Workspaces = all, Groups = [] });

    private void Store(string id, string folder, int daysAgo = 0) => stored.Add(new() { Id = id, Provider = PromptProvider.Claude, WorkspacePath = folder, LastLoaded = DateTimeOffset.UtcNow.AddDays(-daysAgo) });

    private string Make(string name)
    {
        string path = temp.Combine(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forget_DeletesEveryConversationOfTheFolderAndWhatTheToolsKeepBesideThem(bool usedOtherwise)
    {
        string replaced = Guid.NewGuid().ToString("N");
        Store(current, workspace.Folder);
        Store(replaced, workspace.Folder);
        Store(Guid.NewGuid().ToString("N"), temp.Combine("other"));
        Make($"liveai/Sessions/{current}.json");
        File.WriteAllText(temp.Combine($"liveai/Sessions/{current}.json"), """{"aiSessionId":"abc-1"}""");
        string[] beside = [Make("claude/file-history/abc-1/a"), Make("claude/session-env/abc-1/a"), Make("claude/debug/abc-1.txt"), Make("codex/shell_snapshots/abc-1.2.sh")];
        string memory = Make("claude/projects/-app/memory/note.md");
        string transcript = Make("claude/projects/-app/abc-1.jsonl");
        string users = usedOtherwise ? Make("claude/projects/-app/mine.jsonl") : string.Empty;
        // Live AI removes the transcript itself.
        prompter.Setup(x => x.Delete(current, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            deleted.Add(current);
            File.Delete(transcript);
            return true;
        });

        await records.Forget(workspace, CancellationToken.None);

        Assert.Equal([current, replaced], deleted);
        Assert.All(beside, path => Assert.False(File.Exists(path), path));
        Assert.Equal(usedOtherwise, File.Exists(memory));
    }

    [Fact]
    public async Task Forget_LeavesTheOtherConversationsOfAFolderAnotherWorkspaceUses()
    {
        Use(workspace, new WorkspaceInfo { Id = Guid.NewGuid(), Folder = workspace.Folder });
        Store(current, workspace.Folder);
        Store(Guid.NewGuid().ToString("N"), workspace.Folder);

        await records.Forget(workspace, CancellationToken.None);

        Assert.Equal([current], deleted);
    }

    [Fact]
    public async Task Prune_DeletesTheConversationsNoWorkspaceHasAnyMore()
    {
        string orphan = Guid.NewGuid().ToString("N");
        Store(current, temp.Combine("moved"), 10);
        Store(Guid.NewGuid().ToString("N"), workspace.Folder, 10);
        Store(Guid.NewGuid().ToString("N"), temp.Combine("gone"));
        Store(orphan, temp.Combine("gone"), 10);

        await records.Prune(TimeSpan.FromDays(1), TimeSpan.FromDays(30), CancellationToken.None);
        Assert.Equal([orphan], deleted);

        deleted.Clear();
        Use();
        await records.Prune(TimeSpan.FromDays(1), TimeSpan.FromDays(30), CancellationToken.None);
        Assert.Empty(deleted);
    }
}
