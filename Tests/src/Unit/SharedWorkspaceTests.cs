namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SharedWorkspaceTests : IDisposable
{
    private readonly Mock<IAppInfo> info = new();

    private readonly Mock<IServerConnection.IFactory> factory = new();

    private readonly Mock<ISettingsStore> store = new();

    private readonly Mock<IServerConnection> guestConnection = new();

    private readonly Mock<IServerConnection> serverConnection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/shared/one" };

    private readonly SavedServer server = new() { Id = Guid.NewGuid(), Name = "Work", Connection = new ConnectionSettings { Host = "work", Port = 1, AccessKey = "a" } };

    private readonly string invitation = "arguest://shared.example:52679/ar1.0123456789abcdef0123456789abcdef.secret";

    private readonly MainViewModel model;

    public SharedWorkspaceTests()
    {
        info.SetupGet(x => x.Name).Returns("Auto Remote");
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Prepare(guestConnection, new GuestIdentity { WorkspaceId = workspace.Id, WorkspaceName = "Shared Project", Label = "Friend" });
        Prepare(serverConnection, null);
        factory.Setup(x => x.Connect(It.Is<ConnectionSettings>(settings => settings.GuestKey != null), It.IsAny<CancellationToken>())).ReturnsAsync(guestConnection.Object);
        factory.Setup(x => x.Connect(It.Is<ConnectionSettings>(settings => settings.GuestKey == null), It.IsAny<CancellationToken>())).ReturnsAsync(serverConnection.Object);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new ClientSettings { Servers = [server], Selected = server.Id });
        model = new MainViewModel(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, null, null, TimeSpan.FromMilliseconds(20));
    }

    public void Dispose() => factory.Setup(x => x.Connect(It.IsAny<ConnectionSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new UnauthorizedAccessException("The test has ended."));

    private void Prepare(Mock<IServerConnection> connection, GuestIdentity? guest)
    {
        connection.SetupGet(x => x.ServerVersion).Returns("1.0.0");
        connection.SetupGet(x => x.Guest).Returns(guest);
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSwarm(It.IsAny<CancellationToken>())).ReturnsAsync(new SwarmStatus { Server = new SwarmServer() });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
    }

    private async Task WaitFor(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }
    }

    private async Task Add(string text, string name = "")
    {
        model.Shared.AddCommand.Execute(null);
        SharedDialogViewModel dialog = Assert.IsType<SharedDialogViewModel>(model.Dialog);
        dialog.Key = text;
        dialog.Name = name;
        dialog.ConnectCommand.Execute(null);
        await WaitFor(() => model.Dialog is null || dialog.HasError);
    }

    [Fact]
    public async Task TheDropdown_EndsWithTheSharedEntryBelowTheServers()
    {
        await model.Start();

        Assert.Equal(["Work", "Shared"], model.Switcher.Servers.Select(choice => choice.Name).ToList());
        Assert.Same(model.Servers[0], model.Switcher.Selected);
    }

    [Fact]
    public async Task ChoosingShared_ShowsTheListAndChoosingAServerShowsItAgain()
    {
        await model.Start();

        model.Switcher.Selected = model.Shared;
        await WaitFor(() => ReferenceEquals(model.Current, model.Shared));

        Assert.Same(model.Shared, model.Switcher.Selected);

        model.Switcher.Selected = model.Servers[0];
        await WaitFor(() => ReferenceEquals(model.Current, model.Servers[0].Home));

        Assert.Same(model.Servers[0].Home, model.Current);
    }

    [Fact]
    public async Task AnInvitationThatIsNotOne_ShowsAnErrorAndConnectsNothing()
    {
        await model.Start();
        await Add("not an invitation");

        Assert.IsType<SharedDialogViewModel>(model.Dialog);
        Assert.NotNull(((SharedDialogViewModel)model.Dialog!).Error);
        Assert.Empty(model.Shared.Workspaces);
    }

    [Fact]
    public async Task AddingASharedWorkspace_ConnectsWithTheKeyAloneAndOpensItUnderShared()
    {
        await model.Start();
        await Add(invitation);

        ServerSession session = Assert.Single(model.Shared.Workspaces);
        Assert.Equal("Shared Project", session.Name);
        Assert.True(session.IsGuest);
        Assert.Same(session.Home, model.Current);
        Assert.Same(model.Shared, model.Switcher.Selected);
        Assert.True(session.Home!.IsGuest);
        Assert.False(session.Home.CanManage);
        Assert.False(session.Home.CanChangeServer);
        await WaitFor(() => session.Home.Entries.Any(entry => entry.Workspace?.Id == workspace.Id));
        session.Home.SelectedEntry = session.Home.Entries.First(entry => entry.Workspace?.Id == workspace.Id);
        await WaitFor(() => session.Home.HasSelection);
        Assert.True(session.Home.HasSessionsButton);
        Assert.Single(model.Servers);
        factory.Verify(x => x.Connect(It.Is<ConnectionSettings>(settings => settings.Host == "shared.example" && settings.Port == 52679 && settings.AccessKey == string.Empty && settings.GuestKey == "ar1.0123456789abcdef0123456789abcdef.secret"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ASharedWorkspace_IsSavedWithItsKeyAndTheGivenName()
    {
        await model.Start();
        await Add(invitation, "Friend's Project");
        await WaitFor(() => store.Invocations.Any(call => call.Method.Name == nameof(ISettingsStore.Save) && call.Arguments[0] is ClientSettings { Shared.Count: 1 }));

        ClientSettings saved = store.Invocations.Where(call => call.Method.Name == nameof(ISettingsStore.Save)).Select(call => (ClientSettings)call.Arguments[0]).Last();

        Assert.Equal("Friend's Project", saved.Shared[0].Name);
        Assert.Equal("ar1.0123456789abcdef0123456789abcdef.secret", saved.Shared[0].Connection.GuestKey);
        Assert.Single(saved.Servers);
    }

    [Fact]
    public async Task Start_ReconnectsSavedSharedWorkspacesAndShowsTheOneThatShowedLast()
    {
        SavedServer shared = new() { Id = Guid.NewGuid(), Name = "Kept", Connection = new ConnectionSettings { Host = "shared.example", Port = 52679, AccessKey = string.Empty, GuestKey = "ar1.0123456789abcdef0123456789abcdef.secret" } };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new ClientSettings { Servers = [server], Shared = [shared], Selected = shared.Id });

        await model.Start();

        ServerSession session = Assert.Single(model.Shared.Workspaces);
        Assert.Equal("Kept", session.Name);
        Assert.Same(session.Home, model.Current);
        Assert.Same(model.Shared, model.Switcher.Selected);
    }

    [Fact]
    public async Task RemovingASharedWorkspace_AsksFirstThenClosesItAndShowsTheList()
    {
        await model.Start();
        await Add(invitation);
        ServerSession session = model.Shared.Workspaces[0];
        model.Switcher.Selected = model.Shared;
        await WaitFor(() => ReferenceEquals(model.Current, model.Shared));

        model.Shared.RemoveCommand.Execute(session);

        Assert.True(model.Shared.IsRemoving);
        Assert.Single(model.Shared.Workspaces);

        model.Shared.ConfirmRemoveCommand.Execute(null);
        await WaitFor(() => model.Shared.Workspaces.Count == 0);

        Assert.Empty(model.Shared.Workspaces);
        Assert.False(model.Shared.IsRemoving);
        guestConnection.Verify(x => x.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task KeepingASharedWorkspace_ClosesTheQuestion()
    {
        await model.Start();
        await Add(invitation);

        model.Shared.RemoveCommand.Execute(model.Shared.Workspaces[0]);
        model.Shared.KeepCommand.Execute(null);

        Assert.False(model.Shared.IsRemoving);
        Assert.Single(model.Shared.Workspaces);
    }

    [Fact]
    public async Task AGuestConnection_NeverAsksForWhatAGuestMayNotRead()
    {
        await model.Start();
        await Add(invitation);
        await Task.Delay(100);

        guestConnection.Verify(x => x.GetSwarm(It.IsAny<CancellationToken>()), Times.Never);
        guestConnection.Verify(x => x.GetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("arguest://host.example:52679/ar1.abc.def", "host.example", 52679, "ar1.abc.def")]
    [InlineData("  arguest://10.0.0.5:1/ar1.x.y  ", "10.0.0.5", 1, "ar1.x.y")]
    public void AnInvitation_IsReadIntoItsParts(string text, string host, int port, string key)
    {
        Invitation? read = Invitation.Parse(text);

        Assert.Equal(new Invitation(host, port, key), read);
        Assert.Equal(text.Trim(), read!.ToString());
    }

    [Theory]
    [InlineData("https://host.example:52679/#ar1.abc.def", "host.example", 52679, "https://host.example:52679/#ar1.abc.def")]
    [InlineData("https://host.example/#ar1.abc.def", "host.example", 443, "https://host.example/#ar1.abc.def")]
    public void ALink_IsReadAsTheInvitationItStandsFor(string text, string host, int port, string link)
    {
        Invitation? read = Invitation.Parse(text);

        Assert.Equal(new Invitation(host, port, "ar1.abc.def"), read);
        Assert.Equal(link, read!.Link);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ar1.abc.def")]
    [InlineData("https://host.example:1/ar1.abc.def")]
    [InlineData("https://host.example:1/#other")]
    [InlineData("http://host.example:1/#ar1.abc.def")]
    [InlineData("arguest://host.example/ar1.abc.def")]
    [InlineData("arguest://host.example:1/other")]
    public void TextThatIsNotAnInvitation_IsRefused(string text) => Assert.Null(Invitation.Parse(text));
}
