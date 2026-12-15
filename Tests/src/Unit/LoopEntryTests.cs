namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class LoopEntryTests : IAsyncLifetime
{
    public LoopEntryTests()
    {
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(workspace);
        workspaces.Setup(x => x.All(It.IsAny<CancellationToken>())).ReturnsAsync([workspace]);
        store.Setup(x => x.LoadInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. stored]);
        store.Setup(x => x.SaveInputs(workspace.Id, It.IsAny<IReadOnlyList<SavedInput>>(), It.IsAny<CancellationToken>())).Returns((Guid _, IReadOnlyList<SavedInput> saved, CancellationToken _) =>
        {
            stored = [.. saved];
            return Task.CompletedTask;
        });
        prompts.Setup(x => x.IsBusy(workspace.Id)).Returns(() => busy);
        prompts.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(() =>
        {
            busy = true;
            return Task.CompletedTask;
        });
        inputs = new SavedInputs(store.Object, workspaces.Object, events, Mock.Of<ISpeechService>());
        loops = new WorkspaceLoops(workspaces.Object, prompts.Object, new WorkspaceActivity(events), Mock.Of<IUsageService>(), events, TimeSpan.FromMilliseconds(10), inputs: inputs);
    }

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IWorkspaceStore> store = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly EventHub events = new();

    private readonly TempFolder temp = new();

    private readonly CancellationTokenSource stopping = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly SavedInputs inputs;

    private readonly WorkspaceLoops loops;

    private volatile List<SavedInput> stored = [];

    private volatile bool busy;

    public Task InitializeAsync() => loops.Open(temp.Path, stopping.Token);

    public async Task DisposeAsync()
    {
        await loops.Cancel(workspace.Id);
        await stopping.CancelAsync();
        stopping.Dispose();
        temp.Dispose();
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private LoopSettings Runs(string prompt, int runs) => new() { Prompt = prompt, Condition = LoopCondition.Runs, Runs = runs };

    [Fact]
    public async Task TheNextRun_IsQueuedAsTheLoopIsAndGoesWithIt()
    {
        await loops.Start(workspace.Id, Runs("check", 3), CancellationToken.None);
        await Until(() => stored.Count == 1 && loops.Get(workspace.Id)!.Runs == 1);
        SavedInput run = stored[0];
        Assert.Equal(("check", true, true, Runs("check", 3)), (run.Text, run.IsLoop, run.IsQueued, run.Repeat));

        await loops.Update(workspace.Id, Runs("check again", 4), null, CancellationToken.None);

        Assert.Equal((run.Id, "check again", 4), (stored.Single().Id, stored.Single().Text, stored.Single().Repeat!.Runs));

        await loops.CancelShown(workspace.Id, null);

        Assert.Empty(stored);
    }

    [Fact]
    public async Task TheNextRun_GoesOnceTheLastRunStartsAndComesBackWithMoreRuns()
    {
        await loops.Start(workspace.Id, Runs("check", 1), CancellationToken.None);
        await Until(() => loops.Get(workspace.Id)!.Runs == 1 && stored.Count == 0);

        await loops.Update(workspace.Id, Runs("check", 2), null, CancellationToken.None);

        Assert.True(Assert.Single(stored).IsLoop);
    }

    [Fact]
    public async Task Open_TakesOutTheNextRunOfALoopThatIsGone()
    {
        stored = [new SavedInput { Id = Guid.NewGuid(), Text = "gone", Time = DateTimeOffset.UtcNow, IsQueued = true, IsLoop = true }, new SavedInput { Id = Guid.NewGuid(), Text = "kept", Time = DateTimeOffset.UtcNow, IsQueued = true }];

        await loops.Open(temp.Path, stopping.Token);

        Assert.Equal(["kept"], stored.Select(input => input.Text));
    }
}
