namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class MultiServerTests : IDisposable
{
    private readonly Mock<IAppInfo> info = new();

    private readonly Mock<IServerConnection.IFactory> factory = new();

    private readonly Mock<ISettingsStore> store = new();

    private readonly Mock<IServerConnection> firstConnection = new();

    private readonly Mock<IServerConnection> secondConnection = new();

    private readonly SavedServer first = new() { Id = Guid.NewGuid(), Name = "Work", Connection = new ConnectionSettings { Host = "work", Port = 1, AccessKey = "a" } };

    private readonly SavedServer second = new() { Id = Guid.NewGuid(), Name = "Home", Connection = new ConnectionSettings { Host = "home", Port = 2, AccessKey = "b" } };

    private readonly WorkspaceInfo firstWorkspace = new() { Id = Guid.NewGuid(), Folder = "/work/one" };

    private readonly WorkspaceInfo secondWorkspace = new() { Id = Guid.NewGuid(), Folder = "/home/two" };

    private readonly MainViewModel model;

    public MultiServerTests()
    {
        info.SetupGet(x => x.Name).Returns("Auto Remote");
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Prepare(firstConnection, firstWorkspace);
        Prepare(secondConnection, secondWorkspace);
        factory.Setup(x => x.Connect(first.Connection, It.IsAny<CancellationToken>())).ReturnsAsync(firstConnection.Object);
        factory.Setup(x => x.Connect(second.Connection, It.IsAny<CancellationToken>())).ReturnsAsync(secondConnection.Object);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new ClientSettings { Servers = [first, second], Selected = second.Id });
        model = new MainViewModel(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, null, null, TimeSpan.FromMilliseconds(20));
    }

    public void Dispose() => factory.Setup(x => x.Connect(It.IsAny<ConnectionSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new UnauthorizedAccessException("The test has ended."));

    private static void Prepare(Mock<IServerConnection> connection, WorkspaceInfo workspace)
    {
        connection.SetupGet(x => x.ServerVersion).Returns("1.0.0");
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSwarm(It.IsAny<CancellationToken>())).ReturnsAsync(new SwarmStatus { Server = new SwarmServer() });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Start_ConnectsEverySavedServerAtOnceAndShowsTheOneThatShowedLast()
    {
        await model.Start();

        Assert.Equal(["Work", "Home"], model.Servers.Select(server => server.Name).ToList());
        Assert.Equal(model.Servers, model.Switcher.Servers.OfType<ServerSession>());
        Assert.Same(model.Shared, model.Switcher.Servers[^1]);
        Assert.Same(model.Servers[1], model.Selected);
        Assert.Same(model.Servers[1], model.Switcher.Selected);
        Assert.All(model.Servers, server => Assert.Equal(ServerState.Connected, server.State));
        Assert.Same(model.Servers[1].Home, model.Current);
        Assert.NotNull(model.Servers[0].Home);
        Assert.Same(model.Switcher, model.Servers[1].Home!.Switcher);
    }

    [Fact]
    public async Task ChoosingAServerInTheDropdown_ShowsItsWorkspacesAndRemembersIt()
    {
        await model.Start();
        HomeViewModel work = model.Servers[0].Home!;
        HomeViewModel home = model.Servers[1].Home!;
        Assert.True(home.IsOnScreen);

        model.Switcher.Selected = model.Servers[0];

        Assert.Same(work, model.Current);
        Assert.Same(model.Servers[0], model.Selected);
        Assert.Equal((true, false), (work.IsOnScreen, home.IsOnScreen));
        Assert.Equal((true, false), (work.IsInFront, home.IsInFront));
        await WaitFor(() => store.Invocations.Any(call => call.Method.Name == nameof(ISettingsStore.Save) && call.Arguments[0] is ClientSettings { Selected: { } id } && id == first.Id));
        store.Verify(x => x.Save(It.Is<ClientSettings>(settings => settings.Selected == first.Id && settings.Servers.Count == 2), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AServerThatIsDown_ShowsTheOfflineSidebarWhileTheOthersStayConnected()
    {
        factory.Setup(x => x.Connect(second.Connection, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("refused"));

        await model.Start();

        Assert.Equal([ServerState.Connected, ServerState.Offline], model.Servers.Select(server => server.State).ToList());
        Assert.Equal(["", "Offline"], model.Servers.Select(server => server.Detail).ToList());
        OfflineViewModel offline = Assert.IsType<OfflineViewModel>(model.Current);
        Assert.Equal(("refused", true), (offline.Status, offline.CanRetry));
        Assert.Same(model.Switcher, offline.Switcher);

        model.Switcher.Selected = model.Servers[0];

        Assert.Same(model.Servers[0].Home, model.Current);
    }

    [Fact]
    public async Task RetryOnTheOfflineScreen_ConnectsTheServerAgain()
    {
        int attempts = 0;
        factory.Setup(x => x.Connect(second.Connection, It.IsAny<CancellationToken>())).Returns(() => ++attempts == 1 ? Task.FromException<IServerConnection>(new UnauthorizedAccessException("rejected")) : Task.FromResult(secondConnection.Object));
        await model.Start();
        OfflineViewModel offline = Assert.IsType<OfflineViewModel>(model.Current);
        Assert.Equal("rejected", offline.Status);

        offline.RetryCommand.Execute(null);
        await WaitFor(() => model.Current is HomeViewModel);

        Assert.Same(model.Servers[1].Home, model.Current);
        Assert.Equal(ServerState.Connected, model.Servers[1].State);
    }

    [Fact]
    public async Task AddingAServer_KeepsTheOtherConnectionsAndShowsTheNewOne()
    {
        SavedServer third = new() { Id = Guid.NewGuid(), Name = "Lab", Connection = new ConnectionSettings { Host = "lab", Port = 3, AccessKey = "c" } };
        Mock<IServerConnection> thirdConnection = new();
        Prepare(thirdConnection, new WorkspaceInfo { Id = Guid.NewGuid(), Folder = "/lab/three" });
        factory.Setup(x => x.Connect(third.Connection, It.IsAny<CancellationToken>())).ReturnsAsync(thirdConnection.Object);
        await model.Start();

        model.Switcher.AddCommand.Execute(null);
        ConnectViewModel dialog = Assert.IsType<ConnectViewModel>(model.Dialog);
        Assert.False(dialog.IsEditing);
        dialog.Name = "Lab";
        dialog.Host = "lab";
        dialog.Port = "3";
        dialog.AccessKey = "c";
        dialog.ConnectCommand.Execute(null);
        await WaitFor(() => model.Dialog is null && model.Servers.Count == 3 && model.Current is HomeViewModel home && ReferenceEquals(home, model.Servers[2].Home));

        Assert.Equal(["Work", "Home", "Lab"], model.Servers.Select(server => server.Name).ToList());
        Assert.Same(model.Servers[2], model.Selected);
        Assert.All(model.Servers, server => Assert.Equal(ServerState.Connected, server.State));
        firstConnection.Verify(x => x.DisposeAsync(), Times.Never);
        await WaitFor(() => store.Invocations.Any(call => call.Method.Name == nameof(ISettingsStore.Save) && call.Arguments[0] is ClientSettings { Servers.Count: 3 }));
        store.Verify(x => x.Save(It.Is<ClientSettings>(settings => settings.Servers.Count == 3 && settings.Servers[2].Name == "Lab" && settings.Selected == settings.Servers[2].Id), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancellingTheDialog_ClosesItWithoutChangingAnything()
    {
        await model.Start();
        model.Switcher.AddCommand.Execute(null);

        Assert.True(model.HasDialog);
        ((ConnectViewModel)model.Dialog!).CancelCommand.Execute(null);

        Assert.Null(model.Dialog);
        Assert.False(model.HasDialog);
        Assert.Equal(2, model.Servers.Count);
    }

    [Fact]
    public async Task ChangingAServer_ReplacesItsConnectionAndKeepsItsPlaceAndIdentity()
    {
        Mock<IServerConnection> changedConnection = new();
        Prepare(changedConnection, secondWorkspace);
        ConnectionSettings changed = new() { Host = "elsewhere", Port = 9, AccessKey = "z" };
        factory.Setup(x => x.Connect(changed, It.IsAny<CancellationToken>())).ReturnsAsync(changedConnection.Object);
        await model.Start();
        HomeViewModel before = model.Servers[1].Home!;

        model.Switcher.EditCommand.Execute(null);
        ConnectViewModel dialog = Assert.IsType<ConnectViewModel>(model.Dialog);
        Assert.Equal(("Home", "home"), (dialog.Name, dialog.Host));
        dialog.Name = "Cabin";
        dialog.Host = "elsewhere";
        dialog.Port = "9";
        dialog.AccessKey = "z";
        dialog.ConnectCommand.Execute(null);
        await WaitFor(() => model.Dialog is null && model.Servers[1].Home is { } home && !ReferenceEquals(home, before));

        Assert.Equal(["Work", "Cabin"], model.Servers.Select(server => server.Name).ToList());
        Assert.Equal(second.Id, model.Servers[1].Id);
        Assert.Same(model.Servers[1].Home, model.Current);
        secondConnection.Verify(x => x.DisposeAsync(), Times.Once);
        firstConnection.Verify(x => x.DisposeAsync(), Times.Never);
    }

    [Fact]
    public async Task RemovingAServer_ClosesItsConnectionAndShowsTheNextOneAndTheLastLeavesTheEmptySidebar()
    {
        await model.Start();
        model.Switcher.EditCommand.Execute(null);
        ConnectViewModel dialog = Assert.IsType<ConnectViewModel>(model.Dialog);

        dialog.RemoveCommand.Execute(null);
        dialog.ConfirmRemoveCommand.Execute(null);
        await WaitFor(() => model.Servers.Count == 1);

        Assert.Null(model.Dialog);
        Assert.Equal(["Work"], model.Switcher.Servers.OfType<ServerSession>().Select(server => server.Name).ToList());
        Assert.Same(model.Servers[0].Home, model.Current);
        secondConnection.Verify(x => x.DisposeAsync(), Times.Once);
        await WaitFor(() => store.Invocations.Any(call => call.Method.Name == nameof(ISettingsStore.Save) && call.Arguments[0] is ClientSettings { Servers.Count: 1 }));

        model.Switcher.EditCommand.Execute(null);
        ((ConnectViewModel)model.Dialog!).RemoveCommand.Execute(null);
        ((ConnectViewModel)model.Dialog!).ConfirmRemoveCommand.Execute(null);
        await WaitFor(() => model.Servers.Count == 0);

        OfflineViewModel empty = Assert.IsType<OfflineViewModel>(model.Current);
        Assert.False(empty.HasServer);
        Assert.Null(model.Selected);
        Assert.False(model.Switcher.EditCommand.CanExecute(null));
    }

    [Fact]
    public async Task Focus_ShowsTheWorkspaceOnTheServerThatHasItEvenWhenAnotherServerShows()
    {
        await model.Start();
        Assert.Same(model.Servers[1].Home, model.Current);

        await model.Focus(firstWorkspace.Id);

        Assert.Same(model.Servers[0], model.Selected);
        Assert.Same(model.Servers[0].Home, model.Current);
        Assert.Equal(firstWorkspace, model.Servers[0].Home!.Selected);
    }

    [Fact]
    public async Task Resume_ReconnectsEveryConnection()
    {
        await model.Start();

        await model.Resume();

        firstConnection.Verify(x => x.Reconnect(It.IsAny<CancellationToken>()), Times.Once);
        secondConnection.Verify(x => x.Reconnect(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AServerOfAnotherVersion_ShowsTheMismatchScreenOnlyWhileItIsTheShownOne()
    {
        secondConnection.SetupGet(x => x.ServerVersion).Returns("2.0.0");

        await model.Start();

        Assert.IsType<VersionMismatchViewModel>(model.Current);
        Assert.Null(model.Servers[1].Home);

        model.Switcher.Selected = model.Servers[0];

        Assert.Same(model.Servers[0].Home, model.Current);
    }

    [Fact]
    public async Task WorkspacesOfAConnectionThatIsReconnecting_ShowAsReconnectingInTheDropdown()
    {
        await model.Start();

        firstConnection.Raise(x => x.Lost += null);

        await WaitFor(() => model.Servers[0].Detail == "Reconnecting…");
        Assert.Equal("Reconnecting…", model.Servers[0].Detail);

        firstConnection.Raise(x => x.Reconnected += null);
        await WaitFor(() => model.Servers[0].Detail.Length == 0);

        Assert.Equal(string.Empty, model.Servers[0].Detail);
    }
}
