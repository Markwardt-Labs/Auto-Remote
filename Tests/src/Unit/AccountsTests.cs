namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class AccountsTests
{
    private readonly TestTime time = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

    private readonly List<RemoteEvent> events = [];

    private readonly Guid workspace = Guid.NewGuid();

    private readonly Accounts accounts;

    public AccountsTests()
    {
        Mock<IEventHub> hub = new();
        hub.Setup(x => x.Publish(It.IsAny<RemoteEvent>())).Callback<RemoteEvent>(events.Add);
        accounts = new Accounts(new PasswordHasher(1000), hub.Object, time);
    }

    private Task Open(bool signUp = true, bool approveSignUps = false, bool approveInvited = false)
        => accounts.SetSettings(workspace, new AccountSettings { SignUp = signUp, ApproveSignUps = approveSignUps, ApproveInvited = approveInvited }, CancellationToken.None);

    private Task<string> Join(string name = "Ada", string? email = null, string? invite = null, IPAddress? from = null, string password = "password1")
        => accounts.Join(workspace, name, email ?? $"{name.Replace(' ', '.')}@example.com", password, invite, from, CancellationToken.None);

    private MemberInfo Member(string name) => accounts.Directory(workspace, null).Members.Single(member => member.Name == name);

    private async Task<InviteInfo> Invite(int? uses = 1, InviteApproval approval = InviteApproval.Default, DateTimeOffset? expiresAt = null)
    {
        await accounts.CreateInvite(workspace, new InviteSettings { Uses = uses, Approval = approval, ExpiresAt = expiresAt }, CancellationToken.None);
        return accounts.Directory(workspace, null).Invites[0];
    }

    [Fact]
    public async Task Join_MakesAnUnverifiedReporterAndSignsIn()
    {
        await Open();

        string token = await Join();

        MemberInfo member = Member("Ada");
        Assert.Equal((GuestLevel.Reporter, false, false, false), (member.Level, member.IsPending, member.IsVerified, member.IsDeactivated));
        Assert.Equal(member.Id, accounts.Resume(workspace, token)!.Value.Account.Id);
        Assert.Null(accounts.Resume(Guid.NewGuid(), token));
        Assert.Null(accounts.Resume(workspace, token + "x"));
        Assert.Contains(events, heard => heard.Kind == RemoteEventKind.MembersChanged && heard.WorkspaceId == workspace);
    }

    [Fact]
    public async Task Join_NeedsAnInviteWhereSigningUpIsOff()
    {
        await Assert.ThrowsAsync<RequestException>(() => Join());

        await Join(invite: (await Invite()).Token);

        Assert.Single(accounts.Directory(workspace, null).Members);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Anonymous")]
    [InlineData("owner")]
    [InlineData("Ada ✓")]
    [InlineData("Ada ✔")]
    [InlineData("Ada ✅")]
    [InlineData("<Ada>")]
    [InlineData("Ada\nLovelace")]
    [InlineData("This name is much too long to ever be allowed in here")]
    public async Task Join_RefusesANameThatCouldMislead(string name)
    {
        await Open();

        await Assert.ThrowsAsync<RequestException>(() => Join(name, "ada@example.com"));
    }

    [Theory]
    [InlineData("nobody", "password1")]
    [InlineData("ada@example.com", "short")]
    public async Task Join_RefusesAnUnusableEmailOrPassword(string email, string password)
    {
        await Open();

        await Assert.ThrowsAsync<RequestException>(() => Join(email: email, password: password));
    }

    [Fact]
    public async Task Join_TakesAnEmailOnceAndCountsNoUseOfAnInviteForIt()
    {
        InviteInfo invite = await Invite(2);
        await Join(invite: invite.Token);

        await Assert.ThrowsAsync<RequestException>(() => Join("Other", "ADA@example.com", invite.Token));

        Assert.Equal((1, 1), (accounts.Directory(workspace, null).Invites[0].Uses, accounts.Directory(workspace, null).Invites[0].Used));
    }

    [Fact]
    public async Task AnInvite_EndsWhenItsUsesAreSpent()
    {
        InviteInfo invite = await Invite(2);

        await Join("Ada", invite: invite.Token);
        await Join("Ben", invite: invite.Token);

        Assert.False(accounts.IsInvited(workspace, invite.Token));
        Assert.Empty(accounts.Directory(workspace, null).Invites);
        await Assert.ThrowsAsync<RequestException>(() => Join("Cyd", invite: invite.Token));
    }

    [Fact]
    public async Task AnInvite_ForAnyNumberStaysUntilItExpiresOrIsRevoked()
    {
        InviteInfo invite = await Invite(null, expiresAt: time.GetUtcNow().AddDays(1));

        await Join("Ada", invite: invite.Token);
        await Join("Ben", invite: invite.Token);
        Assert.Equal((null, 2), (accounts.Directory(workspace, null).Invites[0].Uses, accounts.Directory(workspace, null).Invites[0].Used));

        time.Advance(TimeSpan.FromDays(1));

        Assert.False(accounts.IsInvited(workspace, invite.Token));
        Assert.Empty(accounts.Directory(workspace, null).Invites);
    }

    [Fact]
    public async Task AnInvite_CanBeChangedAndRevoked()
    {
        InviteInfo invite = await Invite();

        await accounts.UpdateInvite(workspace, invite.Id, new InviteSettings { Uses = 5, Approval = InviteApproval.Required }, CancellationToken.None);
        InviteInfo changed = Assert.Single(accounts.Directory(workspace, null).Invites);
        Assert.Equal((5, InviteApproval.Required, invite.Token), (changed.Uses, changed.Approval, changed.Token));

        await accounts.RevokeInvite(workspace, invite.Id, CancellationToken.None);
        Assert.False(accounts.IsInvited(workspace, invite.Token));
        await Assert.ThrowsAsync<RequestException>(() => accounts.RevokeInvite(workspace, invite.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => accounts.UpdateInvite(workspace, invite.Id, new InviteSettings { Uses = 1 }, CancellationToken.None));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AnInvite_RefusesAnUnusableNumberOfUses(int uses) => await Assert.ThrowsAsync<RequestException>(() => Invite(uses));

    [Fact]
    public async Task AnInvite_TakesAnyPositiveNumberOfUses() => Assert.Equal(int.MaxValue, (await Invite(int.MaxValue)).Uses);

    [Fact]
    public async Task AnInvite_RefusesAnExpiryThatHasPassed() => await Assert.ThrowsAsync<RequestException>(() => Invite(expiresAt: time.GetUtcNow()));

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(null, true, true)]
    [InlineData(InviteApproval.Default, false, false)]
    [InlineData(InviteApproval.Default, true, true)]
    [InlineData(InviteApproval.Required, false, true)]
    [InlineData(InviteApproval.NotRequired, true, false)]
    public async Task Join_WaitsForApprovalAsTheInviteOrTheSettingsSay(InviteApproval? invite, bool approve, bool pending)
    {
        await Open(approveSignUps: invite is null && approve, approveInvited: invite is not null && approve);

        await Join(invite: invite is { } wanted ? (await Invite(approval: wanted)).Token : null);

        Assert.Equal(pending, Member("Ada").IsPending);
        Assert.Equal(!pending, accounts.IsShared(workspace));
    }

    [Fact]
    public async Task Join_LimitsTheAccountsOfOneAddressInAnHour()
    {
        await Open();
        IPAddress address = IPAddress.Parse("192.0.2.1");

        for (int index = 0; index < 10; index++)
        {
            await Join($"Person {index}", from: address);
        }

        await Assert.ThrowsAsync<RequestException>(() => Join("One more", from: address));
        await Join("Elsewhere", from: IPAddress.Parse("192.0.2.2"));
        time.Advance(TimeSpan.FromHours(1));
        await Join("Later", from: address);
    }

    [Fact]
    public async Task SignIn_TakesTheEmailInAnyCaseAndOnlyTheRightPassword()
    {
        await Open();
        await Join();

        Assert.NotNull(await accounts.SignIn(workspace, " ADA@EXAMPLE.COM ", "password1", CancellationToken.None));
        Assert.Null(await accounts.SignIn(workspace, "ada@example.com", "password2", CancellationToken.None));
        Assert.Null(await accounts.SignIn(workspace, "nobody@example.com", "password1", CancellationToken.None));
        Assert.Null(await accounts.SignIn(Guid.NewGuid(), "ada@example.com", "password1", CancellationToken.None));
    }

    [Fact]
    public async Task ASession_EndsAfterNinetyDaysWithoutUseAndOnSigningOut()
    {
        await Open();
        string token = await Join();
        time.Advance(TimeSpan.FromDays(89));
        string session = accounts.Resume(workspace, token)!.Value.Session;
        time.Advance(TimeSpan.FromDays(89));
        Assert.NotNull(accounts.Resume(workspace, token));

        await accounts.SignOut(Member("Ada").Id, session, CancellationToken.None);
        Assert.Null(accounts.Resume(workspace, token));

        string another = (await accounts.SignIn(workspace, "ada@example.com", "password1", CancellationToken.None))!;
        time.Advance(TimeSpan.FromDays(90));
        Assert.Null(accounts.Resume(workspace, another));
    }

    [Fact]
    public async Task Deactivating_SignsOutAndRefusesToSignInUntilReactivated()
    {
        await Open();
        string token = await Join();
        Guid id = Member("Ada").Id;
        int dropped = 0;
        using IDisposable? watch = accounts.Admit(id, accounts.Resume(workspace, token)!.Value.Session, () => dropped++);

        await accounts.SetActive(workspace, id, false, CancellationToken.None);

        Assert.Equal(1, dropped);
        Assert.Null(accounts.Resume(workspace, token));
        await Assert.ThrowsAsync<RequestException>(() => accounts.SignIn(workspace, "ada@example.com", "password1", CancellationToken.None));

        await accounts.SetActive(workspace, id, true, CancellationToken.None);
        Assert.NotNull(await accounts.SignIn(workspace, "ada@example.com", "password1", CancellationToken.None));
    }

    [Fact]
    public async Task ANewLevelDropsTheConnectionsAndBeingVerifiedDoesNot()
    {
        await Open();
        string token = await Join();
        Guid id = Member("Ada").Id;
        int dropped = 0;
        using IDisposable? watch = accounts.Admit(id, accounts.Resume(workspace, token)!.Value.Session, () => dropped++);

        await accounts.SetVerified(workspace, id, true, CancellationToken.None);
        Assert.Equal((0, true), (dropped, accounts.Get(id)!.IsVerified));

        await accounts.SetLevel(workspace, id, GuestLevel.Developer, CancellationToken.None);
        Assert.Equal((1, GuestLevel.Developer), (dropped, accounts.Get(id)!.Level));
    }

    [Fact]
    public async Task Delete_SignsOutAndFreesTheEmail()
    {
        await Open();
        string token = await Join();
        Guid id = Member("Ada").Id;

        await accounts.Delete(workspace, id, CancellationToken.None);

        Assert.Null(accounts.Get(id));
        Assert.Null(accounts.Resume(workspace, token));
        Assert.Null(accounts.Admit(id, "session", () => { }));
        await Join();
        await Assert.ThrowsAsync<RequestException>(() => accounts.Delete(workspace, id, CancellationToken.None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Approve_LetsAnAccountBeUsedAndVerifiesItWhereAsked(bool verify)
    {
        await Open(approveSignUps: true);
        await Join();

        await accounts.Approve(workspace, Member("Ada").Id, verify, CancellationToken.None);

        Assert.Equal((false, verify), (Member("Ada").IsPending, Member("Ada").IsVerified));
    }

    [Theory]
    [InlineData("Ada", "ADA@example.com", true)]
    [InlineData("Ada L", "ada@example.com", false)]
    [InlineData("Ada", "ada@new.example.com", false)]
    public async Task Update_EndsTheVerificationWithAnotherNameOrEmail(string name, string email, bool stays)
    {
        await Open();
        await Join("Ada", "ada@example.com");
        Guid id = Member("Ada").Id;
        await accounts.SetVerified(workspace, id, true, CancellationToken.None);

        await accounts.Update(workspace, id, name, email, null, null, null, CancellationToken.None);

        Assert.Equal(stays, accounts.Get(id)!.IsVerified);
    }

    [Fact]
    public async Task Update_NeedsTheCurrentPasswordForANewOneWhichEndsEveryOtherSession()
    {
        await Open();
        string first = await Join();
        string second = (await accounts.SignIn(workspace, "ada@example.com", "password1", CancellationToken.None))!;
        Guid id = Member("Ada").Id;
        string session = accounts.Resume(workspace, second)!.Value.Session;
        await Join("Ben");

        await Assert.ThrowsAsync<RequestException>(() => accounts.Update(workspace, id, "Ada", "ada@example.com", "password2", "wrong-one", session, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => accounts.Update(workspace, id, "Ada", "Ben@example.com", null, null, session, CancellationToken.None));
        await accounts.Update(workspace, id, "Ada", "ada@example.com", "password2", "password1", session, CancellationToken.None);

        Assert.Null(accounts.Resume(workspace, first));
        Assert.NotNull(accounts.Resume(workspace, second));
        Assert.NotNull(await accounts.SignIn(workspace, "ada@example.com", "password2", CancellationToken.None));
    }

    [Fact]
    public async Task APasswordLink_WorksOnceAndForADay()
    {
        await Open();
        string before = await Join();
        Guid id = Member("Ada").Id;

        string expired = await accounts.CreateReset(workspace, id, CancellationToken.None);
        time.Advance(TimeSpan.FromHours(24));
        Assert.Null(await accounts.Reset(workspace, expired, "password2", CancellationToken.None));

        string link = await accounts.CreateReset(workspace, id, CancellationToken.None);
        string? token = await accounts.Reset(workspace, link, "password2", CancellationToken.None);

        Assert.NotNull(accounts.Resume(workspace, token!));
        Assert.Null(accounts.Resume(workspace, before));
        Assert.Null(await accounts.Reset(workspace, link, "password3", CancellationToken.None));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(GuestLevel.Manager, true)]
    [InlineData(GuestLevel.Reporter, false)]
    public async Task Directory_SaysWhichAccountsTheViewerMayChange(GuestLevel? viewer, bool may)
    {
        await Open();
        await Join();

        Assert.Equal(may, Assert.Single(accounts.Directory(workspace, viewer).Members).CanManage);
    }

    [Fact]
    public async Task Forget_RemovesEverythingOfTheWorkspace()
    {
        await Open();
        await Join();
        await Invite();

        await accounts.Forget(workspace, CancellationToken.None);

        Assert.Empty(accounts.Directory(workspace, null).Members);
        Assert.Empty(accounts.Directory(workspace, null).Invites);
        Assert.False(accounts.Settings(workspace).SignUp);
    }
}
