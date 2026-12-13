namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class GuestKeysViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Guid workspaceId = Guid.NewGuid();

    private readonly GuestKeysViewModel model;

    public GuestKeysViewModelTests()
    {
        connection.SetupGet(x => x.Address).Returns("work.example:52679");
        model = new GuestKeysViewModel(connection.Object, workspaceId, new FixedTime(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    private GuestKeyInfo Key(string label, bool revoked = false) => new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Label = label, CreatedAt = DateTimeOffset.UtcNow, IsRevoked = revoked };

    private async Task Run(AsyncCommand command, object? parameter = null)
    {
        command.Execute(parameter);

        for (int attempt = 0; attempt < 250 && !command.CanExecute(null); attempt++)
        {
            await Task.Delay(20);
        }
    }

    private async Task WaitFor(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 250 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Load_ListsTheKeys()
    {
        connection.Setup(x => x.ListGuestKeys(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync([Key("Friend"), Key("Team", true)]);

        await model.Load();

        Assert.Equal(2, model.Keys.Count);
        Assert.Contains(model.Keys, row => row.Label == "Team" && !row.CanRevoke && row.Summary.StartsWith("Revoked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ForAGuest_NothingIsLoadedAndNothingManaged()
    {
        connection.SetupGet(x => x.Guest).Returns(new GuestIdentity { WorkspaceId = workspaceId, WorkspaceName = "W", Label = "L" });
        GuestKeysViewModel guest = new(connection.Object, workspaceId);

        await guest.Load();

        Assert.False(guest.CanManage);
        connection.Verify(x => x.ListGuestKeys(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Creating_SendsTheLabelExpiryAndLimitAndShowsTheInvitationOnce()
    {
        connection.Setup(x => x.CreateGuestKey(workspaceId, "Friend", "guest@example.com", new DateTimeOffset(2026, 1, 8, 0, 0, 0, TimeSpan.Zero), 3, false, It.IsAny<CancellationToken>())).ReturnsAsync(("ar1.id.secret", [Key("Friend")]));
        model.Label = " Friend ";
        model.Email = "guest@example.com";
        model.Days = "7";
        model.Uses = "3";

        model.CreateCommand.Execute(null);
        await WaitFor(() => model.HasInvitation);

        Assert.Equal("arguest://work.example:52679/ar1.id.secret", model.Invitation);
        Assert.Single(model.Keys);
        Assert.Equal(string.Empty, model.Label);

        model.DismissCommand.Execute(null);

        Assert.False(model.HasInvitation);
    }

    [Fact]
    public async Task AWorkspaceWithoutIsolation_AsksToConfirmBeforeTheKeyIsCreated()
    {
        string warning = "Guests of this workspace can run commands as the user the server runs as, with access to the whole machine, and use the server's AI account. Confirm to create the key anyway.";
        connection.Setup(x => x.CreateGuestKey(workspaceId, "Friend", "guest@example.com", null, null, false, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException(warning));
        connection.Setup(x => x.CreateGuestKey(workspaceId, "Friend", "guest@example.com", null, null, true, It.IsAny<CancellationToken>())).ReturnsAsync(("ar1.id.secret", [Key("Friend")]));
        model.Label = "Friend";
        model.Email = "guest@example.com";

        model.CreateCommand.Execute(null);
        await WaitFor(() => model.HasWarning);

        Assert.Equal(warning, model.Warning);
        Assert.False(model.HasError);
        Assert.False(model.HasInvitation);

        model.ConfirmCommand.Execute(null);
        await WaitFor(() => model.HasInvitation);

        Assert.False(model.HasWarning);
        Assert.NotNull(model.Invitation);
    }

    [Fact]
    public async Task DecliningTheWarning_CreatesNothing()
    {
        connection.Setup(x => x.CreateGuestKey(workspaceId, "Friend", "guest@example.com", null, null, false, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("Guests of this workspace can run commands on the machine."));
        model.Label = "Friend";
        model.Email = "guest@example.com";
        model.CreateCommand.Execute(null);
        await WaitFor(() => model.HasWarning);

        model.DeclineCommand.Execute(null);

        Assert.False(model.HasWarning);
        connection.Verify(x => x.CreateGuestKey(workspaceId, "Friend", "guest@example.com", null, null, true, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("", "", "")]
    [InlineData("Friend", "0", "")]
    [InlineData("Friend", "x", "")]
    [InlineData("Friend", "", "0")]
    public void BadInput_ShowsAnErrorAndSendsNothing(string label, string days, string uses)
    {
        model.Label = label;
        model.Email = "guest@example.com";
        model.Days = days;
        model.Uses = uses;

        model.CreateCommand.Execute(null);

        Assert.True(model.HasError);
        connection.Verify(x => x.CreateGuestKey(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset?>(), It.IsAny<int?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Revoking_ReplacesTheListWithTheOneTheServerSent()
    {
        GuestKeyInfo key = Key("Friend");
        connection.Setup(x => x.ListGuestKeys(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync([key]);
        connection.Setup(x => x.RevokeGuestKey(workspaceId, key.Id, It.IsAny<CancellationToken>())).ReturnsAsync([key with { IsRevoked = true }]);
        await model.Load();

        model.RevokeCommand.Execute(model.Keys[0]);
        await WaitFor(() => !model.Keys[0].CanRevoke);

        Assert.False(model.Keys[0].CanRevoke);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task CreateKey_CanMakeTheWorkspaceIsolatedFirst()
    {
        WorkspaceInfo isolated = new() { Id = workspaceId, Folder = "/work", IsIsolated = true };
        connection.Setup(x => x.ListGuestKeys(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetIsolation(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true });
        connection.Setup(x => x.MakeIsolated(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(isolated);
        connection.Setup(x => x.CreateGuestKey(workspaceId, "Ada", "guest@example.com", null, null, false, It.IsAny<CancellationToken>())).ReturnsAsync(("ar1.secret", []));
        await model.Load();
        model.Label = "Ada";
        model.Email = "guest@example.com";
        model.Isolate = true;

        Assert.True(model.CanIsolate);
        await Run(model.CreateCommand);

        connection.Verify(x => x.MakeIsolated(workspaceId, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(model.CanIsolate);
        Assert.True(model.HasInvitation);
    }

    [Fact]
    public async Task Load_OffersNoIsolationWhenTheServerCannotRunMachines()
    {
        connection.Setup(x => x.ListGuestKeys(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetIsolation(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = false, Notice = "Incus is not installed." });

        await model.Load();

        Assert.False(model.CanIsolate);
    }

    [Fact]
    public async Task Editing_SendsTheNewNameAndEmailAndShowsTheListTheServerSent()
    {
        GuestKeyInfo key = Key("Friend") with { Email = "friend@example.com" };
        connection.Setup(x => x.ListGuestKeys(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync([key]);
        connection.Setup(x => x.UpdateGuestKey(workspaceId, key.Id, "Ada", "ada@example.com", It.IsAny<CancellationToken>())).ReturnsAsync([key with { Label = "Ada", Email = "ada@example.com" }]);
        await model.Load();

        await Run(model.EditCommand, model.Keys[0]);
        Assert.True(model.Keys[0].IsEditing);
        Assert.Equal(("Friend", "friend@example.com"), (model.EditedLabel, model.EditedEmail));
        model.EditedLabel = " Ada ";
        model.EditedEmail = "ada@example.com";
        await Run(model.SaveEditCommand, model.Keys[0]);

        Assert.Equal("Ada", model.Keys[0].Label);
        Assert.False(model.Keys[0].IsEditing);
    }

    [Fact]
    public async Task CancellingAnEdit_ChangesNothing()
    {
        connection.Setup(x => x.ListGuestKeys(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync([Key("Friend")]);
        await model.Load();

        await Run(model.EditCommand, model.Keys[0]);
        await Run(model.CancelEditCommand);

        Assert.False(model.Keys[0].IsEditing);
        connection.Verify(x => x.UpdateGuestKey(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
