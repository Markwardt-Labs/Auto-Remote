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
        credits = new CommitCredits(workspaces.Object, git.Object, Mock.Of<IEventHub>(), new CommitScope(_ => null));
    }

    private readonly Guid id = Guid.NewGuid();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IGitService> git = new();

    private readonly CommitCredits credits;

    private readonly Contributor owns = new();

    private readonly Contributor ada = new() { Guest = new("Ada", "ada@example.com") };

    private readonly Contributor ben = new() { Guest = new("Ben", "ben@example.com") };

    private GitPerson? owner = new("Boss", "boss@example.com");

    private StoredCredit? credit;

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
        await credits.RecordQueued(id, input, ada);
        await credits.RecordQueued(id, input, ben);

        Assert.True(credits.HasQueued(id, input));
        Credited(await credits.Automatic(id, CancellationToken.None), owner, owner);
        await credits.Sent(id, input);
        Assert.False(credits.HasQueued(id, input));
        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, owner, ben.Guest!);
    }

    [Fact]
    public async Task Automatic_AfterACommitCreditsWhoRunsTheLoop()
    {
        await credits.RecordLoop(id, ada, true);
        await credits.Committed(id);

        Credited(await credits.Automatic(id, CancellationToken.None), ada.Guest, owner);
        await credits.RecordLoop(id, ben, true);
        Credited(await credits.Automatic(id, CancellationToken.None), ben.Guest, owner);
    }

    [Fact]
    public async Task Restore_TakesBackRefusedWork()
    {
        StoredCredit? previous = await credits.Record(id, ada);
        await credits.Restore(id, previous);

        Credited(await credits.Automatic(id, CancellationToken.None), owner, owner);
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
