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

        (GuestKeyInfo info, string secret) = await keys.Create(workspace, " Ada ", "guest@example.com", null, CancellationToken.None);

        Assert.Equal(("Ada", workspace, 0, false), (info.Label, info.WorkspaceId, info.Uses, info.IsRevoked));
        Assert.Equal(info.Id, Assert.Single(keys.List(workspace)).Id);
        Assert.StartsWith("ar1.", secret);
        Assert.DoesNotContain(secret.Split('.')[2], await File.ReadAllTextAsync(temp.Combine("guestkeys.json")));
        Assert.Equal(new GuestGrant(info.Id, workspace, "Ada", "guest@example.com"), keys.Find(secret));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_RefusesABadLabelAndAnExpiryThatHasPassed(string label)
    {
        GuestKeys keys = await Opened();

        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, label, "guest@example.com", null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, new string('x', 81), "guest@example.com", null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, "a", "guest@example.com", time.GetUtcNow(), CancellationToken.None));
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
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);
        await keys.Create(Guid.NewGuid(), "Bob", "guest@example.com", null, CancellationToken.None);

        Assert.Null(keys.Find($"ar1.{info.Id:N}.wrong"));
        Assert.NotNull(keys.Find(secret));
        Assert.Single(keys.List(workspace));
    }

    [Fact]
    public async Task ALevelIsKeptAcrossRestartsAndARevokedKeyIsAReporterWithNoSay()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, _) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);

        Assert.Equal((GuestLevel.Developer, false, false), (info.Level, info.CanMerge, info.CanInvite));
        Assert.True(await keys.SetLevel(workspace, info.Id, GuestLevel.Admin, CancellationToken.None));
        Assert.True(await keys.SetInvite(workspace, info.Id, true, CancellationToken.None));
        Assert.False(await keys.SetLevel(Guid.NewGuid(), info.Id, GuestLevel.Reporter, CancellationToken.None));

        GuestKeyInfo kept = (await Opened()).Get(info.Id)!;
        Assert.Equal((GuestLevel.Admin, true, true), (kept.Level, kept.CanMerge, kept.CanInvite));

        await keys.Revoke(workspace, info.Id, CancellationToken.None);
        Assert.Null(keys.Get(info.Id));
        Assert.Equal(GuestLevel.Reporter, keys.Level(info.Id));
        Assert.Equal(GuestLevel.Reporter, keys.Level(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(GuestLevel.Reporter)]
    [InlineData(GuestLevel.Admin)]
    public async Task MergeAccessIsNotSwitchedOnALevelOfTheTracker(GuestLevel level)
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, _) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None, level);

        await Assert.ThrowsAsync<RequestException>(() => keys.SetMerge(workspace, info.Id, false, CancellationToken.None));
        Assert.Equal(level, keys.Level(info.Id));
    }

    [Fact]
    public async Task RevokingAKeyCanTakeTheKeysItMadeWithIt()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo lead, _) = await keys.Create(workspace, "Lead", "lead@example.com", null, CancellationToken.None, GuestLevel.Publisher);
        (GuestKeyInfo made, _) = await keys.Create(workspace, "Made", "made@example.com", null, CancellationToken.None, GuestLevel.Developer, lead.Id);
        (GuestKeyInfo further, _) = await keys.Create(workspace, "Further", "further@example.com", null, CancellationToken.None, GuestLevel.Reporter, made.Id);
        (GuestKeyInfo apart, _) = await keys.Create(workspace, "Apart", "apart@example.com", null, CancellationToken.None);

        await keys.Revoke(workspace, lead.Id, CancellationToken.None, true);

        Assert.Equal([apart.Id], keys.List(workspace).Where(key => !key.IsRevoked).Select(key => key.Id));
        Assert.Equal(made.Id, keys.List(workspace).Single(key => key.Id == further.Id).CreatedBy);
    }

    [Fact]
    public async Task AKeyStopsWorkingWhenItExpires()
    {
        GuestKeys keys = await Opened();
        (_, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", time.GetUtcNow().AddHours(1), CancellationToken.None);

        Assert.NotNull(keys.Find(secret));

        time.Advance(TimeSpan.FromHours(1));

        Assert.Null(keys.Find(secret));
    }

    [Fact]
    public async Task AKeyAllowsAnyNumberOfConnectionsAndAuditsEachOne()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);
        GuestGrant grant = keys.Find(secret)!;

        using IDisposable? first = keys.Admit(grant, () => { });
        time.Advance(TimeSpan.FromMinutes(5));
        using IDisposable? second = keys.Admit(grant, () => { });

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(keys.Find(secret));
        GuestKeyInfo listed = Assert.Single(keys.List(workspace));
        Assert.Equal((2, 2, time.GetUtcNow()), (listed.Uses, listed.Connections, listed.LastUsedAt));
        Assert.Equal(info.Id, listed.Id);
    }

    [Fact]
    public async Task EndingAConnectionTakesItOutOfTheLiveCount()
    {
        GuestKeys keys = await Opened();
        (_, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);
        IDisposable connection = keys.Admit(keys.Find(secret)!, () => { })!;

        Assert.Equal(1, keys.List(workspace)[0].Connections);

        connection.Dispose();

        Assert.Equal((0, 1), (keys.List(workspace)[0].Connections, keys.List(workspace)[0].Uses));
    }

    [Fact]
    public async Task Revoke_DropsTheLiveConnectionsAndTheKeyNoLongerWorks()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);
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
        (_, string mine) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);
        (_, string theirs) = await keys.Create(other, "Bob", "guest@example.com", null, CancellationToken.None);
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
        (GuestKeyInfo info, string secret) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);
        (GuestKeyInfo revoked, string gone) = await keys.Create(workspace, "Bob", "guest@example.com", null, CancellationToken.None);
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
        Assert.Equal((1, 0), (restored.Uses, restored.Connections));
    }
    [Fact]
    public async Task SetMerge_GivesAKeyMergeAccessAndKeepsItAcrossARestart()
    {
        GuestKeys keys = await Opened();
        (GuestKeyInfo info, _) = await keys.Create(workspace, "Ada", "guest@example.com", null, CancellationToken.None);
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

        await Assert.ThrowsAsync<RequestException>(() => keys.Create(workspace, name, email, null, CancellationToken.None));
    }
}
