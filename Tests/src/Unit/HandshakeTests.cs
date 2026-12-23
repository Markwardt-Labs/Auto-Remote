namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class HandshakeTests
{
    private static async Task<(HandshakeOutcome outcome, string reply)> Run(string sent, string key)
    {
        using DuplexStream stream = new(Encoding.UTF8.GetBytes(sent));
        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3")).Perform(stream, key, CancellationToken.None);
        return (outcome, Encoding.UTF8.GetString(stream.Written.ToArray()));
    }

    [Fact]
    public async Task Perform_AcceptsCorrectKey()
    {
        (HandshakeOutcome outcome, string reply) = await Run("{\"accessKey\":\"secret\"}\r\n", "secret");

        Assert.Equal(HandshakeOutcome.Accepted, outcome);
        Assert.Equal("{\"accepted\":true,\"version\":\"1.2.3\"}\n", reply);
    }

    [Theory]
    [InlineData("{\"accessKey\":\"wrong\"}\n", true)]
    [InlineData("{\"accessKey\":\"secre\"}\n", true)]
    [InlineData("{\"accessKey\":\"secret\"}", false)]
    [InlineData("secret\n", false)]
    [InlineData("{}\n", false)]
    [InlineData("\n", false)]
    public async Task Perform_DeniesIncorrectOrIncompleteKeyAndSaysWhy(string sent, bool wrongKey)
    {
        (HandshakeOutcome outcome, string reply) = await Run(sent, "secret");

        Assert.Equal(wrongKey ? HandshakeOutcome.WrongKey : HandshakeOutcome.Invalid, outcome);
        Assert.Equal("{\"accepted\":false}\n", reply);
    }

    [Fact]
    public async Task Perform_DeniesOverlongLine()
    {
        (HandshakeOutcome outcome, _) = await Run("{\"accessKey\":\"" + new string('a', 5000) + "\"}\n", "secret");

        Assert.Equal(HandshakeOutcome.Invalid, outcome);
    }

    private async Task<(HandshakeOutcome outcome, string reply, GuestGrant? granted)> RunGuest(string sent, bool workspaceExists = true)
    {
        Guid workspaceId = Guid.NewGuid();
        GuestGrant grant = new(Guid.NewGuid(), workspaceId, "Ada", "ada@example.com");
        Mock<IGuestKeys> guests = new();
        guests.Setup(x => x.Find("ar1.good")).Returns(grant);
        Mock<IWorkspaceManager> workspaces = new();
        workspaces.Setup(x => x.Get(workspaceId, It.IsAny<CancellationToken>())).Returns(workspaceExists ? Task.FromResult(new WorkspaceInfo { Id = workspaceId, Folder = "/work/app", LinkName = "app" }) : Task.FromException<WorkspaceInfo>(new RequestException("gone")));
        using DuplexStream stream = new(Encoding.UTF8.GetBytes(sent));
        GuestGrant? granted = null;
        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"), guests.Object, workspaces.Object).Perform(stream, "secret", CancellationToken.None, found => granted = found);
        return (outcome, Encoding.UTF8.GetString(stream.Written.ToArray()), granted);
    }

    [Fact]
    public async Task Perform_AcceptsAGuestKeyAndTellsTheGuestWhichWorkspaceItOpens()
    {
        (HandshakeOutcome outcome, string reply, GuestGrant? granted) = await RunGuest("{\"accessKey\":\"\",\"guestKey\":\"ar1.good\"}\n");

        Assert.Equal(HandshakeOutcome.Guest, outcome);
        Assert.NotNull(granted);
        Assert.Contains("\"accepted\":true", reply);
        Assert.Contains("\"version\":\"1.2.3\"", reply);
        Assert.Contains($"\"workspaceId\":\"{granted!.WorkspaceId}\",\"workspaceName\":\"app\",\"label\":\"Ada\"", reply);
    }

    [Theory]
    [InlineData("app", true)]
    [InlineData("other", false)]
    public async Task Perform_TakesAGuestKeyAtALinkOnlyForTheWorkspaceItOpens(string link, bool accepted)
    {
        (HandshakeOutcome outcome, string reply, GuestGrant? granted) = await RunGuest($"{{\"accessKey\":\"\",\"guestKey\":\"ar1.good\",\"link\":\"{link}\"}}\n");

        Assert.Equal(accepted ? HandshakeOutcome.Guest : HandshakeOutcome.WrongKey, outcome);
        Assert.Equal(accepted, granted is not null);
        Assert.Equal(accepted, reply != "{\"accepted\":false}\n");
    }

    [Theory]
    [InlineData("{\"accessKey\":\"\",\"guestKey\":\"ar1.bad\"}\n")]
    [InlineData("{\"accessKey\":\"secret\",\"guestKey\":\"ar1.bad\"}\n")]
    public async Task Perform_DeniesAnUnknownGuestKeyEvenWithTheOwnersKey(string sent)
    {
        (HandshakeOutcome outcome, string reply, GuestGrant? granted) = await RunGuest(sent);

        Assert.Equal(HandshakeOutcome.WrongKey, outcome);
        Assert.Null(granted);
        Assert.Equal("{\"accepted\":false}\n", reply);
    }

    [Fact]
    public async Task Perform_DeniesAGuestKeyWhoseWorkspaceIsGone()
    {
        (HandshakeOutcome outcome, string reply, _) = await RunGuest("{\"accessKey\":\"\",\"guestKey\":\"ar1.good\"}\n", false);

        Assert.Equal(HandshakeOutcome.WrongKey, outcome);
        Assert.Equal("{\"accepted\":false}\n", reply);
    }

    [Fact]
    public async Task Perform_DeniesAGuestKeyOnAServerWithoutGuestKeys()
    {
        (HandshakeOutcome outcome, _) = await Run("{\"accessKey\":\"\",\"guestKey\":\"ar1.good\"}\n", "secret");

        Assert.Equal(HandshakeOutcome.WrongKey, outcome);
    }

    [Fact]
    public async Task Perform_RefusesAGuestKeyForAManagedWorkspaceAndSaysWhatToDo()
    {
        Guid workspaceId = Guid.NewGuid();
        Mock<IGuestKeys> guests = new();
        guests.Setup(x => x.Find("ar1.good")).Returns(new GuestGrant(Guid.NewGuid(), workspaceId, "Ada", "ada@example.com"));
        Mock<IWorkspaceManager> workspaces = new();
        workspaces.Setup(x => x.Get(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = workspaceId, Folder = "/work/app", Tracking = TrackingMode.Managed });
        using DuplexStream stream = new(Encoding.UTF8.GetBytes("{\"accessKey\":\"\",\"guestKey\":\"ar1.good\"}\n"));
        GuestGrant? granted = null;

        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(), guests.Object, workspaces.Object).Perform(stream, "secret", CancellationToken.None, found => granted = found);

        Assert.Equal(HandshakeOutcome.Refused, outcome);
        Assert.Null(granted);
        Assert.Contains("takes accounts now instead of guest keys", Encoding.UTF8.GetString(stream.Written.ToArray()));
    }

    private readonly Guid managedId = Guid.NewGuid();

    private readonly Mock<IAccounts> accounts = new();

    private readonly Mock<IChangeBoard> board = new();

    private readonly Mock<IKeyThrottle> throttle = new();

    private readonly IPAddress address = IPAddress.Parse("192.0.2.1");

    private TrackingMode tracking = TrackingMode.Managed;

    private Account Ada => new(Guid.Parse("11111111-1111-1111-1111-111111111111"), managedId, "Ada", "ada@example.com", GuestLevel.Manager, false, false, true);

    private void Allow(AnonymousAccess anonymous = AnonymousAccess.Disallowed, bool signUp = false) => accounts.Setup(x => x.Settings(managedId)).Returns(new AccountSettings { Anonymous = anonymous, SignUp = signUp });

    private async Task<(HandshakeOutcome outcome, HandshakeResponse? reply, GuestGrant? granted)> RunLink(string fields, string link = "app")
    {
        Mock<IWorkspaceManager> workspaces = new();
        workspaces.Setup(x => x.FindLink("app", It.IsAny<CancellationToken>())).ReturnsAsync(managedId);
        workspaces.Setup(x => x.Get(managedId, It.IsAny<CancellationToken>())).ReturnsAsync(() => new WorkspaceInfo { Id = managedId, Folder = "/work/app", Tracking = tracking });
        throttle.Setup(x => x.Try(It.IsAny<IPAddress>(), It.IsAny<Func<bool>>())).Returns((IPAddress _, Func<bool> matches) => matches());
        using DuplexStream stream = new(Encoding.UTF8.GetBytes($"{{\"accessKey\":\"\",\"link\":\"{link}\"{fields}}}\n"));
        GuestGrant? granted = null;

        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"), Mock.Of<IGuestKeys>(), workspaces.Object, throttle.Object, board.Object, accounts.Object).Perform(stream, "secret", CancellationToken.None, found => granted = found, address);

        string sent = Encoding.UTF8.GetString(stream.Written.ToArray());
        return (outcome, sent.Length == 0 ? null : JsonSerializer.Deserialize<HandshakeResponse>(sent, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }), granted);
    }

    [Theory]
    [InlineData("app", AnonymousAccess.View, true, true)]
    [InlineData("app", AnonymousAccess.Disallowed, false, false)]
    [InlineData("missing", AnonymousAccess.Create, true, false)]
    public async Task Perform_SaysWhatALinkOffersWithoutLettingAnyoneIn(string link, AnonymousAccess anonymous, bool signUp, bool offered)
    {
        Allow(anonymous, signUp);
        (HandshakeOutcome outcome, HandshakeResponse? reply, GuestGrant? granted) = await RunLink(string.Empty, link);

        Assert.Equal(HandshakeOutcome.Asked, outcome);
        Assert.Null(granted);
        Assert.False(reply!.Accepted);
        Assert.Equal(offered ? anonymous : AnonymousAccess.Disallowed, reply.Entry!.Anonymous);
        Assert.Equal(offered && signUp, reply.Entry.SignUp);
        Assert.False(reply.Entry.IsInviteSpent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Perform_SaysWhetherAnInviteStillWorks(bool works)
    {
        Allow();
        accounts.Setup(x => x.IsInvited(managedId, "secret-invite")).Returns(works);

        (_, HandshakeResponse? reply, _) = await RunLink(",\"invite\":\"secret-invite\"");

        Assert.Equal(works, reply!.Entry!.SignUp);
        Assert.Equal(!works, reply.Entry.IsInviteSpent);
    }

    [Theory]
    [InlineData(AnonymousAccess.View, TrackingMode.Managed, true)]
    [InlineData(AnonymousAccess.Disallowed, TrackingMode.Managed, false)]
    [InlineData(AnonymousAccess.Create, TrackingMode.Full, false)]
    public async Task Perform_TakesSomeoneWithoutAnAccountOnlyWhereAllowed(AnonymousAccess anonymous, TrackingMode mode, bool accepted)
    {
        tracking = mode;
        Allow(anonymous);
        board.Setup(x => x.Welcome(managedId, "0123456789abcdef", It.IsAny<IPAddress?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GuestGrant(Guid.Empty, managedId, "Anonymous", string.Empty, "hash") { CanWrite = false });
        board.Setup(x => x.Look("hash")).Returns(7);

        (HandshakeOutcome outcome, HandshakeResponse? reply, GuestGrant? granted) = await RunLink(",\"visitor\":\"0123456789abcdef\"");

        Assert.Equal(accepted ? HandshakeOutcome.Anonymous : HandshakeOutcome.Refused, outcome);
        Assert.Equal(accepted, reply!.Accepted);

        if (accepted)
        {
            Assert.Equal(address, granted!.Address);
            Assert.True(reply.Guest!.IsAnonymous);
            Assert.False(reply.Guest.CanWrite);
            Assert.Equal(7, reply.Guest.Look);
            Assert.Equal(GuestLevel.Reporter, reply.Guest.Level);
        }
        else
        {
            Assert.Null(granted);
            Assert.Equal("This workspace needs an account.", reply.Reason);
        }
    }

    [Fact]
    public async Task Perform_SignsInWithAPasswordAndGivesTheSessionToKeep()
    {
        Allow();
        accounts.Setup(x => x.SignIn(managedId, "ada@example.com", "password1", It.IsAny<CancellationToken>())).ReturnsAsync("at1.new");
        accounts.Setup(x => x.Resume(managedId, "at1.new")).Returns((Ada, "session"));
        throttle.Setup(x => x.Reserve(address)).Returns(true);

        (HandshakeOutcome outcome, HandshakeResponse? reply, GuestGrant? granted) = await RunLink(",\"email\":\"ada@example.com\",\"password\":\"password1\"");

        Assert.Equal(HandshakeOutcome.Member, outcome);
        Assert.Equal("at1.new", reply!.Token);
        Assert.Equal(Ada.Id, granted!.KeyId);
        Assert.Equal("session", granted.Session);
        Assert.True(granted.IsAccount);
        Assert.Equal(GuestLevel.Manager, reply.Guest!.Level);
        Assert.Equal(Ada.Id, reply.Guest.AccountId);
        Assert.True(reply.Guest.IsVerified);
        throttle.Verify(x => x.Forgive(address));
    }

    [Fact]
    public async Task Perform_ResumesASessionWithoutGivingAnother()
    {
        Allow();
        accounts.Setup(x => x.Resume(managedId, "at1.kept")).Returns((Ada, "session"));

        (HandshakeOutcome outcome, HandshakeResponse? reply, _) = await RunLink(",\"token\":\"at1.kept\"");

        Assert.Equal(HandshakeOutcome.Member, outcome);
        Assert.Null(reply!.Token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Perform_DeniesASessionThatEndedOrAnAccountThatWasDeactivated(bool deactivated)
    {
        Allow();

        if (deactivated)
        {
            accounts.Setup(x => x.Resume(managedId, "at1.kept")).Returns((Ada with { IsDeactivated = true }, "session"));
        }

        (HandshakeOutcome outcome, _, GuestGrant? granted) = await RunLink(",\"token\":\"at1.kept\"");

        Assert.Equal(HandshakeOutcome.WrongKey, outcome);
        Assert.Null(granted);
    }

    [Theory]
    [InlineData(",\"email\":\"ada@example.com\",\"password\":\"bad\"", "Wrong email or password.")]
    [InlineData(",\"reset\":\"rt1.old\",\"password\":\"password1\"", "This password link no longer works.")]
    public async Task Perform_SaysWhyASignInWasRefusedAndKeepsItCounted(string fields, string reason)
    {
        Allow();
        throttle.Setup(x => x.Reserve(address)).Returns(true);

        (HandshakeOutcome outcome, HandshakeResponse? reply, _) = await RunLink(fields);

        Assert.Equal(HandshakeOutcome.Refused, outcome);
        Assert.Equal(reason, reply!.Reason);
        throttle.Verify(x => x.Forgive(It.IsAny<IPAddress>()), Times.Never);
    }

    [Theory]
    [InlineData("", "An account needs an invite link here.")]
    [InlineData(",\"invite\":\"old\"", "This invite link no longer works.")]
    public async Task Perform_MakesNoAccountOutsideAManagedWorkspace(string invite, string reason)
    {
        tracking = TrackingMode.Full;
        throttle.Setup(x => x.Reserve(address)).Returns(true);

        (HandshakeOutcome outcome, HandshakeResponse? reply, _) = await RunLink($",\"name\":\"Ada\",\"email\":\"ada@example.com\",\"password\":\"password1\"{invite}");

        Assert.Equal(HandshakeOutcome.Refused, outcome);
        Assert.Equal(reason, reply!.Reason);
        accounts.Verify(x => x.Join(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IPAddress?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Perform_TriesNoPasswordForAnAddressThatGuessedTooOften()
    {
        Allow();

        (HandshakeOutcome outcome, HandshakeResponse? reply, _) = await RunLink(",\"email\":\"ada@example.com\",\"password\":\"password1\"");

        Assert.Equal(HandshakeOutcome.Throttled, outcome);
        Assert.Null(reply);
        accounts.Verify(x => x.SignIn(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(AnonymousAccess.Disallowed, false)]
    [InlineData(AnonymousAccess.View, true)]
    public async Task Perform_GivesAWaitingAccountNoMoreThanSomeoneWithoutOne(AnonymousAccess anonymous, bool entered)
    {
        Allow(anonymous);
        Account waiting = Ada with { IsPending = true, IsVerified = false, Level = GuestLevel.Reporter };
        accounts.Setup(x => x.Resume(managedId, "at1.kept")).Returns((waiting, "session"));
        board.Setup(x => x.Welcome(managedId, "0123456789abcdef", It.IsAny<IPAddress?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GuestGrant(Guid.Empty, managedId, "Anonymous", string.Empty, "hash"));

        (HandshakeOutcome outcome, HandshakeResponse? reply, GuestGrant? granted) = await RunLink(",\"token\":\"at1.kept\",\"visitor\":\"0123456789abcdef\"");

        Assert.Equal(entered ? HandshakeOutcome.Anonymous : HandshakeOutcome.Pending, outcome);
        Assert.Equal(entered, reply!.Accepted);
        Assert.True(reply.IsPending);

        if (entered)
        {
            Assert.False(granted!.IsAccount);
            Assert.Equal("session", granted.Session);
            Assert.Equal(waiting.Id, granted.KeyId);
            Assert.True(reply.Guest!.IsPending);
            Assert.Null(reply.Guest.AccountId);
        }
    }
}
