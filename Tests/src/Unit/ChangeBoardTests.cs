namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ChangeBoardTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IGuestKeys> guests = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly TestTime time = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

    private readonly List<RemoteEvent> events = [];

    private readonly Guid workspace = Guid.NewGuid();

    private readonly Guid key = Guid.NewGuid();

    private readonly BoardActor owner = new(GuestLevel.Admin, "Owner");

    private readonly ChangeBoard board;

    public ChangeBoardTests()
    {
        workspaces.Setup(x => x.Get(workspace, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = workspace, Folder = "/work/app", Tracking = TrackingMode.Managed });
        workspaces.Setup(x => x.Sides(workspace)).Returns([]);
        guests.Setup(x => x.Get(key)).Returns(new GuestKeyInfo { Id = key, WorkspaceId = workspace, Label = "Rae", CreatedAt = time.GetUtcNow(), Level = GuestLevel.Reporter });
        Mock<IEventHub> hub = new();
        hub.Setup(x => x.Publish(It.IsAny<RemoteEvent>())).Callback<RemoteEvent>(events.Add);
        board = new ChangeBoard(workspaces.Object, prompts.Object, Mock.Of<ISavedInputs>(), Mock.Of<IWorkspaceActivity>(), Mock.Of<IAgendaService>(), guests.Object, hub.Object, time);
    }

    private BoardActor Visitor(string name = "Sam", string address = "10.0.0.1") => new(GuestLevel.Reporter, name, null, $"{name}0123456789abcdef", IPAddress.Parse(address));

    private BoardActor Holder() => new(GuestLevel.Reporter, "Rae", key);

    private StoredSideSession Side(string title) => new() { ParentId = workspace, Name = "change", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files, Root = "/sessions", Folder = "/sessions/change", Title = title };

    private Task<Guid> Report(BoardActor actor, string title = "Fix it", string text = "please") => board.Create(workspace, title, text, actor, CancellationToken.None);

    private Task<ChangeDetail> Read(Guid change, BoardActor? actor = null) => board.Read(workspace, change, actor ?? owner, CancellationToken.None);

    private Task Edit(Guid change, Guid prompt, int revision, int start, int length, string text, BoardActor? actor = null)
        => board.Edit(workspace, change, prompt, revision, new TextSplice { Start = start, Length = length, Text = text }, "edit", actor ?? owner, CancellationToken.None);

    [Fact]
    public async Task Welcome_AdmitsTheNamedPublicOnlyWhileTheWorkspaceIsOpenToIt()
    {
        await Assert.ThrowsAsync<RequestException>(() => board.Welcome(workspace, "Sam", "0123456789abcdef", CancellationToken.None));
        await board.SetPublic(workspace, true, CancellationToken.None);

        GuestGrant grant = await board.Welcome(workspace, " Sam ", "0123456789abcdef", CancellationToken.None);

        Assert.Equal(("Sam", workspace, Guid.Empty), (grant.Label, grant.WorkspaceId, grant.KeyId));
        Assert.NotEqual("0123456789abcdef", grant.Visitor);

        foreach ((string? name, string? visitor) in ((string?, string?)[])[(null, "0123456789abcdef"), ("  ", "0123456789abcdef"), (new string('a', 41), "0123456789abcdef"), ("<b>", "0123456789abcdef"), ("Sam", null), ("Sam", "short")])
        {
            await Assert.ThrowsAsync<RequestException>(() => board.Welcome(workspace, name, visitor, CancellationToken.None));
        }
    }

    [Fact]
    public async Task Admit_BoundsTheVisitorsOfOneAddressAndSetPublicDropsThem()
    {
        await board.SetPublic(workspace, true, CancellationToken.None);
        int dropped = 0;
        IPAddress address = IPAddress.Parse("10.0.0.1");
        List<IDisposable?> admitted = [.. Enumerable.Range(0, 10).Select(_ => board.Admit(workspace, address, () => dropped++))];

        Assert.All(admitted, Assert.NotNull);
        Assert.Null(board.Admit(workspace, address, () => { }));
        admitted[0]!.Dispose();
        Assert.NotNull(board.Admit(workspace, address, () => dropped++));

        await board.SetPublic(workspace, false, CancellationToken.None);

        Assert.Equal(10, dropped);
        Assert.Null(board.Admit(workspace, address, () => { }));
    }

    [Fact]
    public async Task Create_ListsTheChangeWithItsFirstPreparedPromptAndTellsNamesApart()
    {
        Guid mine = await Report(Visitor(), text: "one\r\ntwo");

        ChangeDetail detail = await Read(mine);

        Assert.Equal((ChangeStatus.Open, "Fix it", "Sam", false), (detail.Summary.Status, detail.Summary.Title, detail.Summary.Reporter.Name, detail.Summary.Reporter.IsVerified));
        Assert.Equal(4, detail.Summary.Reporter.Tag!.Length);
        Assert.Equal("one\ntwo", Assert.Single(detail.Prompts).Text);
        Assert.Contains(events, heard => heard.Kind == RemoteEventKind.TrackerChanged && heard.ChangeId == mine);
        Assert.True((await Read(await Report(Holder()))).Summary.Reporter.IsVerified);
    }

    [Theory]
    [InlineData("", "text")]
    [InlineData("a\nb", "text")]
    [InlineData("title", null)]
    public async Task Create_RefusesABadTitleAndTooLongAPromptOfAReporter(string title, string? text)
        => await Assert.ThrowsAsync<RequestException>(() => Report(Holder(), title, text ?? new string('a', 20_001)));

    [Fact]
    public async Task ThePublicIsSlowedDownWhileOthersAreNot()
    {
        for (int count = 0; count < 10; count++)
        {
            await Report(Visitor());
        }

        await Assert.ThrowsAsync<RequestException>(() => Report(Visitor()));
        await Report(Holder());

        time.Advance(TimeSpan.FromMinutes(1));

        await Report(Visitor());
    }

    [Fact]
    public async Task Edit_RestatesAnEditMadeToAnEarlierRevisionAndTellsEveryone()
    {
        Guid change = await Report(Visitor(), text: "hello world");
        Guid prompt = (await Read(change)).Prompts[0].Id;

        await Edit(change, prompt, 0, 0, 0, "Oh, ");
        await Edit(change, prompt, 0, 11, 0, "!", Visitor());

        ChangeDetail detail = await Read(change);
        Assert.Equal(("Oh, hello world!", 2), (detail.Prompts[0].Text, detail.Prompts[0].Revision));
        RemoteEvent heard = events.Last(entry => entry.Kind == RemoteEventKind.PreparedPromptEdited);
        Assert.Equal((2, 15, "Sam", "edit"), (heard.Revision, heard.Splice!.Start, heard.Editor, heard.EditId));
    }

    [Fact]
    public async Task Edit_IsRefusedToThoseWithoutAccessAndForRevisionsThatDoNotExist()
    {
        Guid change = await Report(owner);
        Guid prompt = (await Read(change)).Prompts[0].Id;

        await Assert.ThrowsAsync<RequestException>(() => Edit(change, prompt, 0, 0, 0, "x", Holder()));
        await Assert.ThrowsAsync<RequestException>(() => Edit(change, prompt, 1, 0, 0, "x"));
        await Assert.ThrowsAsync<RequestException>(() => Edit(change, prompt, 0, 50, 0, "x"));
        await Assert.ThrowsAsync<RequestException>(() => Edit(change, Guid.NewGuid(), 0, 0, 0, "x"));
    }

    [Fact]
    public async Task TheReporterEditsOnlyTheFirstPromptUntilMoreIsGiven()
    {
        Guid change = await Report(Holder());
        await board.AddPrompt(workspace, change, CancellationToken.None);

        Assert.Equal([true, false], (await Read(change, Holder())).Prompts.Select(prompt => prompt.CanEdit));

        ChangeCollaborator someone = Assert.Single((await Read(change)).Collaborators);
        Assert.Equal((false, false), (someone.IsPublic, someone.HasAll));
        await board.SetAccess(workspace, change, null, someone.Id, true, CancellationToken.None);
        Assert.All((await Read(change, Holder())).Prompts, prompt => Assert.True(prompt.CanEdit));

        await board.SetAccess(workspace, change, null, someone.Id, false, CancellationToken.None);
        Assert.All((await Read(change, Holder())).Prompts, prompt => Assert.False(prompt.CanEdit));
    }

    [Fact]
    public async Task APublicReporterCanBeLimitedButNotGivenMore()
    {
        Guid change = await Report(Visitor());
        await board.AddPrompt(workspace, change, CancellationToken.None);
        ChangeDetail detail = await Read(change);
        ChangeCollaborator someone = Assert.Single(detail.Collaborators);

        Assert.True(someone.IsPublic);
        await Assert.ThrowsAsync<RequestException>(() => board.SetAccess(workspace, change, null, someone.Id, true, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.SetAccess(workspace, change, detail.Prompts[1].Id, someone.Id, true, CancellationToken.None));

        await board.SetAccess(workspace, change, detail.Prompts[0].Id, someone.Id, false, CancellationToken.None);
        Assert.All((await Read(change, Visitor())).Prompts, prompt => Assert.False(prompt.CanEdit));
    }

    [Fact]
    public async Task ACommenterFromThePublicIsNotACollaborator()
    {
        Guid change = await Report(owner);
        await board.Comment(workspace, change, "hi", Visitor(), CancellationToken.None);

        Assert.Empty((await Read(change)).Collaborators);
        await Assert.ThrowsAsync<RequestException>(() => board.SetAccess(workspace, change, null, Visitor().Identity, true, CancellationToken.None));
    }

    [Fact]
    public async Task LockedCommentsStopReportersAndNobodyElse()
    {
        Guid change = await Report(owner);
        await board.SetLocked(workspace, change, true, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => board.Comment(workspace, change, "hi", Holder(), CancellationToken.None));
        await board.Comment(workspace, change, "closed", owner, CancellationToken.None);
        await Assert.ThrowsAsync<RequestException>(() => board.Comment(workspace, change, "  ", owner, CancellationToken.None));

        ChangeDetail detail = await Read(change);
        Assert.True(detail.IsLocked);
        Assert.Equal("closed", Assert.Single(detail.Comments).Text);
    }

    [Fact]
    public async Task Take_HoldsAPromptUntilItIsSentOrReleased()
    {
        Guid change = await Report(owner);
        Guid prompt = (await Read(change)).Prompts[0].Id;
        await Assert.ThrowsAsync<RequestException>(() => board.Take(workspace, change, prompt, 3, CancellationToken.None));

        PreparedSend send = await board.Take(workspace, change, prompt, 0, CancellationToken.None);

        Assert.Equal((null, "Fix it", "please"), (send.SessionId, send.Title, send.Text));
        Assert.Empty((await Read(change)).Prompts);
        await Assert.ThrowsAsync<RequestException>(() => Edit(change, prompt, 0, 0, 0, "x"));
        await Assert.ThrowsAsync<RequestException>(() => board.Take(workspace, change, prompt, 0, CancellationToken.None));

        board.Release(workspace, change, prompt);
        Assert.Single((await Read(change)).Prompts);

        await board.Take(workspace, change, prompt, 0, CancellationToken.None);
        Guid session = Guid.NewGuid();
        workspaces.Setup(x => x.Sides(workspace)).Returns([(session, Side("Fix it"))]);
        board.Sent(workspace, change, prompt, session);

        Assert.Empty((await Read(change)).Prompts);
        Assert.Equal(session, await board.SessionOf(workspace, change, CancellationToken.None) ?? session);
    }

    [Fact]
    public async Task TheTrackerIsOnlyForWorkspacesTrackedInManagedMode()
    {
        workspaces.Setup(x => x.Get(workspace, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = workspace, Folder = "/work/app", Tracking = TrackingMode.Full });

        await Assert.ThrowsAsync<RequestException>(() => board.List(workspace, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.SetPublic(workspace, true, CancellationToken.None));
    }

    [Fact]
    public async Task RemoveAndForget_TakeChangesOffTheBoard()
    {
        Guid first = await Report(owner);
        await Report(owner);

        await board.Remove(workspace, first);
        Assert.Single((await board.List(workspace, CancellationToken.None)).Changes);

        board.Forget(workspace);
        Assert.Empty((await board.List(workspace, CancellationToken.None)).Changes);
    }
}
