namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class AttachmentCleanupTests : IDisposable
{
    public AttachmentCleanupTests()
    {
        store.Open(temp.Combine("workspaces.json"));
        workspace = new() { Id = Guid.NewGuid(), Folder = Directory.CreateDirectory(temp.Combine("work")).FullName };
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Workspaces = [workspace], Groups = [] });
        workspaces.Setup(x => x.Sides()).Returns([]);
        workspaces.Setup(x => x.GetCycles(It.IsAny<Guid>())).Returns([]);
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        cleanup = new(workspaces.Object, store, loops.Object, queue.Object, prompts.Object, followUps.Object, Mock.Of<ILog>(), _ => suspended);
    }

    private readonly TempFolder temp = new();

    private readonly WorkspaceStore store = new();

    private readonly WorkspaceInfo workspace;

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IWorkspaceLoops> loops = new();

    private readonly Mock<IWorkQueue> queue = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IFollowUps> followUps = new();

    private readonly AttachmentCleanup cleanup;

    private bool suspended;

    public void Dispose() => temp.Dispose();

    private async Task<string> Attach(string name, DateTime? written = null)
    {
        string path = await store.SaveAttachment(workspace.Id, name, new byte[] { 1 }, CancellationToken.None);
        File.SetLastWriteTimeUtc(path, written ?? DateTime.UnixEpoch);
        return path;
    }

    private async Task SweepTwice()
    {
        await cleanup.Sweep(CancellationToken.None);
        await cleanup.Sweep(CancellationToken.None);
    }

    [Fact]
    public async Task Sweep_RemovesAFileNoWorkNeedsOnceItWasFoundSoTwice()
    {
        string used = await Attach("used.txt");
        string unsent = await Attach("unsent.txt", DateTime.UtcNow);

        await cleanup.Sweep(CancellationToken.None);
        Assert.True(File.Exists(used));
        await cleanup.Sweep(CancellationToken.None);

        Assert.Equal((false, true), (File.Exists(used), File.Exists(unsent)));
    }

    [Theory]
    [InlineData("queue")]
    [InlineData("followUps")]
    [InlineData("prompts")]
    [InlineData("input")]
    [InlineData("cycle")]
    [InlineData("suspended")]
    public async Task Sweep_KeepsWhatWorkStillNeeds(string holder)
    {
        string path = await Attach("a.txt");
        string name = Path.GetFileName(path);
        queue.Setup(x => x.Names(name)).Returns(holder == "queue");
        followUps.Setup(x => x.Names(name)).Returns(holder == "followUps");
        prompts.Setup(x => x.Holds(workspace.Id, name)).Returns(holder == "prompts");
        suspended = holder == "suspended";

        if (holder == "cycle")
        {
            CycleSettings settings = new() { Repeat = new LoopSettings { Prompt = $"look\nAttached file: {path}" } };
            workspaces.Setup(x => x.GetCycles(workspace.Id)).Returns([new StoredCycle { Cycle = new ChangeCycle { Id = Guid.NewGuid(), Settings = settings }, Author = new Contributor() }]);
        }

        if (holder == "input")
        {
            await store.SaveInputs(workspace.Id, [new SavedInput { Id = Guid.NewGuid(), Text = $"look\nAttached file: {path}", Time = DateTimeOffset.UtcNow }], CancellationToken.None);
        }

        await SweepTwice();

        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Sweep_RemovesTheFolderOfAWorkspaceThatIsGoneAndTheCopiesWithoutAnOriginal()
    {
        string gone = Directory.CreateDirectory(store.AttachmentsFolder(Guid.NewGuid())).FullName;
        File.WriteAllText(Path.Combine(gone, "0123abcd-old.txt"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(gone, "0123abcd-old.txt"), DateTime.UnixEpoch);
        string kept = await Attach("kept.txt", DateTime.UtcNow);
        string copies = Directory.CreateDirectory(Path.Combine(workspace.Folder, ".auto-remote-attachments")).FullName;
        File.WriteAllText(Path.Combine(copies, Path.GetFileName(kept)), "x");
        File.WriteAllText(Path.Combine(copies, "0123abcd-old.txt"), "x");
        File.WriteAllText(Path.Combine(copies, "mine.txt"), "x");

        await SweepTwice();

        Assert.False(Directory.Exists(gone));
        Assert.Equal([Path.GetFileName(kept), "mine.txt"], Directory.GetFiles(copies).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public async Task APromptThatGoesBackToItsClientKeepsItsFilesAndOneThatNamesAGoneFileIsRefused()
    {
        string path = await Attach("a.txt");
        string prompt = $"look\nAttached file: {path}";

        cleanup.Keep(prompt);
        await SweepTwice();

        Assert.True(File.Exists(path));
        cleanup.Require(prompt);
        File.Delete(path);
        Assert.Throws<RequestException>(() => cleanup.Require(prompt));
        cleanup.Require("no files");
    }
}
