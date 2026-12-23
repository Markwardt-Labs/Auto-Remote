namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SenderNamesTests
{
    private readonly Guid id = Guid.NewGuid();

    private readonly Contributor owns = new();

    private readonly Contributor ada = new() { Guest = new("Ada", "ada@example.com") };

    private bool shared = true;

    private GitPerson? owner = new("Boss", "boss@example.com");

    private SenderNames Names() => new(_ => shared, _ => owner, (_, _) => Task.FromResult<string?>("Machine"));

    private string? Shown(SenderNames names, string? label) => names.Name(new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = id, Message = new ChatMessage { Role = MessageRole.User, Text = "hi", Sender = label } }).Message!.Sender;

    [Fact]
    public void Label_KeepsTheOwnerUnnamedAndNobodyAsNothing()
    {
        Assert.Null(Array.Empty<Contributor>().Label);
        Assert.Equal(string.Empty, new[] { owns }.Label);
        Assert.Equal("Ada" + SenderLabel.Separator, new[] { ada, owns, ada }.Label);
    }

    [Fact]
    public void Introduce_SaysWhoSentInASharedWorkspaceOnly()
    {
        Assert.Equal("Ada (a guest)", Names().Introduce(id, [ada]));
        Assert.Equal("Boss (the owner)", Names().Introduce(id, [owns]));
        Assert.Null(Names().Introduce(id, []));

        shared = false;
        Assert.Null(Names().Introduce(id, [ada]));
    }

    [Fact]
    public void Name_ShowsEveryoneInASharedWorkspaceAndNobodyElsewhere()
    {
        Assert.Equal("Boss", Shown(Names(), new[] { owns }.Label));
        Assert.Equal("Ada, Boss", Shown(Names(), new[] { ada, owns }.Label));
        Assert.Null(Shown(Names(), null));

        shared = false;
        Assert.Null(Shown(Names(), new[] { ada }.Label));
    }

    [Fact]
    public async Task Name_WithNoNameSetForTheOwnerUsesWhatGitCallsThem()
    {
        owner = null;
        SenderNames names = Names();
        Assert.Equal("Owner", Shown(names, string.Empty));

        await names.Prepare(id, CancellationToken.None);

        Assert.Equal("Machine", Shown(names, string.Empty));
    }

    [Fact]
    public void Name_NamesWhoAddedToWorkOnlyInASharedWorkspace()
    {
        ActivityEntry entry = new() { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.UtcNow, Source = ActivitySource.Send, Title = "t", Notes = [SenderLabel.AlsoSent(string.Empty, "more"), SenderLabel.AlsoSent(null, "by itself")] };
        RemoteEvent heard = new() { Kind = RemoteEventKind.ActivityChanged, WorkspaceId = id, ActivityEntry = entry };

        Assert.Equal(["Also sent by Boss: more", "Also sent: by itself"], Names().Name(heard).ActivityEntry!.Notes);
        shared = false;
        Assert.Equal(["Also sent: more", "Also sent: by itself"], Names().Name(heard).ActivityEntry!.Notes);
    }

    [Fact]
    public async Task Scope_IsNotSeenByWhatOutlivesIt()
    {
        SenderScope scope = new();
        TaskCompletionSource ended = new();
        Task<int> later;

        using (scope.As([ada]))
        {
            Assert.Equal([ada], scope.Current);
            later = Task.Run(async () =>
            {
                await ended.Task;
                return scope.Current.Count;
            });
        }

        ended.SetResult();
        Assert.Equal(0, await later);
        Assert.Empty(scope.Current);
    }

    [Theory]
    [InlineData(true, "Ada Now \u2713, Boss \u2713", "Ada Now (a user)")]
    [InlineData(false, "Ada Now, Boss \u2713", "an unverified user")]
    public void Accounts_AreShownAsTheyAreNowWithACheckmarkAndOnlyVerifiedOnesAreNamedToTheAi(bool verified, string shown, string introduced)
    {
        Guid account = Guid.NewGuid();
        Mock<IAccounts> accounts = new();
        accounts.Setup(x => x.Get(account)).Returns(new Account(account, id, "Ada Now", "ada@example.com", GuestLevel.Developer, false, false, verified));
        SenderNames names = new(_ => true, _ => owner, (_, _) => Task.FromResult<string?>(null), accounts.Object, _ => true);
        Contributor member = new() { Guest = new("Ada", "ada@example.com") { Account = account } };

        Assert.Equal(shown, Shown(names, new[] { member, owns }.Label));
        Assert.Equal(introduced, names.Introduce(id, [member]));
    }

    [Fact]
    public void ADeletedAccountKeepsTheNameItSentUnder()
    {
        Contributor member = new() { Guest = new("Ada", "ada@example.com") { Account = Guid.NewGuid() } };

        Assert.Equal("Ada", Shown(Names(), new[] { member }.Label));
    }
}
