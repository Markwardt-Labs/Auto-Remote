namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class AutomationStoreTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Guid id = Guid.NewGuid();

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task Open_DropsTheWorkThatOnlyAnEarlierReleaseHadAndKeepsTheRest()
    {
        WorkStep delegated = new() { Source = ActivitySource.Stop, Text = "results" };
        WorkStep kept = new() { Source = ActivitySource.Queue, Text = "kept" };
        AutomationStore earlier = new();
        await earlier.Open(temp.Path, CancellationToken.None);
        earlier.Save(() => new Dictionary<Guid, StoredAutomation> { [id] = new() { IsStopped = true, Step = delegated, Retry = delegated, Backlog = [delegated, kept] } });
        await earlier.Flush();
        string file = temp.Combine("automation.json");
        string written = await File.ReadAllTextAsync(file);
        await File.WriteAllTextAsync(file, written.Replace("\"Stop\"", "\"DelegatedResults\"").Replace("\"version\": 2", "\"version\": 1"));

        StoredAutomation state = (await new AutomationStore().Open(temp.Path, CancellationToken.None))[id];

        Assert.True(state.IsStopped);
        Assert.Null(state.Step);
        Assert.Null(state.Retry);
        Assert.Equal("kept", Assert.Single(state.Backlog).Text);
        Assert.True(File.Exists(file + ".v1.bak"));
    }
}
