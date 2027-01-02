namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task LoadUpdateStart_IsEmptyWithoutAFile()
    {
        SettingsStore store = new(temp.Combine("settings.json"));

        Assert.Null(await store.LoadUpdateStart(CancellationToken.None));
    }

    [Fact]
    public async Task SaveUpdateStart_KeepsTheTimeAcrossInstancesAndForgetsItOnNull()
    {
        string path = temp.Combine("sub/settings.json");
        DateTime start = new(2026, 11, 12, 11, 30, 15, DateTimeKind.Utc);
        await new SettingsStore(path).SaveUpdateStart(start, CancellationToken.None);

        SettingsStore reopened = new(path);

        Assert.Equal(start, await reopened.LoadUpdateStart(CancellationToken.None));

        await reopened.SaveUpdateStart(null, CancellationToken.None);
        await reopened.SaveUpdateStart(null, CancellationToken.None);

        Assert.Null(await reopened.LoadUpdateStart(CancellationToken.None));
    }

    [Fact]
    public async Task LoadUpdateStart_IgnoresAFileThatHoldsNoTime()
    {
        string path = temp.Combine("settings.json");
        await File.WriteAllTextAsync(path + ".update", "not a time");

        Assert.Null(await new SettingsStore(path).LoadUpdateStart(CancellationToken.None));
    }

    [Fact]
    public async Task SaveUpdateStart_WithNullDoesNotThrowWhenTheFileCannotBeRemoved()
    {
        string path = temp.Combine("settings.json");
        Directory.CreateDirectory(path + ".update");
        await File.WriteAllTextAsync(Path.Combine(path + ".update", "keep"), "x");

        await new SettingsStore(path).SaveUpdateStart(null, CancellationToken.None);

        Assert.Null(await new SettingsStore(path).LoadUpdateStart(CancellationToken.None));
    }

    private async Task<(ConnectionSettings? Loaded, string Written)> Read(string content)
    {
        string path = temp.Combine("settings.json");
        await File.WriteAllTextAsync(path, content);
        ConnectionSettings? loaded = await new SettingsStore(path).Load(CancellationToken.None);
        return (loaded, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Load_IsEmptyWithoutAFileOrWithAnUnreadableOne()
    {
        Assert.Null(await new SettingsStore(temp.Combine("settings.json")).Load(CancellationToken.None));
        Assert.Null((await Read("not json")).Loaded);
    }

    [Fact]
    public async Task Save_WritesAnOrdinaryConnectionWithoutTheLocalFieldAndKeepsALocalOneWithoutAKey()
    {
        string path = temp.Combine("sub/settings.json");
        SettingsStore store = new(path);
        ConnectionSettings ordinary = new() { Host = "box", Port = 5, AccessKey = "k" };
        ConnectionSettings local = new() { Host = "127.0.0.1", Port = 6, AccessKey = string.Empty, Local = true };

        await store.Save(ordinary, CancellationToken.None);
        string written = await File.ReadAllTextAsync(path);

        Assert.Equal(ordinary, await new SettingsStore(path).Load(CancellationToken.None));
        Assert.DoesNotContain("local", written);

        await store.Save(local, CancellationToken.None);

        Assert.Equal(local, await new SettingsStore(path).Load(CancellationToken.None));
    }

    [Fact]
    public async Task Load_TakesTheSelectedServerOfAFileThatListsThemAndWritesItInTheirPlace()
    {
        (ConnectionSettings? loaded, string written) = await Read("""
            {
              "servers": [
                { "id": "11111111-1111-1111-1111-111111111111", "name": "Work", "connection": { "host": "work", "port": 1, "accessKey": "a" } },
                { "id": "22222222-2222-2222-2222-222222222222", "name": "Home", "connection": { "host": "home", "port": 2, "accessKey": "b" } }
              ],
              "selected": "22222222-2222-2222-2222-222222222222"
            }
            """);

        Assert.Equal(new ConnectionSettings { Host = "home", Port = 2, AccessKey = "b" }, loaded);
        Assert.DoesNotContain("servers", written);
        Assert.Equal(loaded, await new SettingsStore(temp.Combine("settings.json")).Load(CancellationToken.None));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"11111111-1111-1111-1111-111111111111\"")]
    public async Task Load_TakesTheFirstServerThatWasNoGuestsWhereTheSelectedOneIsNoneToGoOnWith(string selected)
    {
        (ConnectionSettings? loaded, _) = await Read($$"""
            {
              "servers": [
                { "id": "11111111-1111-1111-1111-111111111111", "name": "Guest", "connection": { "host": "theirs", "port": 1, "accessKey": "", "guestKey": "g" } },
                { "id": "22222222-2222-2222-2222-222222222222", "name": "Mine", "connection": { "host": "127.0.0.1", "port": 2, "accessKey": "", "local": true } },
                { "id": "33333333-3333-3333-3333-333333333333", "name": "Other", "connection": { "host": "other", "port": 3, "accessKey": "c" } }
              ],
              "selected": {{selected}},
              "shared": [{ "id": "44444444-4444-4444-4444-444444444444", "name": "Shared", "connection": { "host": "shared", "port": 4, "accessKey": "", "guestKey": "h" } }]
            }
            """);

        Assert.Equal(new ConnectionSettings { Host = "127.0.0.1", Port = 2, AccessKey = string.Empty, Local = true }, loaded);
    }

    [Theory]
    [InlineData("""{ "servers": [], "selected": null }""")]
    [InlineData("""{ "servers": [], "shared": [{ "id": "44444444-4444-4444-4444-444444444444", "name": "Shared", "connection": { "host": "shared", "port": 4, "accessKey": "", "guestKey": "h" } }] }""")]
    public async Task Load_IsEmptyForAListWithNoServerToGoOnWith(string content) => Assert.Null((await Read(content)).Loaded);
}
