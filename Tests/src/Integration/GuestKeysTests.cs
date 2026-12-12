namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class GuestKeysTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly TestTime time = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

    private readonly Guid workspace = Guid.NewGuid();

    public void Dispose() => temp.Dispose();

    private async Task<GuestKeys> Opened()
    {
        GuestKeys keys = new(time);
        await keys.Open(temp.Path, CancellationToken.None);
        return keys;
    }

    [Fact]
    public async Task Create_ReturnsTheSecretOnceAndKeepsOnlyAHashOfIt()
    {
        GuestKeys keys = await Opened();

        (GuestKeyInfo info, string secret) = await keys.Create(workspace, " Ada ", "guest@example.com", null, null, CancellationToken.None);

        Assert.Equal(("Ada", workspace, 0, false), (info.Label, info.WorkspaceId, info.Uses, info.IsRevoked));
        Assert.Equal(info.Id, Assert.Single(keys.List(workspace)).Id);
        Assert.StartsWith("ar1.", secret);
        Assert.DoesNotContain(secret.Split('.')[2], await File.ReadAllTextAsync(temp.Combine("guestkeys.json")));
        Assert.Equal(new GuestGrant(info.Id, workspace, "Ada", "guest@example.com"), keys.Find(secret));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_RefusesAnEmptyLabelAnExpiredExpiryAndALimitBelowOne(string label)
    {
        GuestKeys keys = await Opened();

        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, label, "guest@example.com", null, null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, new string('x', 81), "guest@example.com", null, null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, "a", "guest@example.com", time.GetUtcNow(), null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, "a", "guest@example.com", null, 0, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("ar1.zzz.abc")]
    [InlineData("ar1.00000000000000000000000000000000.abc")]
    public async Task Find_RejectsWhatIsNotAKey(string secret) => Assert.Null((await Opened()).Find(secret));

    [Fact]
    public async Task Find_RejectsAWrongSecretForARealKeyAndOtherWorkspacesKeysStayApart()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, null, CancellationToken.None);
        await keys.Create(Guid.NewGuid(), "Bob", "guest@example.com", null, null, CancellationToken.None);

        Assert.Null(keys.Find($"ar1.{info.Id:N}.wrong"));
        Assert.NotNull(keys.Find(secret));
        Assert.Single(keys.List(workspace));
    }

    [Fact]
    public async Task AKeyStopsWorkingWhenItExpires()
    {
        GuestKeys keys = await Opened();
        (_, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", time.GetUtcNow().AddHours(1), null, CancellationToken.None);

        Assert.NotNull(keys.Find(secret));

        time.Advance(TimeSpan.FromHours(1));

        Assert.Null(keys.Find(secret));
    }

    [Fact]
    public async Task AKeyWithALimitAllowsThatManyConnectionsAndAuditsEachOne()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, 2, CancellationToken.None);
        GuestGrant grant = keys.Find(secret)!;

        using IDisposable? first = keys.Admit(grant, () => { });
        time.Advance(TimeSpan.FromMinutes(5));
        using IDisposable? second = keys.Admit(grant, () => { });

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(keys.Admit(grant, () => { }));
        Assert.Null(keys.Find(secret));
        GuestKeyInfo listed = Assert.Single(keys.List(workspace));
        Assert.Equal((2, 2, time.GetUtcNow()), (listed.Uses, listed.Connections, listed.LastUsedAt));
        Assert.Equal(info.Id, listed.Id);
    }

    [Fact]
    public async Task EndingAConnectionTakesItOutOfTheLiveCount()
    {
        GuestKeys keys = await Opened();
        (_, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, null, CancellationToken.None);
        IDisposable connection = keys.Admit(keys.Find(secret)!, () => { })!;

        Assert.Equal(1, keys.List(workspace)[0].Connections);

        connection.Dispose();

        Assert.Equal((0, 1), (keys.List(workspace)[0].Connections, keys.List(workspace)[0].Uses));
    }

    [Fact]
    public async Task Revoke_DropsTheLiveConnectionsAndTheKeyNoLongerWorks()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, null, CancellationToken.None);
        int dropped = 0;
        keys.Admit(keys.Find(secret)!, () => dropped++);
        keys.Admit(keys.Find(secret)!, () => dropped++);

        Assert.False(await keys.Revoke(Guid.NewGuid(), info.Id, CancellationToken.None));
        Assert.True(await keys.Revoke(workspace, info.Id, CancellationToken.None));

        Assert.Equal(2, dropped);
        Assert.Null(keys.Find(secret));
        Assert.Null(keys.Admit(new GuestGrant(info.Id, workspace, "Ada", "guest@example.com"), () => { }));
        Assert.True(keys.List(workspace)[0].IsRevoked);
        Assert.Equal(0, keys.List(workspace)[0].Connections);
    }

    [Fact]
    public async Task Forget_RevokesEveryKeyOfAWorkspaceAndLeavesTheOthers()
    {
        GuestKeys keys = await Opened();
        Guid other = Guid.NewGuid();
        (_, string mine) = await keys.Create(workspace, "Ada", "guest@example.com", null, null, CancellationToken.None);
        (_, string theirs) = await keys.Create(other, "Bob", "guest@example.com", null, null, CancellationToken.None);
        int dropped = 0;
        keys.Admit(keys.Find(mine)!, () => dropped++);

        await keys.Forget(workspace, CancellationToken.None);

        Assert.Equal(1, dropped);
        Assert.Null(keys.Find(mine));
        Assert.NotNull(keys.Find(theirs));
    }

    [Fact]
    public async Task TheKeysSurviveARestartWithTheirUseAndRevocation()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, 5, CancellationToken.None);
        (GuestKeyInfo revoked, string gone) = await keys.Create(workspace, "Bob", "guest@example.com", null, null, CancellationToken.None);
        keys.Admit(keys.Find(secret)!, () => { });
        await keys.Revoke(workspace, revoked.Id, CancellationToken.None);
        for (int attempt = 0; attempt < 100 && !(await File.ReadAllTextAsync(temp.Combine("guestkeys.json"))).Contains("\"uses\": 1"); attempt++)
        {
            await Task.Delay(20);
        }

        GuestKeys reopened = await Opened();

        Assert.NotNull(reopened.Find(secret));
        Assert.Null(reopened.Find(gone));
        GuestKeyInfo restored = reopened.List(workspace).Single(key => key.Id == info.Id);
        Assert.Equal((1, 5, 0), (restored.Uses, restored.MaxUses, restored.Connections));
    }

    private sealed class TestTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public void Advance(TimeSpan by) => now += by;

        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task SetMerge_GivesAKeyMergeAccessAndKeepsItAcrossARestart()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, _) = await keys.Create(workspace, "Ada", "guest@example.com", null, null, CancellationToken.None);
        Assert.False(keys.CanMerge(info.Id));

        Assert.True(await keys.SetMerge(workspace, info.Id, true, CancellationToken.None));
        Assert.False(await keys.SetMerge(Guid.NewGuid(), info.Id, true, CancellationToken.None));

        GuestKeys reopened = await Opened();
        Assert.True(reopened.CanMerge(info.Id));
        Assert.True(Assert.Single(reopened.List(workspace)).CanMerge);
    }

    [Theory]
    [InlineData("Ada", "")]
    [InlineData("Ada", "ada")]
    [InlineData("Ada", "ada @example.com")]
    [InlineData("Ada <a>", "ada@example.com")]
    public async Task Create_RefusesANameOrEmailThatGitCannotRecord(string name, string email)
    {
        GuestKeys keys = await Opened();

        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, name, email, null, null, CancellationToken.None));
    }
}
