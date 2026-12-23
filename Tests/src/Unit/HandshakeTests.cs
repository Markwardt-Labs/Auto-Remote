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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Perform_LetsThePublicInOnlyWhereTheBoardWelcomesIt(bool open)
    {
        Guid workspaceId = Guid.NewGuid();
        Mock<IChangeBoard> board = new();
        board.Setup(x => x.Welcome(workspaceId, "Sam", "0123456789abcdef", It.IsAny<CancellationToken>()))
            .Returns(open ? Task.FromResult(new GuestGrant(Guid.Empty, workspaceId, "Sam", string.Empty, "hash")) : Task.FromException<GuestGrant>(new RequestException("This workspace is not open to the public.")));
        Mock<IWorkspaceManager> workspaces = new();
        workspaces.Setup(x => x.FindLink("app", It.IsAny<CancellationToken>())).ReturnsAsync(workspaceId);
        workspaces.Setup(x => x.Get(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = workspaceId, Folder = "/work/app" });
        using DuplexStream stream = new(Encoding.UTF8.GetBytes("{\"accessKey\":\"\",\"link\":\"app\",\"name\":\"Sam\",\"visitor\":\"0123456789abcdef\"}\n"));
        GuestGrant? granted = null;

        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"), Mock.Of<IGuestKeys>(), workspaces.Object, board: board.Object).Perform(stream, "secret", CancellationToken.None, found => granted = found);

        string reply = Encoding.UTF8.GetString(stream.Written.ToArray());
        Assert.Equal(open ? HandshakeOutcome.Public : HandshakeOutcome.NotPublic, outcome);
        Assert.Equal(open, granted is not null);
        Assert.Contains(open ? "\"isPublic\":true" : "This workspace is not open to the public.", reply);
    }

    [Theory]
    [InlineData("app", true, "{\"accepted\":false,\"isPublic\":true}\n")]
    [InlineData("app", false, "{\"accepted\":false}\n")]
    [InlineData("missing", true, "{\"accepted\":false}\n")]
    public async Task Perform_TellsWhetherALinkIsOpenToThePublicWithoutLettingAnyoneIn(string link, bool open, string expected)
    {
        Guid workspaceId = Guid.NewGuid();
        Mock<IChangeBoard> board = new();
        board.Setup(x => x.IsPublic(workspaceId)).Returns(open);
        Mock<IWorkspaceManager> workspaces = new();
        workspaces.Setup(x => x.FindLink("app", It.IsAny<CancellationToken>())).ReturnsAsync(workspaceId);
        using DuplexStream stream = new(Encoding.UTF8.GetBytes($"{{\"accessKey\":\"\",\"link\":\"{link}\"}}\n"));
        GuestGrant? granted = null;

        HandshakeOutcome outcome = await new Handshake(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"), Mock.Of<IGuestKeys>(), workspaces.Object, board: board.Object).Perform(stream, "secret", CancellationToken.None, found => granted = found);

        Assert.Equal(HandshakeOutcome.Asked, outcome);
        Assert.Null(granted);
        Assert.Equal(expected, Encoding.UTF8.GetString(stream.Written.ToArray()));
    }
}
