namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class SessionRecordsTests : IDisposable
{
    public SessionRecordsTests()
    {
        foreach (string folder in (string[])["app", "other", "gone"])
        {
            Directory.CreateDirectory(temp.Combine(folder));
        }

        prompter = new() { Time = time };
        workspaces.Setup(x => x.Sides(It.IsAny<Guid?>())).Returns([]);
        host.Setup(x => x.Prompter).Returns(prompter);
        records = new(host.Object, workspaces.Object);
    }

    private readonly TempFolder temp = new();

    private readonly TestTime time = new(DateTimeOffset.UtcNow.AddDays(-10));

    private readonly FakePrompter prompter;

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IPrompterHost> host = new();

    private readonly SessionRecords records;

    public void Dispose() => temp.Dispose();

    private void Use(params WorkspaceInfo[] all) => workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Workspaces = all, Groups = [] });

    private WorkspaceInfo Workspace(string folder, string? session = null) => new() { Id = Guid.NewGuid(), Folder = temp.Combine(folder), SessionId = session };

    private async Task<string> Store(string folder)
    {
        await using IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = temp.Combine(folder) });
        return session.Id;
    }

    private IEnumerable<string> Left => prompter.Sessions.Select(session => session.Id);

    [Fact]
    public async Task Forget_DeletesEveryConversationOfTheFolder()
    {
        string current = await Store("app");
        await Store("app");
        string other = await Store("other");
        WorkspaceInfo workspace = Workspace("app", current);
        Use(workspace);

        await records.Forget(workspace, CancellationToken.None);

        Assert.Equal([other], Left);
    }

    [Fact]
    public async Task Forget_LeavesTheOtherConversationsOfAFolderAnotherWorkspaceUses()
    {
        string current = await Store("app");
        string other = await Store("app");
        WorkspaceInfo workspace = Workspace("app", current);
        Use(workspace, Workspace("app"));

        await records.Forget(workspace, CancellationToken.None);

        Assert.Equal([other], Left);
    }

    [Fact]
    public async Task Forget_AConversationThatCannotBeDeleted_StillDeletesTheOthersAndDoesNotFail()
    {
        Mock<IPrompter> failing = new();
        failing.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync([new PromptSessionInfo { Id = "second", Provider = PromptProvider.Claude, WorkspacePath = temp.Combine("app"), LastLoaded = DateTimeOffset.UtcNow, LastUsed = DateTimeOffset.UtcNow }]);
        failing.Setup(x => x.Delete("first", It.IsAny<CancellationToken>())).ThrowsAsync(new PromptException(PromptFailureKind.Connection, "no answer"));
        host.Setup(x => x.Prompter).Returns(failing.Object);
        WorkspaceInfo workspace = Workspace("app", "first");
        Use(workspace);

        await records.Forget(workspace, CancellationToken.None);

        failing.Verify(x => x.Delete("second", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Prune_DeletesTheConversationsNoWorkspaceHasAnyMoreOnceTheyWereUnusedLongEnough()
    {
        string moved = await Store("gone");
        string beside = await Store("app");
        string side = await Store("other");
        string orphan = await Store("gone");
        time.Advance(TimeSpan.FromDays(10));
        string recent = await Store("gone");
        WorkspaceInfo session = Workspace("other", side);
        workspaces.Setup(x => x.Sides(It.IsAny<Guid?>())).Returns([(session.Id, (StoredSideSession)null!)]);
        workspaces.Setup(x => x.Get(session.Id, It.IsAny<CancellationToken>())).ReturnsAsync(session);
        Use(Workspace("app", moved));

        await records.Prune(TimeSpan.FromDays(1), TimeSpan.FromDays(30), CancellationToken.None);

        Assert.Equal([moved, beside, side, recent], Left);
        Assert.DoesNotContain(orphan, Left);
    }

    [Fact]
    public async Task Prune_WithoutAnyWorkspaceWaitsFarLonger()
    {
        string lost = await Store("gone");
        Use();
        time.Advance(TimeSpan.FromDays(10));

        await records.Prune(TimeSpan.FromDays(1), TimeSpan.FromDays(30), CancellationToken.None);

        Assert.Equal([lost], Left);
        time.Advance(TimeSpan.FromDays(25));

        await records.Prune(TimeSpan.FromDays(1), TimeSpan.FromDays(30), CancellationToken.None);

        Assert.Empty(Left);
    }
}
