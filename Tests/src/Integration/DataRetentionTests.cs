namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class DataRetentionTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose() => temp.Dispose();

    private string Make(string name, int daysOld = 0)
    {
        string path = temp.Combine(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysOld));
        return path;
    }

    [Fact]
    public async Task Purge_RemovesWhatIsOldOrLeftBehind()
    {
        Guid id = Guid.NewGuid();
        Mock<IWorkspaceManager> workspaces = new();
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Workspaces = [new() { Id = id, Folder = temp.Path }], Groups = [] });
        workspaces.Setup(x => x.Sides()).Returns([]);
        Mock<IWorkspaceStore> store = new();
        Mock<IActivityLog> journal = new();
        Mock<ISessionRecords> sessions = new();
        DataRetention retention = new(workspaces.Object, store.Object, journal.Object, sessions.Object, Mock.Of<ILog>());

        string[] kept = [Make($"inputs/{id:N}.json", 100), Make($"chats/{Guid.NewGuid():N}.jsonl"), Make("models/ggml-small.en.bin"), Make("swarm/outbox/ab/new"), Make("swarm/repos/new.git/HEAD"), Make("drafts.json", 100), Make("chats/notes.txt", 100)];
        string[] removed = [Make($"chats/{Guid.NewGuid():N}.jsonl", 100), Make($"inputs/{id:N}.json.tmp", 2), Make($"history/{Guid.NewGuid():N}.jsonl"), Make("native/0.0.1/a.so"), Make("models/ggml-tiny.bin"), Make("swarm/outbox/ab/old", 100)];

        await retention.Purge(new ServerConfig { Key = "k", DataFolder = temp.Path }, CancellationToken.None);

        Assert.All(kept, path => Assert.True(File.Exists(path), path));
        Assert.All(removed, path => Assert.False(File.Exists(path), path));
        store.Verify(x => x.PurgeMessages(It.Is<DateTimeOffset>(before => before < DateTimeOffset.UtcNow.AddDays(-29) && before > DateTimeOffset.UtcNow.AddDays(-31)), It.IsAny<CancellationToken>()));
        sessions.Verify(x => x.Prune(TimeSpan.FromDays(1), It.Is<TimeSpan>(unused => Math.Abs(unused.TotalDays - 30) < 1), It.IsAny<CancellationToken>()));
        journal.Verify(x => x.Purge(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()));
    }
}
