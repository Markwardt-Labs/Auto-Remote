namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ChangeBoardTests
{
    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IAccounts> accounts = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IAgendaService> agenda = new();

    private readonly Mock<IWorkspaceLoops> loops = new();

    private readonly Mock<ISavedInputs> savedInputs = new();

    private readonly TestTime time = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

    private readonly List<RemoteEvent> events = [];

    private readonly Guid workspace = Guid.NewGuid();

    private readonly Guid holder = Guid.NewGuid();

    private readonly BoardActor owner = new(GuestLevel.Admin, "Owner");

    private AnonymousAccess anonymous = AnonymousAccess.Create;

    private readonly ChangeBoard board;

    public ChangeBoardTests()
    {
        workspaces.Setup(x => x.Get(workspace, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = workspace, Folder = "/work/app", Tracking = TrackingMode.Managed });
        workspaces.Setup(x => x.Sides(workspace)).Returns([]);
        accounts.Setup(x => x.Settings(workspace)).Returns(() => new AccountSettings { Anonymous = anonymous });
        accounts.Setup(x => x.Get(holder)).Returns(() => Rae);
        Mock<IEventHub> hub = new();
        hub.Setup(x => x.Publish(It.IsAny<RemoteEvent>())).Callback<RemoteEvent>(events.Add);
        board = new ChangeBoard(workspaces.Object, prompts.Object, savedInputs.Object, Mock.Of<IWorkspaceActivity>(), agenda.Object, accounts.Object, hub.Object, time, loops.Object);
    }

    private Account Rae => new(holder, workspace, "Rae", "rae@example.com", GuestLevel.Reporter, false, false, true);

    private BoardActor Visitor(string secret = "abcdef", string address = "10.0.0.1") => new(GuestLevel.Reporter, "Anonymous", null, secret, IPAddress.Parse(address));

    private BoardActor Holder() => new(GuestLevel.Reporter, "Rae", holder);

    private StoredSideSession Side(string title) => new() { ParentId = workspace, Name = "change", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Files, Root = "/sessions", Folder = "/sessions/change", Title = title };

    private Task<Guid> Report(BoardActor actor, string title = "Fix it", string text = "please") => board.Create(workspace, title, text, [], actor, CancellationToken.None);

    private Task<ChangeDetail> Read(Guid change, BoardActor? actor = null) => board.Read(workspace, change, actor ?? owner, CancellationToken.None);

    private Task Edit(Guid change, Guid prompt, int revision, int start, int length, string text, BoardActor? actor = null)
        => board.Edit(workspace, change, prompt, revision, new TextSplice { Start = start, Length = length, Text = text }, "edit", actor ?? owner, CancellationToken.None);

    [Theory]
    [InlineData(AnonymousAccess.View, false)]
    [InlineData(AnonymousAccess.Create, true)]
    public async Task Welcome_TakesSomeoneWithoutAnAccountAsAnonymousAndSaysWhetherTheyMayWrite(AnonymousAccess access, bool canWrite)
    {
        anonymous = access;

        GuestGrant grant = await board.Welcome(workspace, "0123456789abcdef", null, CancellationToken.None);

        Assert.Equal(("Anonymous", workspace, Guid.Empty, canWrite), (grant.Label, grant.WorkspaceId, grant.KeyId, grant.CanWrite));
        Assert.NotEqual("0123456789abcdef", grant.Visitor);
        Assert.InRange(board.Look(grant.Visitor!), 0, 119);
        Assert.Equal(grant.Visitor, (await board.Welcome(workspace, "0123456789abcdef", null, CancellationToken.None)).Visitor);
        Assert.NotEqual(grant.Visitor, (await board.Welcome(workspace, "fedcba9876543210", null, CancellationToken.None)).Visitor);
    }

    [Theory]
    [InlineData(AnonymousAccess.Disallowed, "0123456789abcdef")]
    [InlineData(AnonymousAccess.Create, null)]
    [InlineData(AnonymousAccess.Create, "short")]
    public async Task Welcome_RefusesWhereAnAccountIsNeededOrTheSecretIsNoUse(AnonymousAccess access, string? secret)
    {
        anonymous = access;

        await Assert.ThrowsAsync<RequestException>(() => board.Welcome(workspace, secret, null, CancellationToken.None));
    }

    [Fact]
    public void Admit_BoundsTheVisitorsOfOneAddressAndDropAnonymousDropsThem()
    {
        int dropped = 0;
        IPAddress address = IPAddress.Parse("10.0.0.1");
        List<IDisposable?> admitted = [.. Enumerable.Range(0, 10).Select(_ => board.Admit(workspace, address, () => dropped++))];

        Assert.All(admitted, Assert.NotNull);
        Assert.Null(board.Admit(workspace, address, () => { }));
        admitted[0]!.Dispose();
        Assert.NotNull(board.Admit(workspace, address, () => dropped++));

        board.DropAnonymous(workspace);
        anonymous = AnonymousAccess.Disallowed;

        Assert.Equal(10, dropped);
        Assert.Null(board.Admit(workspace, address, () => { }));
    }

    [Fact]
    public async Task Create_ListsTheChangeWithItsFirstPreparedPromptAndNamesNobodyWithoutAnAccount()
    {
        Guid mine = await Report(Visitor(), text: "one\r\ntwo");

        ChangeDetail detail = await Read(mine);

        Assert.Equal((ChangeStatus.Open, "Fix it", "Anonymous", false), (detail.Summary.Status, detail.Summary.Title, detail.Summary.Reporter.Name, detail.Summary.Reporter.IsVerified));
        Assert.NotNull(detail.Summary.Reporter.Look);
        Assert.Equal("one\ntwo", Assert.Single(detail.Prompts).Text);
        Assert.Contains(events, heard => heard.Kind == RemoteEventKind.TrackerChanged && heard.ChangeId == mine);
        ChangePerson rae = (await Read(await Report(Holder()))).Summary.Reporter;
        Assert.Equal(("Rae", true, null), (rae.Name, rae.IsVerified, rae.Look));
    }

    [Theory]
    [InlineData("", "text")]
    [InlineData("a\nb", "text")]
    [InlineData("title", null)]
    public async Task Create_RefusesABadTitleAndTooLongAPromptOfAReporter(string title, string? text)
        => await Assert.ThrowsAsync<RequestException>(() => Report(Holder(), title, text ?? new string('a', 20_001)));

    [Fact]
    public async Task VisitorsAndReportersAreSlowedDownWhileDevelopersAreNot()
    {
        for (int count = 0; count < 10; count++)
        {
            await Report(Visitor());
            await Report(Holder());
        }

        await Assert.ThrowsAsync<RequestException>(() => Report(Visitor()));
        await Assert.ThrowsAsync<RequestException>(() => Report(Holder()));
        await Report(Holder() with { Level = GuestLevel.Developer });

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
        Assert.Equal((2, 15, "Anonymous", "edit"), (heard.Revision, heard.Splice!.Start, heard.Editor, heard.EditId));
        Assert.NotNull(heard.EditorLook);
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
        Assert.Equal((false, false), (someone.IsAnonymous, someone.HasAll));
        await board.SetAccess(workspace, change, null, someone.Id, true, CancellationToken.None);
        Assert.All((await Read(change, Holder())).Prompts, prompt => Assert.True(prompt.CanEdit));

        await board.SetAccess(workspace, change, null, someone.Id, false, CancellationToken.None);
        Assert.All((await Read(change, Holder())).Prompts, prompt => Assert.False(prompt.CanEdit));
    }

    [Fact]
    public async Task AReporterWithoutAnAccountCanBeLimitedButNotGivenMore()
    {
        Guid change = await Report(Visitor());
        await board.AddPrompt(workspace, change, CancellationToken.None);
        ChangeDetail detail = await Read(change);
        ChangeCollaborator someone = Assert.Single(detail.Collaborators);

        Assert.True(someone.IsAnonymous);
        await Assert.ThrowsAsync<RequestException>(() => board.SetAccess(workspace, change, null, someone.Id, true, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.SetAccess(workspace, change, detail.Prompts[1].Id, someone.Id, true, CancellationToken.None));

        await board.SetAccess(workspace, change, detail.Prompts[0].Id, someone.Id, false, CancellationToken.None);
        Assert.All((await Read(change, Visitor())).Prompts, prompt => Assert.False(prompt.CanEdit));
    }

    [Fact]
    public async Task ACommenterWithoutAnAccountIsNotACollaborator()
    {
        Guid change = await Report(owner);
        await board.Comment(workspace, change, "hi", [], Visitor(), CancellationToken.None);

        Assert.Empty((await Read(change)).Collaborators);
        await Assert.ThrowsAsync<RequestException>(() => board.SetAccess(workspace, change, null, Visitor().Identity, true, CancellationToken.None));
    }

    [Theory]
    [InlineData(GuestLevel.Reporter, false, true)]
    [InlineData(GuestLevel.Developer, false, false)]
    [InlineData(GuestLevel.Reporter, true, false)]
    public async Task ACommentingAccountIsACollaboratorWhileItIsAUsableReporter(GuestLevel level, bool pending, bool listed)
    {
        accounts.Setup(x => x.Get(holder)).Returns(Rae with { Level = level, IsPending = pending });
        Guid change = await Report(owner);
        await board.Comment(workspace, change, "hi", [], Holder(), CancellationToken.None);

        Assert.Equal(listed, (await Read(change)).Collaborators.Count == 1);
    }

    [Fact]
    public async Task PeopleAreShownAsTheirAccountsAreNow()
    {
        Guid change = await Report(Holder());
        accounts.Setup(x => x.Get(holder)).Returns(Rae with { Name = "Rae Park", IsVerified = false });

        ChangePerson reporter = (await Read(change)).Summary.Reporter;

        Assert.Equal(("Rae Park", false), (reporter.Name, reporter.IsVerified));
    }

    [Fact]
    public async Task Take_CreditsAnAccountAsItself()
    {
        Guid change = await Report(Holder());

        PreparedSend send = await board.Take(workspace, change, (await Read(change)).Prompts[0].Id, 0, CancellationToken.None);

        GitPerson credited = Assert.Single(send.Contributors).Guest!;
        Assert.Equal(("Rae", "rae@example.com", holder), (credited.Name, credited.Email, credited.Account));
    }

    [Fact]
    public async Task LockedCommentsStopReportersAndNobodyElse()
    {
        Guid change = await Report(owner);
        await board.SetLocked(workspace, change, true, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => board.Comment(workspace, change, "hi", [], Holder(), CancellationToken.None));
        await board.Comment(workspace, change, "closed", [], owner, CancellationToken.None);
        await Assert.ThrowsAsync<RequestException>(() => board.Comment(workspace, change, "  ", [], owner, CancellationToken.None));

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

        await Assert.ThrowsAsync<RequestException>(() => board.List(workspace, owner, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.Welcome(workspace, "0123456789abcdef", null, CancellationToken.None));
    }

    [Fact]
    public async Task RemoveAndForget_TakeChangesOffTheBoard()
    {
        Guid first = await Report(owner);
        await Report(owner);

        await board.Remove(workspace, first);
        Assert.Single((await board.List(workspace, owner, CancellationToken.None)).Changes);

        board.Forget(workspace);
        Assert.Empty((await board.List(workspace, owner, CancellationToken.None)).Changes);
    }

    private async Task<IReadOnlyList<ChangeSummary>> List(BoardActor actor) => (await board.List(workspace, actor, CancellationToken.None)).Changes;

    private Task Say(Guid change, BoardActor actor, string text = "hi")
    {
        time.Advance(TimeSpan.FromMinutes(1));
        return board.Comment(workspace, change, text, [], actor, CancellationToken.None);
    }

    [Fact]
    public async Task List_PutsWhatOneTracksFirstAndEachPartByLastActivity()
    {
        Guid oldest = await Report(owner, "oldest");
        time.Advance(TimeSpan.FromMinutes(1));
        Guid middle = await Report(owner, "middle");
        time.Advance(TimeSpan.FromMinutes(1));
        Guid newest = await Report(owner, "newest");

        Assert.Equal([newest, middle, oldest], (await List(owner)).Select(change => change.Id));

        await Say(oldest, Holder());
        Assert.Equal([oldest, newest, middle], (await List(owner)).Select(change => change.Id));

        await board.Track(workspace, middle, true, Holder(), CancellationToken.None);
        Assert.Equal([middle, oldest, newest], (await List(Holder())).Select(change => change.Id));
        Assert.True((await List(Holder()))[0].IsTracked);

        // What one tracks is nobody else's order.
        Assert.Equal([oldest, newest, middle], (await List(owner)).Select(change => change.Id));

        await board.Track(workspace, middle, false, Holder(), CancellationToken.None);
        Assert.Equal([oldest, newest, middle], (await List(Holder())).Select(change => change.Id));
    }

    [Fact]
    public async Task List_MarksUnreadWhatIsNewToThoseWhoFollowIt()
    {
        Guid change = await Report(Holder());
        Assert.Equal((true, false), (Assert.Single(await List(Holder())).IsMine, Assert.Single(await List(Holder())).IsUnread));

        await Say(change, owner);

        ChangeSummary mine = Assert.Single(await List(Holder()));
        Assert.True(mine.IsUnread);
        Assert.NotNull(mine.LastNewsAt);
        Assert.False(Assert.Single(await List(owner)).IsUnread);
        Assert.False(Assert.Single(await List(Visitor())).IsUnread);

        await board.See(workspace, change, Holder(), CancellationToken.None);
        Assert.False(Assert.Single(await List(Holder())).IsUnread);

        // Looking at what one does not follow makes it nothing of theirs.
        await board.See(workspace, change, Visitor(), CancellationToken.None);
        await board.Track(workspace, change, true, Visitor(), CancellationToken.None);
        Assert.False(Assert.Single(await List(Visitor())).IsUnread);
    }

    [Fact]
    public async Task Close_NeedsAReasonAndStopsThePromptsUntilReopened()
    {
        Guid change = await Report(Holder());
        Guid prompt = (await Read(change)).Prompts[0].Id;
        await Assert.ThrowsAsync<RequestException>(() => board.Close(workspace, change, "  ", null, owner, CancellationToken.None));
        time.Advance(TimeSpan.FromMinutes(1));

        Assert.Null(await board.Close(workspace, change, " not wanted ", null, owner, CancellationToken.None));

        ChangeDetail closed = await Read(change, Holder());
        Assert.Equal((ChangeStatus.Declined, "not wanted", "Owner"), (closed.Summary.Status, closed.CloseReason, closed.ClosedBy!.Name));
        Assert.True(closed.Summary.IsUnread);
        Assert.False(closed.Prompts[0].CanEdit);
        await Assert.ThrowsAsync<RequestException>(() => Edit(change, prompt, 0, 0, 0, "x"));
        await Assert.ThrowsAsync<RequestException>(() => board.Take(workspace, change, prompt, 0, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.AddPrompt(workspace, change, CancellationToken.None));

        // The discussion goes on.
        await Say(change, Holder());

        await board.Reopen(workspace, change, owner, CancellationToken.None);
        ChangeDetail open = await Read(change);
        Assert.Equal((ChangeStatus.Open, null, null), (open.Summary.Status, open.CloseReason, open.ClosedBy));
        await Assert.ThrowsAsync<RequestException>(() => board.Reopen(workspace, change, owner, CancellationToken.None));
        await Edit(change, prompt, 0, 0, 0, "x");
    }

    [Fact]
    public async Task Close_AsADuplicateNamesTheOtherChange()
    {
        Guid first = await Report(owner, "first");
        Guid second = await Report(owner, "second");
        await Assert.ThrowsAsync<RequestException>(() => board.Close(workspace, second, null, second, owner, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.Close(workspace, second, null, Guid.NewGuid(), owner, CancellationToken.None));

        await board.Close(workspace, second, null, first, owner, CancellationToken.None);

        ChangeDetail detail = await Read(second);
        Assert.Equal((ChangeStatus.Duplicate, first, "first"), (detail.Summary.Status, detail.DuplicateOf, detail.DuplicateTitle));

        await board.Remove(workspace, first);
        Assert.Null((await Read(second)).DuplicateTitle);
    }

    [Fact]
    public async Task Close_RefusesAChangeThatIsBeingWorkedOnAndKeepsItOnceItsSessionIsGone()
    {
        Guid session = Guid.NewGuid();
        StoredSideSession side = Side("Fix it") with { State = SideSessionState.Creating };
        workspaces.Setup(x => x.Sides(workspace)).Returns([(session, side)]);
        workspaces.Setup(x => x.GetSide(session)).Returns(() => side);
        Guid change = Assert.Single(await List(owner)).Id;

        await Assert.ThrowsAsync<RequestException>(() => board.Close(workspace, change, "no", null, owner, CancellationToken.None));

        side = side with { State = SideSessionState.Ready };
        workspaces.Setup(x => x.Sides(workspace)).Returns([(session, side)]);
        agenda.Setup(x => x.Get(session, It.IsAny<CancellationToken>())).ReturnsAsync(new Agenda { Items = [], IsPaused = true });
        Assert.Equal(session, await board.Close(workspace, change, "no", null, owner, CancellationToken.None));

        workspaces.Setup(x => x.Sides(workspace)).Returns([]);
        workspaces.Setup(x => x.GetSide(session)).Returns((StoredSideSession?)null);

        ChangeSummary kept = Assert.Single(await List(owner));
        Assert.Equal((ChangeStatus.Declined, null), (kept.Status, kept.SessionId));
    }

    private Guid Session(Func<StoredSideSession, StoredSideSession>? set = null)
    {
        Guid session = Guid.NewGuid();
        StoredSideSession side = set?.Invoke(Side("Fix it")) ?? Side("Fix it");
        workspaces.Setup(x => x.Sides(workspace)).Returns([(session, side)]);
        workspaces.Setup(x => x.GetSide(session)).Returns(side);
        agenda.Setup(x => x.Get(session, It.IsAny<CancellationToken>())).ReturnsAsync(new Agenda { Items = [] });
        prompts.Setup(x => x.History(session, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        savedInputs.Setup(x => x.List(session, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return session;
    }

    [Fact]
    public async Task AChangeWithALoopIsLoopingAndShowsIt()
    {
        Guid session = Session();
        LoopInfo loop = new() { Settings = new LoopSettings { Prompt = "go on" }, StartedAt = time.GetUtcNow() };
        agenda.Setup(x => x.Get(session, It.IsAny<CancellationToken>())).ReturnsAsync(new Agenda { Items = [new AgendaItem { Kind = AgendaKind.Loop, Title = "Loop: go on" }] });
        loops.Setup(x => x.Get(session)).Returns(loop);
        Guid change = Assert.Single(await List(owner)).Id;

        ChangeDetail detail = await Read(change);

        Assert.Equal((ChangeStatus.Looping, loop), (detail.Summary.Status, detail.Loop));
    }

    [Fact]
    public async Task ACompleteChangeTakesNoPreparedPrompt()
    {
        Guid change = await Report(owner);
        PreparedPrompt prompt = Assert.Single((await Read(change)).Prompts);
        PreparedSend send = await board.Take(workspace, change, prompt.Id, prompt.Revision, CancellationToken.None);
        Guid session = Session(side => side with { IsComplete = true });
        board.Sent(workspace, change, prompt.Id, session);
        await board.AddPrompt(workspace, change, CancellationToken.None);
        PreparedPrompt next = Assert.Single((await Read(change)).Prompts);
        await Edit(change, next.Id, next.Revision, 0, 0, "more");

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => board.Take(workspace, change, next.Id, next.Revision + 1, CancellationToken.None));

        Assert.Null(send.SessionId);
        Assert.Contains("incomplete", refused.Message);
    }

    [Fact]
    public async Task CloseAndReopen_MarkTheSessionOfTheChange()
    {
        Guid session = Session();
        List<StoredSideSession> marked = [];
        workspaces.Setup(x => x.UpdateSide(session, It.IsAny<Func<StoredSideSession, StoredSideSession>>()))
            .Callback<Guid, Func<StoredSideSession, StoredSideSession>>((_, set) => marked.Add(set(Side("Fix it") with { IsComplete = true })));
        Guid change = Assert.Single(await List(owner)).Id;

        await board.Close(workspace, change, "no", null, owner, CancellationToken.None);
        await board.Reopen(workspace, change, owner, CancellationToken.None);

        Assert.Equal([(true, false), (false, true)], marked.Select(side => (side.IsClosed, side.IsComplete)));
    }

    [Fact]
    public async Task Block_StopsSomeoneWithoutAnAccountByBrowserAndAddress()
    {
        Guid change = await Report(owner);
        await Say(change, Visitor());
        await Say(change, Holder());
        ChangeDetail detail = await Read(change);
        await Assert.ThrowsAsync<RequestException>(() => board.Block(workspace, change, detail.Comments[1].Id, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.Block(workspace, change, null, CancellationToken.None));

        ChangePerson blocked = await board.Block(workspace, change, detail.Comments[0].Id, CancellationToken.None);

        Assert.NotNull(blocked.Look);
        await Assert.ThrowsAsync<RequestException>(() => Say(change, Visitor()));
        await Assert.ThrowsAsync<RequestException>(() => Say(change, Visitor("another")));
        await Assert.ThrowsAsync<RequestException>(() => Report(Visitor()));
        await Say(change, Visitor("another", "10.0.0.2"));
        await Say(change, Holder());
        await Assert.ThrowsAsync<RequestException>(() => board.Block(workspace, change, detail.Comments[0].Id, CancellationToken.None));

        BlockedVisitor entry = Assert.Single(board.Blocked(workspace));
        await board.Unblock(workspace, entry.Id, CancellationToken.None);

        Assert.Empty(board.Blocked(workspace));
        await Say(change, Visitor());
        await Assert.ThrowsAsync<RequestException>(() => board.Unblock(workspace, entry.Id, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteComment_RemovesIt()
    {
        Guid change = await Report(owner);
        await Say(change, Holder());

        await board.DeleteComment(workspace, change, (await Read(change)).Comments[0].Id, CancellationToken.None);

        Assert.Empty((await Read(change)).Comments);
        await Assert.ThrowsAsync<RequestException>(() => board.DeleteComment(workspace, change, Guid.NewGuid(), CancellationToken.None));
    }

    [Theory]
    [InlineData("LOGIN")]
    [InlineData("crashes on")]
    [InlineData("stack trace")]
    [InlineData("rae")]
    public async Task Search_LooksInTitlesReportsCommentsAndNames(string text)
    {
        Guid found = await Report(owner, "Login page", "it crashes on start");
        await Say(found, Holder(), "here is the stack trace");
        await Report(owner, "Other", "unrelated");

        Assert.Equal([found], await board.Search(workspace, text, CancellationToken.None));
    }

    [Fact]
    public async Task Files_AreNotTakenFromSomeoneWithoutAnAccount()
        => await Assert.ThrowsAsync<RequestException>(() => board.Create(workspace, "title", "text", [new UploadedFile { Name = "a.txt", Data = "aGk=" }], Visitor(), CancellationToken.None));
}
