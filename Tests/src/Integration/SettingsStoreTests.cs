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

    private static SavedServer Server(string name, ConnectionSettings connection) => new() { Id = Guid.NewGuid(), Name = name, Connection = connection };

    [Fact]
    public async Task Load_IsEmptyWithoutAFile()
    {
        ClientSettings settings = await new SettingsStore(temp.Combine("settings.json")).Load(CancellationToken.None);

        Assert.Empty(settings.Servers);
        Assert.Null(settings.Selected);
    }

    [Fact]
    public async Task Save_KeepsEveryServerAndTheSelectedOneAndWritesAnOrdinaryConnectionWithoutTheLocalFieldsAndKeepsALocalOneWithoutAKey()
    {
        string path = temp.Combine("settings.json");
        SettingsStore store = new(path);
        SavedServer ordinary = Server("Work", new ConnectionSettings { Host = "box", Port = 5, AccessKey = "k" });
        SavedServer local = Server("Local Server", new ConnectionSettings { Host = "127.0.0.1", Port = 6, AccessKey = string.Empty, Local = true });

        await store.Save(new ClientSettings { Servers = [ordinary] }, CancellationToken.None);
        string written = await File.ReadAllTextAsync(path);
        await store.Save(new ClientSettings { Servers = [ordinary, local], Selected = local.Id }, CancellationToken.None);
        ClientSettings loaded = await new SettingsStore(path).Load(CancellationToken.None);

        Assert.DoesNotContain("local", written);
        Assert.DoesNotContain("fingerprint", written);
        Assert.Equal([ordinary, local], loaded.Servers);
        Assert.Equal(local.Id, loaded.Selected);
        Assert.DoesNotContain("fingerprint", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Load_ReadsAFileOfASingleServerAsAListOfThatServerAndKeepsItsIdentifierAcrossLoads()
    {
        string path = temp.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "host": "box", "port": 5, "accessKey": "k" }""");
        SettingsStore store = new(path);

        ClientSettings first = await store.Load(CancellationToken.None);
        ClientSettings second = await store.Load(CancellationToken.None);

        SavedServer server = Assert.Single(first.Servers);
        Assert.Equal(("box", new ConnectionSettings { Host = "box", Port = 5, AccessKey = "k" }), (server.Name, server.Connection));
        Assert.Equal(server.Id, first.Selected);
        Assert.Equal(first.Servers[0].Id, second.Servers[0].Id);
    }

    [Fact]
    public async Task Load_NamesALegacyLocalServerAndIgnoresAnUnreadableFile()
    {
        string path = temp.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "host": "127.0.0.1", "port": 5, "accessKey": "", "local": true }""");

        Assert.Equal("Local Server", Assert.Single((await new SettingsStore(path).Load(CancellationToken.None)).Servers).Name);

        await File.WriteAllTextAsync(path, "not json");

        Assert.Empty((await new SettingsStore(path).Load(CancellationToken.None)).Servers);
    }
}
