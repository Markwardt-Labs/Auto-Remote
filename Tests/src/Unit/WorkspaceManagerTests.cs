namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class WorkspaceManagerTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Mock<IWorkspaceStore> store = new();

    private readonly Mock<IFolderBrowser> folders = new();

    private readonly Mock<IEventHub> events = new();

    private readonly FakePrompter prompter = new();

    private readonly HostMock host;

    private readonly WorkspaceManager manager;

    public WorkspaceManagerTests()
    {
        host = new HostMock(prompter);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog());
        folders.Setup(x => x.Exists(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        manager = new WorkspaceManager(store.Object, folders.Object, events.Object, host.Object);
    }

    public void Dispose() => temp.Dispose();

    // A session needs its folder to exist, so a test's folders are made in its temporary one.
    private string At(string path)
    {
        string full = temp.Path + path;
        Directory.CreateDirectory(full);
        return full;
    }

    private async Task<string> Session(string folder, AiService service = AiService.ClaudeCode) => await host.Object.CreateSession(folder, service, null, CancellationToken.None);

    [Fact]
    public async Task Open_ReadsTheFolderAndProviderOfEachWorkspaceFromItsSession()
    {
        string first = await Session(At("/work/b"), AiService.Codex);
        string second = await Session(At("/work/a"));
        Guid group = Guid.NewGuid();
        StoredWorkspace one = new() { Id = Guid.NewGuid(), SessionId = first, GroupId = group, LinkName = "b" };
        StoredWorkspace two = new() { Id = Guid.NewGuid(), SessionId = second, LinkName = "a" };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Groups = [new WorkspaceGroup { Id = group, Name = "Work" }], Workspaces = [one, two] });

        await manager.Open("workspaces.json", CancellationToken.None);

        store.Verify(x => x.Open("workspaces.json"), Times.Once);
        WorkspaceCatalog catalog = await manager.List(CancellationToken.None);
        Assert.Equal([new WorkspaceInfo { Id = one.Id, LinkName = "b", Folder = At("/work/b"), Service = AiService.Codex, SessionId = first, GroupId = group }, new WorkspaceInfo { Id = two.Id, LinkName = "a", Folder = At("/work/a"), Service = AiService.ClaudeCode, SessionId = second }], catalog.Workspaces.Select(workspace => workspace with { LastUpdated = null }));
        Assert.All(catalog.Workspaces, workspace => Assert.NotNull(workspace.LastUpdated));
        Assert.Single(catalog.Groups);
        store.Verify(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Open_NamesTheWorkspacesThatHaveNoLinkNameAndLeavesTheNamesInUseAlone()
    {
        string first = await Session(At("/work/app"));
        string second = await Session(At("/other/app"));
        StoredWorkspace unnamed = new() { Id = Guid.NewGuid(), SessionId = first };
        StoredWorkspace also = new() { Id = Guid.NewGuid(), SessionId = second };
        StoredWorkspace lost = new() { Id = Guid.NewGuid(), SessionId = "0123456789abcdef0123456789abcdef", LinkName = "app" };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [unnamed, also, lost] });
        StoredCatalog? saved = null;
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved = catalog).Returns(Task.CompletedTask);

        await manager.Open("workspaces.json", CancellationToken.None);

        Assert.Equal(["app-2", "app-3"], (await manager.List(CancellationToken.None)).Workspaces.Select(workspace => workspace.LinkName));
        Assert.Equal(["app-2", "app-3", "app"], saved!.Workspaces.Select(workspace => workspace.LinkName));
    }

    [Fact]
    public async Task SetLinkName_ChangesTheNameAWorkspaceIsOpenedByAndAnnouncesIt()
    {
        WorkspaceInfo first = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo second = await manager.Create(At("/other/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        Assert.Equal(("app", "app-2"), (first.LinkName, second.LinkName));
        events.Invocations.Clear();

        WorkspaceInfo renamed = await manager.SetLinkName(second.Id, " web-2 ", CancellationToken.None);

        Assert.Equal("web-2", renamed.LinkName);
        Assert.Equal(["app", "web-2"], (await manager.List(CancellationToken.None)).Workspaces.Select(workspace => workspace.LinkName));
        VerifyAnnounced(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("My-App")]
    [InlineData("sw.js")]
    [InlineData("a/b")]
    [InlineData("two words")]
    [InlineData("app")]
    public async Task SetLinkName_RefusesANameNoLinkTakesOrAnotherWorkspaceHas(string name)
    {
        await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo other = await manager.Create(At("/work/other"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.SetLinkName(other.Id, name, CancellationToken.None));

        Assert.Equal("other", (await manager.Get(other.Id, CancellationToken.None)).LinkName);
    }

    [Fact]
    public async Task Open_GivesAWorkspaceAnOlderReleaseStoredWithoutASessionItsFirstOneAndStoresIt()
    {
        StoredWorkspace pending = new() { Id = Guid.NewGuid(), Folder = At("/work/old"), Service = AiService.Codex };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [pending] });
        StoredCatalog? saved = null;
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved = catalog).Returns(Task.CompletedTask);

        await manager.Open("workspaces.json", CancellationToken.None);

        WorkspaceInfo workspace = Assert.Single((await manager.List(CancellationToken.None)).Workspaces);
        Assert.Equal((pending.Id, At("/work/old"), AiService.Codex), (workspace.Id, workspace.Folder, workspace.Service));
        Assert.IsType<CodexSetup>(Assert.Single(prompter.Created));
        StoredWorkspace stored = Assert.Single(saved!.Workspaces);
        Assert.Equal((workspace.SessionId, null, null), (stored.SessionId, stored.Folder, stored.Service));
        events.Verify(x => x.Publish(It.IsAny<RemoteEvent>()), Times.Never);
    }

    [Fact]
    public async Task Open_KeepsAWorkspaceWhoseSessionIsGoneInTheFileButDoesNotListItAndKeepsItWhenSaving()
    {
        string known = await Session(At("/work/a"));
        StoredWorkspace lost = new() { Id = Guid.NewGuid(), SessionId = "0123456789abcdef0123456789abcdef" };
        StoredWorkspace kept = new() { Id = Guid.NewGuid(), SessionId = known };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [lost, kept] });
        StoredCatalog? saved = null;
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved = catalog).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);

        Assert.Equal([kept.Id], (await manager.List(CancellationToken.None)).Workspaces.Select(workspace => workspace.Id));
        await manager.CreateGroup("Work", null, CancellationToken.None);

        Assert.Equal([kept.Id, lost.Id], saved!.Workspaces.Select(workspace => workspace.Id));
    }

    [Fact]
    public async Task Open_GivesASessionAnOlderReleaseStoredWhatTheServerRunsSessionsWithAndClearsTheMark()
    {
        string session = await Session(At("/work/a"));
        StoredWorkspace stored = new() { Id = Guid.NewGuid(), SessionId = session, Adopt = true };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [stored] });
        StoredCatalog? saved = null;
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved = catalog).Returns(Task.CompletedTask);

        await manager.Open("workspaces.json", CancellationToken.None);

        host.Mock.Verify(x => x.Adopt(session, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(Assert.Single(saved!.Workspaces).Adopt);
        Assert.Single((await manager.List(CancellationToken.None)).Workspaces);
        events.Verify(x => x.Publish(It.IsAny<RemoteEvent>()), Times.Never);
    }

    [Fact]
    public async Task Open_KeepsTheMarkOfASessionThatCannotBeAdoptedYetAndStillListsTheWorkspace()
    {
        string session = await Session(At("/work/a"));
        StoredWorkspace stored = new() { Id = Guid.NewGuid(), SessionId = session, Adopt = true };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [stored] });
        host.Mock.Setup(x => x.Adopt(session, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The workspace folder does not exist."));
        StoredCatalog? saved = null;
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved = catalog).Returns(Task.CompletedTask);

        await manager.Open("workspaces.json", CancellationToken.None);
        await manager.CreateGroup("Work", null, CancellationToken.None);

        Assert.Single((await manager.List(CancellationToken.None)).Workspaces);
        Assert.True(Assert.Single(saved!.Workspaces).Adopt);
    }

    [Fact]
    public async Task Open_LeavesAPendingWorkspaceForNextTimeWhenItsSessionCannotBeMade()
    {
        StoredWorkspace pending = new() { Id = Guid.NewGuid(), Folder = At("/work/old"), Service = AiService.Local };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [pending] });
        host.Mock.Setup(x => x.CreateSession(At("/work/old"), AiService.Local, null, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("Local needs a model for every capability."));

        await manager.Open("workspaces.json", CancellationToken.None);

        Assert.Empty((await manager.List(CancellationToken.None)).Workspaces);
        store.Verify(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RequireDeletable_RefusesAFolderThatIsNeverDeletedBeforeAnythingElseOfTheWorkspaceGoes()
    {
        WorkspaceInfo created = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        folders.Setup(x => x.RequireRemovable(created.Folder)).Throws(new RequestException("This folder is too important to delete."));

        await Assert.ThrowsAsync<RequestException>(() => manager.RequireDeletable(created.Id, true, CancellationToken.None));
        await manager.RequireDeletable(created.Id, false, CancellationToken.None);
    }

    [Fact]
    public async Task Create_StoresWorkspaceNamedAfterFolder()
    {
        WorkspaceInfo created = await manager.Create(At("/work/app/"), AiService.ClaudeCode, null, null, CancellationToken.None);

        Assert.Equal(At("/work/app"), created.Folder);
        Assert.Equal("app", created.Name);
        store.Verify(x => x.Save(It.Is<StoredCatalog>(catalog => catalog.Workspaces.Count == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_MakesTheSessionThatHoldsTheFolderAndProviderAndStoresOnlyItsIdentifier()
    {
        StoredCatalog? saved = null;
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved = catalog).Returns(Task.CompletedTask);

        WorkspaceInfo created = await manager.Create(At("/work/app"), AiService.Codex, "sk-1", null, CancellationToken.None);

        CodexSetup setup = Assert.IsType<CodexSetup>(Assert.Single(prompter.Created));
        Assert.Equal((At("/work/app"), "sk-1"), (setup.WorkspacePath, setup.ApiKey));
        Assert.Equal((AiService.Codex, prompter.Sessions[0].Id), (created.Service, created.SessionId));
        StoredWorkspace stored = Assert.Single(saved!.Workspaces);
        Assert.Equal((created.Id, created.SessionId, null, null), (stored.Id, stored.SessionId, stored.Folder, stored.Service));
    }

    [Fact]
    public async Task Create_DoesNotAddTheWorkspaceWhenItsSessionCannotBeMade()
    {
        host.Mock.Setup(x => x.CreateSession(It.IsAny<string>(), It.IsAny<AiService>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The provider takes no key."));

        await Assert.ThrowsAsync<RequestException>(() => manager.Create(At("/work/app"), AiService.Local, "sk-1", null, CancellationToken.None));

        Assert.Empty((await manager.List(CancellationToken.None)).Workspaces);
        store.Verify(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_DeletesTheSessionAgainWhenTheWorkspacesCannotBeStored()
    {
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("disk full"));

        await Assert.ThrowsAsync<IOException>(() => manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None));

        Assert.Empty(prompter.Sessions);
        Assert.Empty((await manager.List(CancellationToken.None)).Workspaces);
    }

    [Fact]
    public async Task Create_RejectsMissingFolder()
    {
        folders.Setup(x => x.Exists(At("/nope"), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await Assert.ThrowsAsync<RequestException>(() => manager.Create(At("/nope"), AiService.ClaudeCode, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task Create_RejectsFolderAlreadyHostingWorkspace()
    {
        await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task List_KeepsCreationOrderAndRenameKeepsPlace()
    {
        await manager.Create(At("/work/zeta"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo alpha = await manager.Create(At("/work/Alpha"), AiService.ClaudeCode, null, null, CancellationToken.None);
        folders.Setup(x => x.Rename(At("/work/Alpha"), "omega", It.IsAny<CancellationToken>())).ReturnsAsync(At("/work/omega"));

        await manager.Rename(alpha.Id, "omega", CancellationToken.None);

        Assert.Equal(["zeta", "omega"], (await manager.List(CancellationToken.None)).Workspaces.Select(workspace => workspace.Name));
    }

    [Fact]
    public async Task Create_FilesTheWorkspaceInTheGivenGroupAndRefusesAGroupThatIsGoneBeforeMakingASession()
    {
        WorkspaceGroup group = await manager.CreateGroup("Work", null, CancellationToken.None);

        WorkspaceInfo filed = await manager.Create(At("/work/a"), AiService.ClaudeCode, null, group.Id, CancellationToken.None);
        await Assert.ThrowsAsync<RequestException>(() => manager.Create(At("/work/b"), AiService.ClaudeCode, null, Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(group.Id, filed.GroupId);
        Assert.Single(prompter.Created);
    }

    [Fact]
    public async Task List_ReadsWhenEachSessionWasLastLoadedAgainSoTheOrderFollowsTheLatestWork()
    {
        WorkspaceInfo a = await manager.Create(At("/work/a"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo b = await manager.Create(At("/work/b"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo[] before = [.. (await manager.List(CancellationToken.None)).Workspaces];

        await using (IPromptSession loaded = await prompter.Load(a.SessionId!))
        {
        }

        WorkspaceInfo[] after = [.. (await manager.List(CancellationToken.None)).Workspaces];

        Assert.All(before, workspace => Assert.NotNull(workspace.LastUpdated));
        Assert.True(after.Single(workspace => workspace.Id == a.Id).LastUpdated >= before.Single(workspace => workspace.Id == a.Id).LastUpdated);
        Assert.True(after.Single(workspace => workspace.Id == a.Id).LastUpdated >= after.Single(workspace => workspace.Id == b.Id).LastUpdated);
    }

    [Fact]
    public async Task SetOverrides_StoresTheSavedPromptsOfTheWorkspaceAndThoseItTurnedOffAndWritesNothingWhenNothingChanged()
    {
        string session = await Session(At("/work/a"));
        Guid id = Guid.NewGuid();
        Guid off = Guid.NewGuid();
        SavedPrompt old = new() { Id = Guid.NewGuid(), Name = "old", Prompt = "old prompt" };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = id, SessionId = session, LinkName = "a", SavedPrompts = [old] }] });
        List<StoredCatalog> saved = [];
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved.Add(catalog)).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);
        WorkspaceInfo opened = await manager.Get(id, CancellationToken.None);
        Assert.Equal([old], opened.SavedPrompts);
        Assert.Empty(opened.DisabledPrompts);
        SavedPrompt fresh = old with { Prompt = "new prompt" };

        WorkspaceInfo changed = await manager.SetOverrides(id, [fresh], [off], null, CancellationToken.None);
        await manager.SetOverrides(id, [fresh with { }], [off], null, CancellationToken.None);

        Assert.Equal([fresh], changed.SavedPrompts);
        Assert.Equal([off], changed.DisabledPrompts);
        StoredWorkspace stored = Assert.Single(Assert.Single(saved).Workspaces);
        Assert.Equal([fresh], stored.SavedPrompts!);
        Assert.Equal([off], stored.DisabledPrompts!);

        await manager.SetOverrides(id, [], [], null, CancellationToken.None);

        // Nothing is written for a workspace without any.
        StoredWorkspace emptied = Assert.Single(saved[^1].Workspaces);
        Assert.Equal((null, null), (emptied.SavedPrompts, emptied.DisabledPrompts));
        events.Verify(x => x.Publish(It.IsAny<RemoteEvent>()), Times.Never);
    }

    [Fact]
    public async Task SetLastRun_StoresWhatTheLastWorkWasChosenToRunWithReadsItBackAndClearsIt()
    {
        string session = await Session(At("/work/a"));
        Guid id = Guid.NewGuid();
        RunChoice earlier = new() { Model = "opus" };
        RunChoice run = new() { Model = "haiku", Effort = "low" };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = id, SessionId = session, LastRun = earlier }] });
        List<StoredCatalog> saved = [];
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved.Add(catalog)).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);
        Assert.Equal(earlier, manager.GetLastRun(id));

        await manager.SetLastRun(id, run, CancellationToken.None);

        Assert.Equal(run, manager.GetLastRun(id));
        Assert.Equal(run, Assert.Single(saved[^1].Workspaces).LastRun);

        await manager.SetLastRun(id, null, CancellationToken.None);

        Assert.Null(manager.GetLastRun(id));
        Assert.Null(Assert.Single(saved[^1].Workspaces).LastRun);
    }

    [Fact]
    public async Task ForgetOwnRun_ForgetsWhatAnEarlierReleaseKeptOnceTheSessionHoldsItAgain()
    {
        string session = await Session(At("/work/a"));
        Guid id = Guid.NewGuid();
        RunChoice own = new() { Model = "haiku", Effort = "low" };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = id, SessionId = session, OwnRun = own }] });
        List<StoredCatalog> saved = [];
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved.Add(catalog)).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);
        Assert.Equal(own, manager.GetOwnRun(id));

        // Anything else that is saved before then keeps it.
        await manager.SetLastRun(id, new RunChoice { Model = "opus" }, CancellationToken.None);
        Assert.Equal(own, Assert.Single(saved[^1].Workspaces).OwnRun);

        await manager.ForgetOwnRun(id, CancellationToken.None);

        Assert.Null(manager.GetOwnRun(id));
        Assert.Null(Assert.Single(saved[^1].Workspaces).OwnRun);
    }

    [Fact]
    public async Task SetShowWork_StoresTheChoiceWithTheWorkspaceTellsEveryClientOnceAndReadsItBackOnTheNextStart()
    {
        string session = await Session(At("/work/a"));
        Guid id = Guid.NewGuid();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = id, SessionId = session, LinkName = "a" }] });
        List<StoredCatalog> saved = [];
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved.Add(catalog)).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);
        Assert.False((await manager.Get(id, CancellationToken.None)).ShowWork);

        WorkspaceInfo shown = await manager.SetShowWork(id, true, CancellationToken.None);
        WorkspaceInfo again = await manager.SetShowWork(id, true, CancellationToken.None);

        Assert.True(shown.ShowWork);
        Assert.Equal(shown, again);
        Assert.True((await manager.Get(id, CancellationToken.None)).ShowWork);
        Assert.True(Assert.Single(Assert.Single(saved).Workspaces).ShowWork);
        events.Verify(x => x.Publish(It.Is<RemoteEvent>(remoteEvent => remoteEvent.Kind == RemoteEventKind.ShowWorkChanged && remoteEvent.WorkspaceId == id && remoteEvent.ShowWork == true)), Times.Once);
        events.Verify(x => x.Publish(It.Is<RemoteEvent>(remoteEvent => remoteEvent.Kind == RemoteEventKind.WorkspacesChanged)), Times.Never);

        WorkspaceManager restarted = new(store.Object, folders.Object, events.Object, host.Object);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved[^1]);
        await restarted.Open("workspaces.json", CancellationToken.None);
        Assert.True((await restarted.Get(id, CancellationToken.None)).ShowWork);

        WorkspaceInfo hidden = await manager.SetShowWork(id, false, CancellationToken.None);

        Assert.False(hidden.ShowWork);
        Assert.False(Assert.Single(saved[^1].Workspaces).ShowWork);
    }

    [Fact]
    public async Task SetPlanning_StoresTheModeWithTheWorkspaceTellsEveryClientOnceAndReadsItBackOnTheNextStart()
    {
        string session = await Session(At("/work/a"));
        Guid id = Guid.NewGuid();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = id, SessionId = session, LinkName = "a" }] });
        List<StoredCatalog> saved = [];
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved.Add(catalog)).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);

        WorkspaceInfo planning = await manager.SetPlanning(id, true, CancellationToken.None);
        WorkspaceInfo again = await manager.SetPlanning(id, true, CancellationToken.None);

        Assert.True(planning.IsPlanning);
        Assert.Equal(planning, again);
        Assert.True(Assert.Single(Assert.Single(saved).Workspaces).IsPlanning);
        events.Verify(x => x.Publish(It.Is<RemoteEvent>(remoteEvent => remoteEvent.Kind == RemoteEventKind.PlanningChanged && remoteEvent.WorkspaceId == id && remoteEvent.Planning == true)), Times.Once);

        WorkspaceManager restarted = new(store.Object, folders.Object, events.Object, host.Object);
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(saved[^1]);
        await restarted.Open("workspaces.json", CancellationToken.None);

        Assert.True((await restarted.Get(id, CancellationToken.None)).IsPlanning);
    }

    [Fact]
    public async Task SetShowWork_RefusesAWorkspaceThatDoesNotExist()
    {
        await manager.Open("workspaces.json", CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.SetShowWork(Guid.NewGuid(), true, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_StartsAWorkspaceWithTheChoiceOfTheEnvironmentForNewWorkspaces(bool show)
    {
        host.Mock.Setup(x => x.Get()).Returns(new AiEnvironment { NewWorkspaces = new WorkspaceDefaults { ShowWork = show } });

        WorkspaceInfo created = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        Assert.Equal(show, created.ShowWork);
        store.Verify(x => x.Save(It.Is<StoredCatalog>(catalog => catalog.Workspaces.Single().ShowWork == show), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SetOverrides_StoresTheStatusIntervalWithTheWorkspaceAndClearsIt()
    {
        string session = await Session(At("/work/a"));
        Guid id = Guid.NewGuid();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = id, SessionId = session, LinkName = "a", StatusMinutes = 15 }] });
        List<StoredCatalog> saved = [];
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved.Add(catalog)).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);
        Assert.Equal(15, (await manager.Get(id, CancellationToken.None)).StatusMinutes);

        WorkspaceInfo changed = await manager.SetOverrides(id, [], [], 4, CancellationToken.None);
        WorkspaceInfo cleared = await manager.SetOverrides(id, [], [], null, CancellationToken.None);

        Assert.Equal((4, null), (changed.StatusMinutes, cleared.StatusMinutes));
        Assert.Equal([4, null], saved.Select(catalog => Assert.Single(catalog.Workspaces).StatusMinutes));
    }

    [Fact]
    public async Task SetOverrides_RefusesAnUnknownWorkspace()
    {
        await manager.Open("workspaces.json", CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.SetOverrides(Guid.NewGuid(), [], [], null, CancellationToken.None));
    }

    [Fact]
    public async Task Move_PutsWorkspaceAtTheEndOfTheGroup()
    {
        WorkspaceGroup group = await manager.CreateGroup("Work", null, CancellationToken.None);
        WorkspaceInfo a = await manager.Create(At("/work/a"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo b = await manager.Create(At("/work/b"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo c = await manager.Create(At("/work/c"), AiService.ClaudeCode, null, null, CancellationToken.None);
        await manager.Move(c.Id, group.Id, CancellationToken.None);

        await manager.Move(a.Id, group.Id, CancellationToken.None);

        Assert.Equal(["c", "a"], await Names(group.Id));
        Assert.Equal(["b"], await Names(null));
    }

    [Fact]
    public async Task ShiftGroup_MovesAmongGroupsWithTheSameParent()
    {
        WorkspaceGroup first = await manager.CreateGroup("First", null, CancellationToken.None);
        WorkspaceGroup second = await manager.CreateGroup("Second", null, CancellationToken.None);
        WorkspaceGroup inner = await manager.CreateGroup("Inner", first.Id, CancellationToken.None);
        WorkspaceGroup third = await manager.CreateGroup("Third", null, CancellationToken.None);

        await manager.ShiftGroup(third.Id, -1, CancellationToken.None);
        await manager.ShiftGroup(first.Id, 1, CancellationToken.None);
        await manager.ShiftGroup(inner.Id, 1, CancellationToken.None);

        WorkspaceCatalog catalog = await manager.List(CancellationToken.None);
        Assert.Equal(["Third", "First", "Second"], catalog.Groups.Where(group => group.ParentId is null).Select(group => group.Name));
        Assert.Equal(["Inner"], catalog.Groups.Where(group => group.ParentId == first.Id).Select(group => group.Name));
        await Assert.ThrowsAsync<RequestException>(() => manager.ShiftGroup(Guid.NewGuid(), 1, CancellationToken.None));
    }

    [Fact]
    public async Task Rename_RenamesFolderAndUpdatesWorkspace()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/old"), AiService.ClaudeCode, null, null, CancellationToken.None);
        folders.Setup(x => x.Rename(At("/work/old"), "fresh", It.IsAny<CancellationToken>())).ReturnsAsync(At("/work/fresh"));

        WorkspaceInfo renamed = await manager.Rename(workspace.Id, "fresh", CancellationToken.None);

        Assert.Equal(workspace.Id, renamed.Id);
        Assert.Equal("fresh", renamed.Name);
        Assert.Equal("fresh", (await manager.Get(workspace.Id, CancellationToken.None)).Name);
    }

    [Fact]
    public async Task Rename_MovesTheSessionToTheRenamedFolder()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/old"), AiService.ClaudeCode, null, null, CancellationToken.None);
        folders.Setup(x => x.Rename(At("/work/old"), "fresh", It.IsAny<CancellationToken>())).ReturnsAsync(At("/work/fresh"));

        await manager.Rename(workspace.Id, "fresh", CancellationToken.None);

        host.Mock.Verify(x => x.MoveSession(workspace.SessionId!, At("/work/fresh"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Rename_PutsTheFolderBackWhenTheSessionCannotBeMoved()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/old"), AiService.ClaudeCode, null, null, CancellationToken.None);
        folders.Setup(x => x.Rename(At("/work/old"), "fresh", It.IsAny<CancellationToken>())).ReturnsAsync(At("/work/fresh"));
        host.Mock.Setup(x => x.MoveSession(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The session is in use."));

        await Assert.ThrowsAsync<RequestException>(() => manager.Rename(workspace.Id, "fresh", CancellationToken.None));

        folders.Verify(x => x.Rename(At("/work/fresh"), "old", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(At("/work/old"), (await manager.Get(workspace.Id, CancellationToken.None)).Folder);
    }

    [Fact]
    public async Task MoveToFolder_TellsTheSessionTheWorkspaceIsThereNowAndKeepsItsIdentifierPlaceAndGroup()
    {
        WorkspaceInfo first = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceInfo other = await manager.Create(At("/work/other"), AiService.ClaudeCode, null, null, CancellationToken.None);

        WorkspaceInfo moved = await manager.MoveToFolder(first.Id, At("/archive/app/"), CancellationToken.None);

        Assert.Equal((At("/archive/app"), "app", first.Id, first.SessionId), (moved.Folder, moved.Name, moved.Id, moved.SessionId));
        host.Mock.Verify(x => x.MoveSession(first.SessionId!, At("/archive/app"), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal([first.Id, other.Id], (await manager.List(CancellationToken.None)).Workspaces.Select(workspace => workspace.Id));
        Assert.Equal(At("/archive/app"), (await manager.Get(first.Id, CancellationToken.None)).Folder);
    }

    [Fact]
    public async Task MoveToFolder_StoresTheMoveAndAnnouncesIt()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        folders.Invocations.Clear();

        await manager.MoveToFolder(workspace.Id, At("/archive/app"), CancellationToken.None);

        store.Verify(x => x.Save(It.Is<StoredCatalog>(catalog => catalog.Workspaces.Single().Id == workspace.Id), It.IsAny<CancellationToken>()), Times.Exactly(2));
        VerifyAnnounced(2);
    }

    [Fact]
    public async Task MoveToFolder_ToTheFolderItIsInAlreadyChangesNothing()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        WorkspaceInfo moved = await manager.MoveToFolder(workspace.Id, At("/work/app/"), CancellationToken.None);

        Assert.Equal(workspace, moved);
        host.Mock.Verify(x => x.MoveSession(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MoveToFolder_KeepsEverythingWhenTheSessionCannotBeMoved()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        host.Mock.Setup(x => x.MoveSession(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("The session is in use."));

        await Assert.ThrowsAsync<RequestException>(() => manager.MoveToFolder(workspace.Id, At("/archive/app"), CancellationToken.None));

        Assert.Equal(At("/work/app"), (await manager.Get(workspace.Id, CancellationToken.None)).Folder);
    }

    [Fact]
    public async Task MoveToFolder_RefusesAFolderThatIsMissingOrAlreadyHostsAnotherWorkspaceOrAnUnknownWorkspace()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        await manager.Create(At("/work/other"), AiService.ClaudeCode, null, null, CancellationToken.None);
        folders.Setup(x => x.Exists(At("/nope"), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await Assert.ThrowsAsync<RequestException>(() => manager.MoveToFolder(workspace.Id, At("/nope"), CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.MoveToFolder(workspace.Id, At("/work/other"), CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.MoveToFolder(Guid.NewGuid(), At("/archive/app"), CancellationToken.None));

        host.Mock.Verify(x => x.MoveSession(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(At("/work/app"), (await manager.Get(workspace.Id, CancellationToken.None)).Folder);
    }

    [Fact]
    public async Task Rename_RejectsWhenAnotherWorkspaceLivesInsideFolder()
    {
        WorkspaceInfo outer = await manager.Create(At("/work/outer"), AiService.ClaudeCode, null, null, CancellationToken.None);
        await manager.Create(At("/work/outer/inner"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.Rename(outer.Id, "x", CancellationToken.None));
        folders.Verify(x => x.Rename(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Delete_WithFolderRemovesFolderWorkspaceAndAttachments()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await manager.Delete(workspace.Id, true, CancellationToken.None);

        folders.Verify(x => x.Delete(At("/work/app"), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(x => x.DeleteAttachments(workspace.Id), Times.Once);
        store.Verify(x => x.DeleteMessages(workspace.Id), Times.Once);
        store.Verify(x => x.DeleteInputs(workspace.Id), Times.Once);
        Assert.Empty((await manager.List(CancellationToken.None)).Workspaces);
    }

    [Fact]
    public async Task Delete_WithoutFolderKeepsFolder()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await manager.Delete(workspace.Id, false, CancellationToken.None);

        folders.Verify(x => x.Delete(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty((await manager.List(CancellationToken.None)).Workspaces);
    }

    [Fact]
    public async Task Delete_WithFolderRejectsFolderSharedWithAnotherWorkspace()
    {
        WorkspaceInfo outer = await manager.Create(At("/work/outer"), AiService.ClaudeCode, null, null, CancellationToken.None);
        await manager.Create(At("/work/outer/inner"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.Delete(outer.Id, true, CancellationToken.None));
        Assert.Equal(2, (await manager.List(CancellationToken.None)).Workspaces.Count);
    }

    [Fact]
    public async Task Create_StoresTheProviderTheWorkspaceRunsOnForGood()
    {
        WorkspaceInfo codex = await manager.Create(At("/work/codex"), AiService.Codex, null, null, CancellationToken.None);
        WorkspaceInfo local = await manager.Create(At("/work/local"), AiService.Local, null, null, CancellationToken.None);

        Assert.Equal((AiService.Codex, AiService.Local), (codex.Service, local.Service));
        Assert.Equal(AiService.Codex, (await manager.Get(codex.Id, CancellationToken.None)).Service);
    }

    [Fact]
    public async Task NewWorkspace_StartsOnClaudeCode()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        Assert.Equal(AiService.ClaudeCode, workspace.Service);
        Assert.Matches("^[0-9a-f]{32}$", workspace.SessionId);
    }

    [Fact]
    public async Task AttachSession_StoresIt()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        string attached = Guid.NewGuid().ToString("N");

        await manager.AttachSession(workspace.Id, attached, CancellationToken.None);

        Assert.Equal(attached, (await manager.Get(workspace.Id, CancellationToken.None)).SessionId);
    }

    [Fact]
    public async Task Groups_CreateRenameAndListInCreationOrder()
    {
        WorkspaceGroup zeta = await manager.CreateGroup(" Zeta ", null, CancellationToken.None);
        await manager.CreateGroup("alpha", null, CancellationToken.None);
        await manager.RenameGroup(zeta.Id, "Omega", CancellationToken.None);

        Assert.Equal(["Omega", "alpha"], (await manager.List(CancellationToken.None)).Groups.Select(group => group.Name));
    }

    [Fact]
    public async Task Groups_RejectEmptyAndDuplicateNames()
    {
        WorkspaceGroup group = await manager.CreateGroup("Work", null, CancellationToken.None);
        WorkspaceGroup other = await manager.CreateGroup("Play", null, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.CreateGroup("  ", null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.CreateGroup("work", null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.RenameGroup(other.Id, "WORK", CancellationToken.None));
        Assert.Equal("Work", (await manager.RenameGroup(group.Id, "Work", CancellationToken.None)).Name);
    }

    [Fact]
    public async Task Groups_NestAndOnlyNeedUniqueNamesAmongSiblings()
    {
        WorkspaceGroup work = await manager.CreateGroup("Work", null, CancellationToken.None);
        WorkspaceGroup play = await manager.CreateGroup("Play", null, CancellationToken.None);
        WorkspaceGroup inner = await manager.CreateGroup("Play", work.Id, CancellationToken.None);

        Assert.Equal(work.Id, inner.ParentId);
        await Assert.ThrowsAsync<RequestException>(() => manager.CreateGroup("play", work.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.CreateGroup("x", Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.MoveGroup(inner.Id, null, CancellationToken.None));
        Assert.Equal(play.Id, (await manager.MoveGroup(inner.Id, play.Id, CancellationToken.None)).ParentId);
    }

    [Fact]
    public async Task MoveGroup_RefusesItselfAndItsDescendants()
    {
        WorkspaceGroup outer = await manager.CreateGroup("Outer", null, CancellationToken.None);
        WorkspaceGroup inner = await manager.CreateGroup("Inner", outer.Id, CancellationToken.None);
        WorkspaceGroup deepest = await manager.CreateGroup("Deepest", inner.Id, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.MoveGroup(outer.Id, outer.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.MoveGroup(outer.Id, deepest.Id, CancellationToken.None));
        Assert.Null((await manager.MoveGroup(deepest.Id, null, CancellationToken.None)).ParentId);
    }

    [Fact]
    public async Task Move_PutsWorkspaceInGroupAndBackOut()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceGroup group = await manager.CreateGroup("Work", null, CancellationToken.None);

        Assert.Equal(group.Id, (await manager.Move(workspace.Id, group.Id, CancellationToken.None)).GroupId);
        Assert.Null((await manager.Move(workspace.Id, null, CancellationToken.None)).GroupId);
    }

    [Fact]
    public async Task Move_RejectsUnknownGroup()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => manager.Move(workspace.Id, Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task DeleteGroup_KeepsItsWorkspacesAndMovesThemOut()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceGroup group = await manager.CreateGroup("Work", null, CancellationToken.None);
        await manager.Move(workspace.Id, group.Id, CancellationToken.None);

        await manager.DeleteGroup(group.Id, CancellationToken.None);

        WorkspaceCatalog catalog = await manager.List(CancellationToken.None);
        Assert.Empty(catalog.Groups);
        Assert.Null(Assert.Single(catalog.Workspaces).GroupId);
        folders.Verify(x => x.Delete(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteGroup_MovesItsContentsIntoItsParent()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceGroup outer = await manager.CreateGroup("Outer", null, CancellationToken.None);
        WorkspaceGroup middle = await manager.CreateGroup("Middle", outer.Id, CancellationToken.None);
        WorkspaceGroup inner = await manager.CreateGroup("Inner", middle.Id, CancellationToken.None);
        await manager.Move(workspace.Id, middle.Id, CancellationToken.None);

        await manager.DeleteGroup(middle.Id, CancellationToken.None);

        WorkspaceCatalog catalog = await manager.List(CancellationToken.None);
        Assert.Equal(outer.Id, catalog.Groups.Single(group => group.Id == inner.Id).ParentId);
        Assert.Equal(outer.Id, Assert.Single(catalog.Workspaces).GroupId);
    }

    [Fact]
    public async Task Groups_ThrowForUnknownGroup()
    {
        await Assert.ThrowsAsync<RequestException>(() => manager.RenameGroup(Guid.NewGuid(), "x", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.DeleteGroup(Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.MoveGroup(Guid.NewGuid(), null, CancellationToken.None));
    }

    [Fact]
    public async Task Get_ThrowsForUnknownWorkspace() => await Assert.ThrowsAsync<RequestException>(() => manager.Get(Guid.NewGuid(), CancellationToken.None));

    private async Task<IReadOnlyList<string>> Names(Guid? groupId) => [.. (await manager.List(CancellationToken.None)).Workspaces.Where(workspace => workspace.GroupId == groupId).Select(workspace => workspace.Name)];

    private void VerifyAnnounced(int times) => events.Verify(x => x.Publish(It.Is<RemoteEvent>(remoteEvent => remoteEvent.Kind == RemoteEventKind.WorkspacesChanged && remoteEvent.WorkspaceId == Guid.Empty)), Times.Exactly(times));

    [Fact]
    public async Task EveryChangeToTheWorkspacesOrGroupsIsAnnouncedToTheClients()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);
        WorkspaceGroup group = await manager.CreateGroup("Work", null, CancellationToken.None);
        VerifyAnnounced(2);

        await manager.Move(workspace.Id, group.Id, CancellationToken.None);
        await manager.RenameGroup(group.Id, "Play", CancellationToken.None);
        await manager.ShiftGroup(group.Id, 1, CancellationToken.None);
        VerifyAnnounced(5);

        await manager.DeleteGroup(group.Id, CancellationToken.None);
        await manager.Delete(workspace.Id, false, CancellationToken.None);
        VerifyAnnounced(7);
    }

    [Fact]
    public async Task AttachingASessionIsNotAnnouncedAndARefusalIsNot()
    {
        WorkspaceInfo workspace = await manager.Create(At("/work/app"), AiService.ClaudeCode, null, null, CancellationToken.None);

        await manager.AttachSession(workspace.Id, Guid.NewGuid().ToString("N"), CancellationToken.None);
        await Assert.ThrowsAsync<RequestException>(() => manager.CreateGroup("  ", null, CancellationToken.None));

        VerifyAnnounced(1);
    }

    [Fact]
    public async Task SetCommitIdentity_IsKeptForTheWorkspaceAndRefusesHalfOfOne()
    {
        string session = await Session(At("/work/a"));
        StoredWorkspace stored = new() { Id = Guid.NewGuid(), SessionId = session };
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new StoredCatalog { Workspaces = [stored] });
        StoredCatalog? saved = null;
        store.Setup(x => x.Save(It.IsAny<StoredCatalog>(), It.IsAny<CancellationToken>())).Callback<StoredCatalog, CancellationToken>((catalog, _) => saved = catalog).Returns(Task.CompletedTask);
        await manager.Open("workspaces.json", CancellationToken.None);
        Assert.Null(manager.OwnerAt(At("/work/a")));

        await manager.SetCommitIdentity(stored.Id, " Boss ", "boss@example.com", CancellationToken.None);

        Assert.Equal(new GitPerson("Boss", "boss@example.com"), manager.OwnerAt(At("/work/a")));
        Assert.Equal(("Boss", "boss@example.com"), (saved!.Workspaces[0].CommitName, saved.Workspaces[0].CommitEmail));
        await Assert.ThrowsAsync<RequestException>(() => manager.SetCommitIdentity(stored.Id, "Boss", " ", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.SetCommitIdentity(stored.Id, "Boss <x>", "boss@example.com", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => manager.SetCommitIdentity(stored.Id, "Boss", "boss", CancellationToken.None));
        await manager.SetCommitIdentity(stored.Id, string.Empty, string.Empty, CancellationToken.None);
        Assert.Null(manager.OwnerAt(At("/work/a")));
        Assert.Null(manager.OwnerAt(At("/work/a")));
    }
}
