namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class MainViewModelTests : IDisposable
{
    private readonly Mock<IAppInfo> info = new();

    private readonly Mock<IServerConnection.IFactory> factory = new();

    private readonly Mock<ISettingsStore> store = new();

    private readonly Mock<IServerConnection> connection = new();

    private readonly ConnectionSettings saved = new() { Host = "box", Port = 5, AccessKey = "k" };

    private readonly MainViewModel model;

    public MainViewModelTests()
    {
        info.SetupGet(x => x.Name).Returns("Auto Remote");
        info.SetupGet(x => x.Version).Returns("1.0.0");
        connection.SetupGet(x => x.ServerVersion).Returns("1.0.0");
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });
        model = new MainViewModel(info.Object, factory.Object, store.Object);
    }

    // A server that never answers is tried again long after its test ended. The mock rethrows one exception, whose stack trace grows with every throw, and keeps every attempt, which took gigabytes, so the attempts end with the test.
    public void Dispose() => factory.Setup(x => x.Connect(It.IsAny<ConnectionSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new UnauthorizedAccessException("The test has ended."));

    [Fact]
    public async Task Start_WithoutASavedServer_OnlyOpensTheConnectScreenWhichCannotBeCancelled()
    {
        await model.Start();

        Assert.Null(model.Current);
        Assert.True(model.IsConnectOpen);
        Assert.False(Assert.IsType<ConnectViewModel>(model.Connect).CanCancel);
        factory.Verify(x => x.Connect(It.IsAny<ConnectionSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Start_WithSavedSettings_ConnectsStraightToWorkspaces()
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);

        await model.Start();

        Assert.IsType<HomeViewModel>(model.Current);
    }

    [Fact]
    public async Task TheMainScreenIsToldWhetherItShowsAndWhetherTheAppIsInFront()
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment());
        // As when the app is started and left before it is connected.
        model.IsInFront = false;
        await model.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(model.Current);
        Assert.Equal((true, false), (home.IsOnScreen, home.IsInFront));

        model.IsInFront = true;
        Assert.True(home.IsInFront);

        home.EnvironmentCommand.Execute(null);
        EnvironmentViewModel environment = Assert.IsType<EnvironmentViewModel>(model.Current);
        Assert.False(home.IsOnScreen);

        environment.CloseCommand.Execute(null);
        await WaitFor(() => model.Current == home);

        Assert.True(home.IsOnScreen);
    }

    [Fact]
    public async Task OnlyTheScreenThatShowsReadsTheResourcesOfTheServer()
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment());
        await model.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(model.Current);
        Assert.True(home.Resources.IsOnScreen);

        home.EnvironmentCommand.Execute(null);

        EnvironmentViewModel environment = Assert.IsType<EnvironmentViewModel>(model.Current);
        Assert.False(home.Resources.IsOnScreen);
        Assert.True(environment.Resources.IsOnScreen);

        environment.CloseCommand.Execute(null);
        await WaitFor(() => model.Current == home);

        Assert.True(home.Resources.IsOnScreen);
        Assert.False(environment.Resources.IsOnScreen);
    }

    [Fact]
    public async Task Start_WhenSavedServerUnreachable_ShowsTheOfflineScreenWithTheError()
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("timed out"));

        await model.Start();

        OfflineViewModel offline = Assert.IsType<OfflineViewModel>(model.Current);
        Assert.Equal("timed out", offline.Status);
        Assert.Null(model.Connect);
    }

    private MainViewModel Retrying() => new(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, null, null, TimeSpan.FromMilliseconds(20));

    [Fact]
    public async Task Start_WhenTheSavedServerIsStillRestarting_OpensByItselfOnceItAnswers()
    {
        int attempts = 0;
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).Returns(() => ++attempts < 3 ? Task.FromException<IServerConnection>(new IOException("refused")) : Task.FromResult(connection.Object));
        MainViewModel retrying = Retrying();

        await retrying.Start();
        Assert.IsType<OfflineViewModel>(retrying.Current);
        await WaitFor(() => retrying.Current is HomeViewModel);

        Assert.IsType<HomeViewModel>(retrying.Current);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task Start_StopsRetryingWhenTheKeyIsRejected()
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        int attempts = 0;
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).Returns(() => ++attempts == 1 ? Task.FromException<IServerConnection>(new IOException("refused")) : Task.FromException<IServerConnection>(new UnauthorizedAccessException("rejected")));
        MainViewModel rejected = Retrying();

        await rejected.Start();
        await WaitFor(() => attempts >= 2);
        await Task.Delay(150);

        Assert.Equal(2, attempts);
        Assert.IsType<OfflineViewModel>(rejected.Current);
    }

    private MainViewModel Restarted(DateTime updateStart, TimeSpan wait)
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        store.Setup(x => x.LoadUpdateStart(It.IsAny<CancellationToken>())).ReturnsAsync(updateStart);
        return new MainViewModel(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, null, null, TimeSpan.FromMilliseconds(20), wait);
    }

    [Fact]
    public async Task Start_AfterAnUpdateRestartedTheClient_StaysOnTheUpdatingScreenUntilTheServerAnswers()
    {
        int attempts = 0;
        bool answers = false;
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).Returns(() =>
        {
            attempts++;
            return Volatile.Read(ref answers) ? Task.FromResult(connection.Object) : Task.FromException<IServerConnection>(new IOException("refused"));
        });
        MainViewModel restarted = Restarted(DateTime.UtcNow, TimeSpan.FromMinutes(10));

        await restarted.Start();

        Assert.IsType<UpdateWaitViewModel>(restarted.Current);
        await WaitFor(() => attempts >= 3);
        Assert.IsType<UpdateWaitViewModel>(restarted.Current);
        Volatile.Write(ref answers, true);
        await WaitFor(() => restarted.Current is HomeViewModel);

        store.Verify(x => x.SaveUpdateStart(null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Start_AfterAnUpdateRestartedTheClient_ShowsTheConnectScreenWithTheErrorOnceTheWaitIsOver()
    {
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("refused"));
        MainViewModel restarted = Restarted(DateTime.UtcNow, TimeSpan.FromMilliseconds(150));

        await restarted.Start();
        await WaitFor(() => restarted.Current is OfflineViewModel);

        Assert.Equal("refused", Assert.IsType<OfflineViewModel>(restarted.Current).Status);
        store.Verify(x => x.SaveUpdateStart(null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Start_WhenTheUpdateWasMoreThanTheWaitAgo_ShowsTheConnectScreenAtOnce()
    {
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("refused"));
        MainViewModel restarted = Restarted(DateTime.UtcNow - TimeSpan.FromMinutes(11), TimeSpan.FromMinutes(10));

        await restarted.Start();

        Assert.IsType<OfflineViewModel>(restarted.Current);
        store.Verify(x => x.SaveUpdateStart(null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Start_AfterAnUpdateRestartedTheClient_LeavesTheUpdatingScreenWhenTheKeyIsRejectedOrTheUserClosesIt()
    {
        int attempts = 0;
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).Returns(() => ++attempts == 1 ? Task.FromException<IServerConnection>(new IOException("refused")) : Task.FromException<IServerConnection>(new UnauthorizedAccessException("rejected")));
        MainViewModel rejected = Restarted(DateTime.UtcNow, TimeSpan.FromMinutes(10));

        await rejected.Start();
        await WaitFor(() => rejected.Current is OfflineViewModel);

        Assert.Equal("rejected", Assert.IsType<OfflineViewModel>(rejected.Current).Status);

        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("refused"));
        MainViewModel closing = Restarted(DateTime.UtcNow, TimeSpan.FromMinutes(10));
        await closing.Start();
        UpdateWaitViewModel waiting = Assert.IsType<UpdateWaitViewModel>(closing.Current);

        waiting.CloseCommand.Execute(null);
        await WaitFor(() => closing.Current is OfflineViewModel);

        Assert.Equal("refused", Assert.IsType<OfflineViewModel>(closing.Current).Status);
    }

    [Fact]
    public async Task ThePressedLocalButton_SavesALocalConnectionWithoutTheKeyAndOpensTheWorkspaces()
    {
        ConnectionSettings local = new() { Host = "127.0.0.1", Port = 5000, AccessKey = string.Empty, Local = true };
        Mock<ILocalServers> locals = new();
        locals.Setup(x => x.Find(It.IsAny<CancellationToken>())).ReturnsAsync([new LocalServer { Port = 5000, Version = "1.0.0" }]);
        factory.Setup(x => x.Connect(local, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        MainViewModel main = new(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, null, null, null, null, locals.Object);

        await main.Start();
        ConnectViewModel connect = Assert.IsType<ConnectViewModel>(main.Connect);
        await WaitFor(() => connect.HasLocalServers);
        connect.LocalServers[0].Command.Execute(null);
        await WaitFor(() => main.Current is HomeViewModel);

        Assert.IsType<HomeViewModel>(main.Current);
        Assert.Null(main.Connect);
        store.Verify(x => x.Save(local, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Start_WithASavedLocalConnectionConnectsWithItAgainAndKeepsRetryingWhileTheServerIsNotThere()
    {
        ConnectionSettings local = new() { Host = "127.0.0.1", Port = 5000, AccessKey = string.Empty, Local = true };
        int attempts = 0;
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(local);
        factory.Setup(x => x.Connect(local, It.IsAny<CancellationToken>())).Returns(() => ++attempts < 3 ? Task.FromException<IServerConnection>(new IOException("No local server on port 5000 was found.")) : Task.FromResult(connection.Object));
        MainViewModel retrying = Retrying();

        await retrying.Start();
        Assert.IsType<OfflineViewModel>(retrying.Current);
        await WaitFor(() => retrying.Current is HomeViewModel);

        Assert.IsType<HomeViewModel>(retrying.Current);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task Start_WithASavedLocalConnectionTheAccountIsNoLongerAllowedToUseDoesNotRetry()
    {
        ConnectionSettings local = new() { Host = "127.0.0.1", Port = 5000, AccessKey = string.Empty, Local = true };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(local);
        factory.Setup(x => x.Connect(local, It.IsAny<CancellationToken>())).ThrowsAsync(new UnauthorizedAccessException("not in localUsers"));

        MainViewModel denied = Retrying();
        await denied.Start();
        await Task.Delay(150);

        Assert.Equal("not in localUsers", Assert.IsType<OfflineViewModel>(denied.Current).Status);
        factory.Verify(x => x.Connect(local, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReplacingTheConnectScreen_StopsItsSearchForLocalServers()
    {
        Mock<ILocalServers> locals = new();
        locals.Setup(x => x.Find(It.IsAny<CancellationToken>())).ReturnsAsync([new LocalServer { Port = 5000, Version = "1.0.0" }]);
        ConnectionSettings local = new() { Host = "127.0.0.1", Port = 5000, AccessKey = string.Empty, Local = true };
        factory.Setup(x => x.Connect(local, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        MainViewModel main = new(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, null, null, TimeSpan.FromMilliseconds(20), null, locals.Object);
        await main.Start();
        ConnectViewModel connect = Assert.IsType<ConnectViewModel>(main.Connect);
        await WaitFor(() => locals.Invocations.Count > 2 && connect.HasLocalServers);

        connect.LocalServers[0].Command.Execute(null);
        await WaitFor(() => main.Current is HomeViewModel);
        await Task.Delay(100);
        int searches = locals.Invocations.Count;
        await Task.Delay(150);

        Assert.Equal(searches, locals.Invocations.Count);
    }

    [Fact]
    public async Task Start_WhenUnauthorizedAtFirstDoesNotRetry()
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ThrowsAsync(new UnauthorizedAccessException("rejected"));

        await Retrying().Start();
        await Task.Delay(150);

        factory.Verify(x => x.Connect(saved, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("2.0.0")]
    [InlineData(null)]
    public async Task Start_WhenTheServerRunsAnotherVersion_ShowsOnlyTheMismatchScreen(string? serverVersion)
    {
        connection.SetupGet(x => x.ServerVersion).Returns(serverVersion);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);

        await model.Start();

        VersionMismatchViewModel mismatch = Assert.IsType<VersionMismatchViewModel>(model.Current);
        Assert.Contains("1.0.0", mismatch.Message);
        connection.Verify(x => x.ListWorkspaces(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Connecting_ToAServerOfAnotherVersion_ShowsTheMismatchScreen()
    {
        connection.SetupGet(x => x.ServerVersion).Returns("2.0.0");
        factory.Setup(x => x.Connect(It.IsAny<ConnectionSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();
        ConnectViewModel connect = Assert.IsType<ConnectViewModel>(model.Connect);
        connect.Host = "box";
        connect.AccessKey = "k";

        connect.ConnectCommand.Execute(null);
        await WaitFor(() => model.Current is VersionMismatchViewModel);

        Assert.IsType<VersionMismatchViewModel>(model.Current);
    }

    [Fact]
    public async Task MismatchScreen_ChangeServerOpensTheConnectScreenAndKeepsTheConnection()
    {
        connection.SetupGet(x => x.ServerVersion).Returns("2.0.0");
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();

        Assert.IsType<VersionMismatchViewModel>(model.Current).ChangeServerCommand.Execute(null);
        await WaitFor(() => model.Connect is not null);

        Assert.Equal(("box", true), (model.Connect!.Host, model.Connect.CanCancel));
        Assert.IsType<VersionMismatchViewModel>(model.Current);
        connection.Verify(x => x.DisposeAsync(), Times.Never);
    }

    private readonly WorkspaceInfo elsewhere = new() { Id = Guid.NewGuid(), Folder = "/else/two" };

    private Mock<IServerConnection> Elsewhere()
    {
        Mock<IServerConnection> other = new();
        other.SetupGet(x => x.ServerVersion).Returns("1.0.0");
        other.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [elsewhere] });
        factory.Setup(x => x.Connect(new ConnectionSettings { Host = "elsewhere", Port = 9, AccessKey = "z" }, It.IsAny<CancellationToken>())).ReturnsAsync(other.Object);
        return other;
    }

    private void ConnectElsewhere()
    {
        ConnectViewModel connect = model.Connect!;
        connect.Host = "elsewhere";
        connect.Port = "9";
        connect.AccessKey = "z";
        connect.ConnectCommand.Execute(null);
    }

    [Fact]
    public async Task ChangingTheServer_KeepsTheOldConnectionUntilTheNewOneIsOpenAndSavesIt()
    {
        Mock<IServerConnection> other = Elsewhere();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();
        HomeViewModel before = Assert.IsType<HomeViewModel>(model.Current);

        before.ChangeServerCommand.Execute(null);

        Assert.Equal(("box", "5", "k"), (model.Connect!.Host, model.Connect.Port, model.Connect.AccessKey));
        Assert.Same(before, model.Current);
        connection.Verify(x => x.DisposeAsync(), Times.Never);

        ConnectElsewhere();
        await WaitFor(() => model.Current is HomeViewModel { Entries.Count: 1 } home && home != before);

        Assert.Null(model.Connect);
        Assert.Equal(elsewhere, Assert.IsType<HomeViewModel>(model.Current).Entries[0].Workspace);
        connection.Verify(x => x.DisposeAsync(), Times.Once);
        other.Verify(x => x.DisposeAsync(), Times.Never);
        store.Verify(x => x.Save(new ConnectionSettings { Host = "elsewhere", Port = 9, AccessKey = "z" }, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancellingTheConnectScreen_ChangesNothing()
    {
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(model.Current);
        home.ChangeServerCommand.Execute(null);

        model.Connect!.CancelCommand.Execute(null);

        Assert.False(model.IsConnectOpen);
        Assert.Same(home, model.Current);
        connection.Verify(x => x.DisposeAsync(), Times.Never);
        store.Verify(x => x.Save(It.IsAny<ConnectionSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OfflineScreen_RetriesAndOffersAnotherServer()
    {
        int attempts = 0;
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).Returns(() => ++attempts < 3 ? Task.FromException<IServerConnection>(new UnauthorizedAccessException($"rejected {attempts}")) : Task.FromResult(connection.Object));
        await model.Start();
        OfflineViewModel offline = Assert.IsType<OfflineViewModel>(model.Current);
        Assert.Equal(("rejected 1", true), (offline.Status, offline.CanRetry));

        offline.RetryCommand.Execute(null);
        await WaitFor(() => offline.Status == "rejected 2");
        offline.ChangeServerCommand.Execute(null);

        Assert.Equal("box", model.Connect!.Host);

        model.Connect.CancelCommand.Execute(null);
        offline.RetryCommand.Execute(null);
        await WaitFor(() => model.Current is HomeViewModel);

        Assert.IsType<HomeViewModel>(model.Current);
    }

    [Fact]
    public async Task AServerChosenWhileTheSavedOneIsStillConnecting_IsNotReplacedByIt()
    {
        TaskCompletionSource<IServerConnection> slow = new();
        Elsewhere();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).Returns(slow.Task);
        Task starting = model.Start();
        Assert.IsType<OfflineViewModel>(model.Current).ChangeServerCommand.Execute(null);
        ConnectElsewhere();
        await WaitFor(() => model.Current is HomeViewModel);
        object? shown = model.Current;

        slow.SetResult(connection.Object);
        await starting;

        Assert.Same(shown, model.Current);
        connection.Verify(x => x.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task Resume_ReconnectsTheConnectionAndNothingWithoutOne()
    {
        await model.Resume();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();

        await model.Resume();

        connection.Verify(x => x.Reconnect(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Reconnecting_ToAServerThatNowMatches_LeavesTheMismatchScreen()
    {
        string? version = "2.0.0";
        connection.SetupGet(x => x.ServerVersion).Returns(() => version);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();
        Assert.IsType<VersionMismatchViewModel>(model.Current);

        version = "1.0.0";
        connection.Raise(x => x.Reconnected += null);
        await WaitFor(() => model.Current is HomeViewModel);

        Assert.IsType<HomeViewModel>(model.Current);
    }

    [Fact]
    public async Task Reconnecting_ToAServerOfAnotherVersion_ReplacesTheWorkspacesWithTheMismatchScreen()
    {
        string? version = "1.0.0";
        connection.SetupGet(x => x.ServerVersion).Returns(() => version);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();
        Assert.IsType<HomeViewModel>(model.Current);

        version = "1.1.0";
        connection.Raise(x => x.Reconnected += null);
        await WaitFor(() => model.Current is VersionMismatchViewModel);

        Assert.IsType<VersionMismatchViewModel>(model.Current);
    }

    private readonly Mock<IReleaseFeed> feed = new();

    private readonly Mock<IClientUpdater> updater = new();

    private MainViewModel Updating(string clientVersion, string? serverVersion)
    {
        info.SetupGet(x => x.Version).Returns(clientVersion);
        connection.SetupGet(x => x.ServerVersion).Returns(() => currentServerVersion ?? serverVersion);
        feed.Setup(x => x.Latest(It.IsAny<CancellationToken>())).ReturnsAsync(new ReleaseInfo { Version = new AppVersion { Major = 1, Minor = 1, Patch = 0 }, Assets = [] });
        updater.SetupGet(x => x.IsSupported).Returns(true);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        return new MainViewModel(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, feed.Object, updater.Object);
    }

    private string? currentServerVersion;

    [Fact]
    public async Task ConfirmingAnUpdate_ShowsTheUpdatingScreenWhileTheClientIsDownloadedAndComesBackOnClose()
    {
        MainViewModel updating = Updating("1.0.0", "1.0.0");
        TaskCompletionSource gate = new();
        updater.Setup(x => x.Install(It.IsAny<ReleaseInfo>(), It.IsAny<IProgress<double>>(), It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>())).Returns(gate.Task);
        await updating.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(updating.Current);
        await WaitFor(() => home.Update!.IsAvailable);

        home.Update!.BeginCommand.Execute(null);
        Assert.Same(home, updating.Current);
        home.Update.ConfirmCommand.Execute(null);
        await WaitFor(() => updating.Current is UpdateViewModel);

        Assert.Same(home.Update, updating.Current);
        Assert.Equal("Auto Remote", updating.WindowTitle);

        gate.SetResult();
        await WaitFor(() => home.Update.Phase == UpdatePhase.Finished);

        Assert.Same(home.Update, updating.Current);

        home.Update.CloseCommand.Execute(null);

        Assert.Same(home, updating.Current);
    }

    [Fact]
    public async Task Focus_DuringAnUpdate_LeavesTheUpdatingScreenInPlaceAndWaits()
    {
        MainViewModel updating = Updating("1.0.0", "1.0.0");
        TaskCompletionSource gate = new();
        updater.Setup(x => x.Install(It.IsAny<ReleaseInfo>(), It.IsAny<IProgress<double>>(), It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>())).Returns(gate.Task);
        await updating.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(updating.Current);
        await WaitFor(() => home.Update!.IsAvailable);
        home.Update!.BeginCommand.Execute(null);
        home.Update.ConfirmCommand.Execute(null);
        await WaitFor(() => updating.Current is UpdateViewModel);

        await updating.Focus(Guid.NewGuid());

        Assert.Same(home.Update, updating.Current);
        gate.SetResult();
    }

    [Fact]
    public async Task AFailedUpdate_LeavesTheUpdatingScreenAndShowsTheErrorInTheConfirmation()
    {
        MainViewModel updating = Updating("1.0.0", "1.0.0");
        updater.Setup(x => x.Install(It.IsAny<ReleaseInfo>(), It.IsAny<IProgress<double>>(), It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("disk full"));
        await updating.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(updating.Current);
        await WaitFor(() => home.Update!.IsAvailable);
        home.Update!.BeginCommand.Execute(null);

        home.Update.ConfirmCommand.Execute(null);
        await WaitFor(() => home.Update.HasError);

        Assert.Same(home, updating.Current);
        Assert.True(home.Update.IsOpen);
        Assert.Equal("disk full", home.Update.Error);
    }

    [Fact]
    public async Task AServerUpdate_ShowsTheUpdatingScreenUntilTheServerIsBackAndThenTheScreenItCameFrom()
    {
        MainViewModel updating = Updating("1.1.0", "1.0.0");
        await updating.Start();
        VersionMismatchViewModel mismatch = Assert.IsType<VersionMismatchViewModel>(updating.Current);
        await WaitFor(() => mismatch.Update.IsAvailable);
        mismatch.Update.BeginCommand.Execute(null);

        mismatch.Update.ConfirmCommand.Execute(null);
        await WaitFor(() => updating.Current is UpdateViewModel && mismatch.Update.Phase == UpdatePhase.Waiting);

        Assert.Same(mismatch.Update, updating.Current);
        connection.Verify(x => x.UpdateServer(It.IsAny<CancellationToken>()), Times.Once);

        currentServerVersion = "1.1.0";
        connection.Raise(x => x.Reconnected += null);
        await WaitFor(() => updating.Current is HomeViewModel);

        Assert.IsType<HomeViewModel>(updating.Current);
    }

    [Fact]
    public async Task AServerUpdate_ThatTheServerDoesNotComeBackFrom_EndsOnTheConnectScreenWithTheFailureAfterTheWait()
    {
        MainViewModel unused = Updating("1.1.0", "1.0.0");
        MainViewModel updating = new(info.Object, factory.Object, store.Object, ClientLayout.Tabs, null, null, null, null, null, null, feed.Object, updater.Object, TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(200));
        await updating.Start();
        VersionMismatchViewModel mismatch = Assert.IsType<VersionMismatchViewModel>(updating.Current);
        await WaitFor(() => mismatch.Update.IsAvailable);
        mismatch.Update.BeginCommand.Execute(null);

        mismatch.Update.ConfirmCommand.Execute(null);
        await WaitFor(() => updating.Current is UpdateViewModel);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("The server is down."));
        await Task.Delay(100);

        Assert.IsType<UpdateViewModel>(updating.Current);
        await WaitFor(() => updating.Current is OfflineViewModel);
        await Task.Delay(100);

        Assert.Equal("The server did not come back after the update.", Assert.IsType<OfflineViewModel>(updating.Current).Status);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task WindowTitle_FollowsTheOpenWorkspaceAndFallsBackToTheAppName()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/acme" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        List<string?> raised = [];
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await model.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(model.Current);
        Assert.Equal("Auto Remote", model.WindowTitle);

        home.Selected = workspace;

        Assert.Equal("acme", model.WindowTitle);
        Assert.Contains(nameof(MainViewModel.WindowTitle), raised);
    }

    [Fact]
    public async Task Focus_OpensTheWorkspaceOnceTheAppConnectsWhenItWasAskedBeforehand()
    {
        WorkspaceInfo wanted = new() { Id = Guid.NewGuid(), Folder = "/work/wanted" };
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/other" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [other, wanted] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);

        await model.Focus(wanted.Id);
        await model.Start();

        Assert.Equal(wanted, Assert.IsType<HomeViewModel>(model.Current).Selected);
    }

    [Fact]
    public async Task Focus_SwitchesAnAlreadyOpenAppToTheWorkspaceEvenFromAnotherScreen()
    {
        WorkspaceInfo first = new() { Id = Guid.NewGuid(), Folder = "/work/first" };
        WorkspaceInfo second = new() { Id = Guid.NewGuid(), Folder = "/work/second" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [first, second] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(model.Current);
        home.NewWorkspaceCommand.Execute(null);
        Assert.IsNotType<HomeViewModel>(model.Current);

        home.ChangeServerCommand.Execute(null);

        await model.Focus(second.Id);

        Assert.Null(model.Connect);
        Assert.Same(home, model.Current);
        Assert.Equal(second, home.Selected);
    }

    [Fact]
    public async Task MovingAWorkspace_ShowsTheMoveScreenAndComesBackToTheMovedWorkspaceOrToTheHomeWhenCancelled()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        WorkspaceInfo moved = workspace with { Folder = "/archive/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.ListFolders(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new FolderListing { Path = "/work", Parent = "/", Folders = [] });
        connection.Setup(x => x.MoveWorkspaceToFolder(workspace.Id, "/work", It.IsAny<CancellationToken>())).Callback(() => connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [moved] })).ReturnsAsync(moved);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        factory.Setup(x => x.Connect(saved, It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        await model.Start();
        HomeViewModel home = Assert.IsType<HomeViewModel>(model.Current);
        await home.Start(workspace.Id);

        home.MoveWorkspaceToFolderCommand.Execute(null);
        MoveWorkspaceViewModel moving = Assert.IsType<MoveWorkspaceViewModel>(model.Current);
        moving.CancelCommand.Execute(null);

        Assert.Same(home, model.Current);
        home.MoveWorkspaceToFolderCommand.Execute(null);
        moving = Assert.IsType<MoveWorkspaceViewModel>(model.Current);
        await moving.Open();
        moving.MoveCommand.Execute(null);
        for (int attempt = 0; attempt < 500 && model.Current is not HomeViewModel; attempt++)
        {
            await Task.Delay(20);
        }

        HomeViewModel after = Assert.IsType<HomeViewModel>(model.Current);
        for (int attempt = 0; attempt < 500 && after.Selected?.Folder != "/archive/app"; attempt++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(moved, after.Selected);
    }
}
