namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ConfigLoaderTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");

    public void Dispose() => File.Delete(path);

    [Fact]
    public async Task Load_ReadsPortAndKey()
    {
        await File.WriteAllTextAsync(path, """{ "port": 8123, "key": "abc" }""");

        ServerConfig config = await new ConfigLoader().Load(path, CancellationToken.None);

        Assert.Equal(8123, config.Port);
        Assert.Equal("abc", config.Key);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("remote.example.com", "remote.example.com:8123")]
    [InlineData("remote.example.com:443", "remote.example.com:443")]
    [InlineData(" https://remote.example.com/ ", "remote.example.com:443")]
    [InlineData("https://remote.example.com:9000", "remote.example.com:9000")]
    [InlineData("[2001:db8::1]:9000", "[2001:db8::1]:9000")]
    public async Task Load_ReadsThePublicAddressAsAHostAndPort(string written, string? expected)
    {
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { port = 8123, key = "abc", publicAddress = written }));

        ServerConfig config = await new ConfigLoader().Load(path, CancellationToken.None);

        Assert.Equal(expected, config.PublicAddress);
    }

    [Theory]
    [InlineData("remote.example.com/path")]
    [InlineData("user@remote.example.com")]
    [InlineData("remote.example.com:0")]
    [InlineData("two words")]
    [InlineData("http://remote.example.com")]
    public async Task Load_RejectsAPublicAddressThatIsNotAHost(string written)
    {
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { key = "abc", publicAddress = written }));

        await Assert.ThrowsAsync<InvalidDataException>(() => new ConfigLoader().Load(path, CancellationToken.None));
    }

    [Fact]
    public async Task Load_DefaultsThePort()
    {
        await File.WriteAllTextAsync(path, """{ "key": "abc" }""");

        ServerConfig config = await new ConfigLoader().Load(path, CancellationToken.None);

        Assert.Equal(52679, config.Port);
    }

    [Fact]
    public async Task Load_DefaultFolderDefaultsToHomeAndCanBeSet()
    {
        await File.WriteAllTextAsync(path, """{ "port": 8123, "key": "abc" }""");
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), (await new ConfigLoader().Load(path, CancellationToken.None)).DefaultFolder);

        string folder = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { port = 8123, key = "abc", defaultFolder = folder }));
        Assert.Equal(folder, (await new ConfigLoader().Load(path, CancellationToken.None)).DefaultFolder);
    }

    [Fact]
    public async Task Load_LocalUsersAreNotSetEmptyOrAListAsWritten()
    {
        await File.WriteAllTextAsync(path, """{ "key": "abc" }""");
        Assert.Null((await new ConfigLoader().Load(path, CancellationToken.None)).LocalUsers);

        await File.WriteAllTextAsync(path, """{ "key": "abc", "localUsers": [] }""");
        Assert.Empty((await new ConfigLoader().Load(path, CancellationToken.None)).LocalUsers!);

        await File.WriteAllTextAsync(path, """{ "key": "abc", "localUsers": ["alice", "bob"] }""");
        Assert.Equal(["alice", "bob"], (await new ConfigLoader().Load(path, CancellationToken.None)).LocalUsers);
    }

    [Theory]
    [InlineData("""{ "key": "abc", "localUsers": [""] }""")]
    [InlineData("""{ "key": "abc", "localUsers": ["alice", "  "] }""")]
    public async Task Load_RejectsAnEmptyLocalUserName(string json)
    {
        await File.WriteAllTextAsync(path, json);

        await Assert.ThrowsAsync<InvalidDataException>(() => new ConfigLoader().Load(path, CancellationToken.None));
    }

    [Fact]
    public async Task Load_RejectsMissingDefaultFolder()
    {
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { port = 8123, key = "abc", defaultFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()) }));

        await Assert.ThrowsAsync<InvalidDataException>(() => new ConfigLoader().Load(path, CancellationToken.None));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{ "port": 8123 }""")]
    [InlineData("""{ "port": 0, "key": "abc" }""")]
    [InlineData("""{ "port": 70000, "key": "abc" }""")]
    [InlineData("""{ "key": "abc", "historyDays": 0 }""")]
    [InlineData("""{ "port": 80, "key": "" }""")]
    public async Task Load_RejectsInvalidConfig(string json)
    {
        await File.WriteAllTextAsync(path, json);

        await Assert.ThrowsAsync<InvalidDataException>(() => new ConfigLoader().Load(path, CancellationToken.None));
    }

    [Fact]
    public async Task Load_ThrowsWhenFileMissing() => await Assert.ThrowsAsync<FileNotFoundException>(() => new ConfigLoader().Load(path, CancellationToken.None));
}
