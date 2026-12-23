namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class CommitCreditsTests
{
    public CommitCreditsTests()
    {
        workspaces.Setup(x => x.GetCredit(id)).Returns(() => credit);
        workspaces.Setup(x => x.UpdateCredit(id, It.IsAny<Func<StoredCredit?, StoredCredit?>>())).Returns((Guid _, Func<StoredCredit?, StoredCredit?> change) =>
        {
            credit = change(credit);
            return Task.CompletedTask;
        });
        workspaces.Setup(x => x.GetOwner(id)).Returns(() => owner);
        workspaces.Setup(x => x.Get(id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = id, Folder = "/work", Service = AiService.Local });
        git.Setup(x => x.Run(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>())).ReturnsAsync(new GitOutput(1, string.Empty, string.Empty));
        credits = new CommitCredits(workspaces.Object, git.Object, Mock.Of<IEventHub>(), new CommitScope(_ => null), () => server, agents.Object);
    }

    private readonly Guid id = Guid.NewGuid();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IGitService> git = new();

    private readonly Mock<IAgentCommits> agents = new();

    private readonly CommitCredits credits;

    private readonly Contributor owns = new();

    private readonly Contributor ada = new() { Guest = new("Ada", "ada@example.com") };

    private readonly Contributor ben = new() { Guest = new("Ben", "ben@example.com") };

    private GitPerson? owner = new("Boss", "boss@example.com");

    private StoredCredit? credit;

    private GitPerson? server;

    private void Credited(CommitSignature signature, GitPerson? author, GitPerson? committer, params GitPerson[] coAuthors)
    {
        Assert.Equal(author, signature.Author);
        Assert.Equal(committer, signature.Committer);
        Assert.Equal(coAuthors, signature.CoAuthors);
    }

    [Fact]
    public async Task Automatic_CreditsTheFirstAsAuthorTheRestAsCoAuthorsAndTheOwnerAsCommitter()
    {
        await credits.Record(id, ada);
        await credits.Record(id, ben);
        await credits.Record(id, ada);

        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, owner, ben.Guest!);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Automatic_NamesNoUnverifiedAccountAndFallsBackToOthersElseTheOwner(bool firstVerified, bool secondVerified)
    {
        Mock<IAccounts> accounts = new();
        Contributor Member(string name, bool verified)
        {
            Guid account = Guid.NewGuid();
            accounts.Setup(x => x.Get(account)).Returns(new Account(account, id, name, $"{name}@example.com", GuestLevel.Developer, false, false, verified));
            return new() { Guest = new(name, $"{name}@example.com") { Account = account } };
        }

        Contributor first = Member("Cyd", firstVerified);
        Contributor second = Member("Dee", secondVerified);
        CommitCredits strict = new(workspaces.Object, git.Object, Mock.Of<IEventHub>(), new CommitScope(_ => null), () => server, agents.Object, accounts.Object);
        await strict.Record(id, first);
        await strict.Record(id, second);
        await strict.SetMerger(id, first);

        CommitSignature signature = await strict.Automatic(id, CancellationToken.None);

        GitPerson expected = firstVerified ? first.Guest! : secondVerified ? second.Guest! : owner!;
        Assert.Equal((expected.Name, expected.Email), (signature.Author!.Name, signature.Author.Email));
        Assert.Equal(firstVerified ? "Cyd" : "Boss", signature.Committer!.Name);
        Assert.Empty(signature.CoAuthors);
    }

    [Fact]
    public async Task Automatic_NamesWhoAskedForTheMergeAsCommitter()
    {
        await credits.Record(id, ada);
        await credits.SetMerger(id, ben);

        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, ben.Guest);
    }

    [Fact]
    public async Task Automatic_WithNothingRecordedIsTheOwners() => Credited(await credits.Automatic(id, CancellationToken.None), owner, owner);

    [Fact]
    public async Task Automatic_WithoutANameSetForTheOwnerAsksGit()
    {
        owner = null;
        git.Setup(x => x.Run("/work", It.Is<IReadOnlyList<string>>(arguments => arguments[1] == "user.name"), It.IsAny<CancellationToken>(), null)).ReturnsAsync(new GitOutput(0, "Machine\n", string.Empty));
        git.Setup(x => x.Run("/work", It.Is<IReadOnlyList<string>>(arguments => arguments[1] == "user.email"), It.IsAny<CancellationToken>(), null)).ReturnsAsync(new GitOutput(0, "machine@example.com\n", string.Empty));

        Credited(await credits.Automatic(id, CancellationToken.None), new("Machine", "machine@example.com"), new("Machine", "machine@example.com"));
    }

    [Fact]
    public async Task Committed_StartsTheNextWorkAnew()
    {
        await credits.Record(id, ada);
        await credits.Automatic(id, CancellationToken.None);
        await credits.Committed(id);
        await credits.Record(id, ben);

        Credited(await credits.Automatic(id, CancellationToken.None), ben.Guest, owner);
    }

    [Fact]
    public async Task Committed_KeepsTheWorkOfAChangeUntilItIsMerged()
    {
        workspaces.Setup(x => x.GetSide(id)).Returns(new StoredSideSession { ParentId = Guid.NewGuid(), Name = "change", Service = AiService.Local, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Commit, Root = "/r", Folder = "/r/c", Title = "Change" });
        await credits.Record(id, ada);
        await credits.Committed(id);
        await credits.Record(id, ben);

        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, owner, ben.Guest!);
    }

    [Fact]
    public async Task By_KeepsTheAuthorOfUncommittedWorkAndNamesWhoCommits()
    {
        await credits.Record(id, ada);

        Credited(await credits.By(id, owns, CancellationToken.None), ada.Guest, owner);
        await credits.Committed(id);
        Credited(await credits.By(id, ben, CancellationToken.None), ben.Guest, ben.Guest);
    }

    [Fact]
    public async Task Sent_CreditsWhoQueuedAndRewordedAnInputOnceItIsSent()
    {
        Guid input = Guid.NewGuid();
        await credits.RecordQueued(id, input, ben);

        Credited(await credits.Automatic(id, CancellationToken.None), owner, owner);
        await credits.Sent(id, input, ada.Guest);
        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, owner, ben.Guest!);
        Assert.Empty(credit!.Queued);
    }

    [Fact]
    public async Task Automatic_WithoutAWorkspaceNameUsesTheServers()
    {
        owner = null;
        server = new("Server", "server@example.com");

        Credited(await credits.Automatic(id, CancellationToken.None), server, server);
    }

    [Fact]
    public async Task Automatic_AfterACommitCreditsWhoRunsTheLoop()
    {
        await credits.RecordLoop(id, ada, true);
        await credits.Run(id);

        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, owner);
        await credits.Automatic(id, CancellationToken.None);
        await credits.Committed(id);
        await credits.RecordLoop(id, ben, true);
        await credits.Run(id);
        Credited(await credits.Automatic(id, CancellationToken.None), ben.Guest, owner);
    }

    [Fact]
    public async Task Withdraw_TakesBackRefusedWork()
    {
        Guid ticket = await credits.Record(id, ada);
        await credits.Withdraw(id, [ticket]);

        Credited(await credits.Automatic(id, CancellationToken.None), owner, owner);
    }

    [Fact]
    public async Task Automatic_LeavesOutWorkThatChangedNoFiles()
    {
        string tree = "one";
        git.Setup(x => x.Run("/work", It.Is<IReadOnlyList<string>>(arguments => arguments[0] == "rev-parse"), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>())).ReturnsAsync(new GitOutput(0, "/nowhere/index\n", string.Empty));
        git.Setup(x => x.Run("/work", It.IsAny<IReadOnlyList<string>>(), It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>())).ReturnsAsync(() => new GitOutput(0, tree, string.Empty));

        await credits.Record(id, ada);
        await credits.Automatic(id, CancellationToken.None);
        await credits.Record(id, ben);
        tree = "two";

        Credited(await credits.Automatic(id, CancellationToken.None), ben.Guest, owner);
    }

    [Fact]
    public async Task Run_PutsTheLoopsOwnerAheadOfWhoJoins()
    {
        await credits.RecordLoop(id, ada, true);
        await credits.Record(id, ben);
        await credits.Run(id);

        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, owner, ben.Guest!);
        Assert.Equal(ada.Guest, credits.LoopSender(id));
    }

    [Fact]
    public async Task Record_GivesAgentsTheNamesUntilTheWorkIsWithdrawn()
    {
        Guid ticket = await credits.Record(id, ada);
        agents.Verify(x => x.Write("/work", It.Is<CommitSignature>(signature => signature.Author == ada.Guest && signature.Committer == ada.Guest), It.IsAny<CancellationToken>()));
        await credits.Withdraw(id, [ticket]);
        agents.Verify(x => x.Clear("/work", It.IsAny<CancellationToken>()));
    }

    [Fact]
    public void Message_NamesEachCoAuthorOnce()
    {
        CommitSignature signature = new() { CoAuthors = [ada.Guest!, ben.Guest!] };

        Assert.Equal("Fix\n\nCo-authored-by: Ada <ada@example.com>\nCo-authored-by: Ben <ben@example.com>", signature.Message("Fix"));
        Assert.Equal("Fix\n\nCo-authored-by: Ada <ada@example.com>\nCo-authored-by: Ben <ben@example.com>", signature.Message(signature.Message("Fix")));
        Assert.Equal("Fix", new CommitSignature().Message("Fix"));
        Assert.Equal(ada.Guest, "Ada <ada@example.com>".AsPerson);
    }
}
