namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class NewWorkspaceViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly FolderListing home = new()
    {
        Path = "/home/me",
        Parent = "/home",
        Folders = [new FolderEntry { Name = "code", Path = "/home/me/code" }],
    };

    private readonly Guid group = Guid.NewGuid();

    public NewWorkspaceViewModelTests()
    {
        connection.Setup(x => x.ListFolders(null, It.IsAny<CancellationToken>())).ReturnsAsync(home);
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [new WorkspaceGroup { Id = group, Name = "Work" }], Workspaces = [] });
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { DefaultService = AiService.Codex });
    }

    private async Task<NewWorkspaceViewModel> Opened()
    {
        NewWorkspaceViewModel model = new(connection.Object);
        await model.Open();
        return model;
    }

    private void Choose(NewWorkspaceViewModel model, string source) => model.ChooseSourceCommand.Execute(source);

    private async Task<WorkspaceInfo?> Submitted(NewWorkspaceViewModel model)
    {
        WorkspaceInfo? raised = null;
        model.Created += workspace => raised = workspace;

        model.SubmitCommand.Execute(null);

        for (int attempt = 0; attempt < 100 && raised is null; attempt++)
        {
            await Task.Delay(10);
        }

        return raised;
    }

    [Theory]
    [InlineData(true, null, true, false)]
    [InlineData(false, null, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, true, true)]
    public async Task Tracking_StartsAsTheServerHasNewWorkspacesAndIsSentOnlyWhenChosenOtherwise(bool standard, bool? chosen, bool shown, bool sends)
    {
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { NewWorkspaces = new WorkspaceDefaults { IsTracked = standard } });
        WorkspaceInfo made = new() { Id = Guid.NewGuid(), Folder = "/home/me/app", IsTracked = standard };
        connection.Setup(x => x.CreateFolder("/home/me", "app", It.IsAny<CancellationToken>())).ReturnsAsync(new FolderListing { Path = "/home/me/app", Folders = [] });
        connection.Setup(x => x.CreateWorkspace("/home/me/app", It.IsAny<AiService>(), null, null, It.IsAny<CancellationToken>())).ReturnsAsync(made);
        connection.Setup(x => x.SetTracking(made.Id, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, bool enabled, CancellationToken _) => made with { IsTracked = enabled });
        NewWorkspaceViewModel model = await Opened();
        model.Name = "app";

        if (chosen is { } wanted)
        {
            model.IsTracked = wanted;
        }

        Assert.Equal(shown, model.IsTracked);
        Assert.Equal(shown, (await Submitted(model))?.IsTracked);
        connection.Verify(x => x.SetTracking(made.Id, shown, It.IsAny<CancellationToken>()), sends ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task Open_StartsOnANewFolderInTheDefaultFolderWhichNeedsAName()
    {
        NewWorkspaceViewModel model = await Opened();

        Assert.Equal((true, true, "Create In", "Create Workspace"), (model.IsNewFolder, model.TakesName, model.LocationLabel, model.SubmitText));
        Assert.Equal(home.Folders, model.Browser.Folders);
        Assert.False(model.SubmitCommand.CanExecute(null));
        Assert.False(model.HasTarget);

        model.Name = " app ";

        Assert.True(model.SubmitCommand.CanExecute(null));
        Assert.Equal("/home/me/app", model.Target);
    }

    [Fact]
    public void Cancel_RaisesCancelled()
    {
        NewWorkspaceViewModel model = new(connection.Object);
        bool cancelled = false;
        model.Cancelled += () => cancelled = true;

        model.CancelCommand.Execute(null);

        Assert.True(cancelled);
    }

    [Fact]
    public async Task EachSource_NamesWhatTheBrowserPicksAndWhereTheWorkspaceWillBe()
    {
        NewWorkspaceViewModel model = await Opened();

        Choose(model, "ExistingFolder");

        Assert.Equal((true, false, "Folder", "/home/me", true), (model.IsExistingFolder, model.TakesName, model.LocationLabel, model.Target, model.SubmitCommand.CanExecute(null)));

        Choose(model, "Repository");

        Assert.Equal((true, true, "Clone Into", "Clone Repository", string.Empty, false), (model.IsRepository, model.TakesName, model.LocationLabel, model.SubmitText, model.Target, model.SubmitCommand.CanExecute(null)));

        model.Url = "git@host:owner/project.git";

        Assert.Equal(("project", "/home/me/project", true), (model.NamePlaceholder, model.Target, model.SubmitCommand.CanExecute(null)));

        model.Name = "mine";

        Assert.Equal("/home/me/mine", model.Target);
    }

    [Fact]
    public async Task Open_SelectsTheDefaultProviderOfTheEnvironment()
    {
        NewWorkspaceViewModel model = await Opened();

        Assert.Equal(AiService.Codex, model.Provider.Service);
        Assert.Equal(["Claude Code", "OpenAI Codex", "GitHub Copilot", "Local"], model.Provider.Services.Select(choice => choice.Name));
    }

    [Fact]
    public async Task Open_KeepsTheFirstProviderWhenTheEnvironmentCannotBeRead()
    {
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("offline"));

        NewWorkspaceViewModel model = await Opened();

        Assert.Equal(AiService.ClaudeCode, model.Provider.Service);
    }

    [Fact]
    public async Task NewFolder_IsMadeAndTheWorkspaceStartedInItWithTheChosenProviderKeyAndGroup()
    {
        WorkspaceInfo created = new() { Id = Guid.NewGuid(), Folder = "/home/me/app", Service = AiService.Codex, GroupId = group };
        connection.Setup(x => x.CreateFolder("/home/me", "app", It.IsAny<CancellationToken>())).ReturnsAsync(new FolderListing { Path = "/home/me/app", Parent = "/home/me", Folders = [] });
        connection.Setup(x => x.CreateWorkspace("/home/me/app", AiService.Codex, "sk-1", group, It.IsAny<CancellationToken>())).ReturnsAsync(created);
        NewWorkspaceViewModel model = await Opened();
        Assert.Equal(["Top level", "Work"], model.Group.Choices.Select(choice => choice.Name));
        model.Group.Selected = model.Group.Choices[1];
        model.Provider.ApiKey = " sk-1 ";
        model.Name = "app";

        Assert.Equal(created, await Submitted(model));
    }

    [Fact]
    public async Task NewFolder_ThatWasMadeButGotNoWorkspaceIsThenTheExistingFolderToTryAgainIn()
    {
        FolderListing made = new() { Path = "/home/me/app", Parent = "/home/me", Folders = [] };
        connection.Setup(x => x.CreateFolder("/home/me", "app", It.IsAny<CancellationToken>())).ReturnsAsync(made);
        connection.Setup(x => x.ListFolders("/home/me/app", It.IsAny<CancellationToken>())).ReturnsAsync(made);
        connection.Setup(x => x.CreateWorkspace("/home/me/app", AiService.Codex, null, null, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("No."));
        NewWorkspaceViewModel model = await Opened();
        model.Name = "app";

        Assert.Null(await Submitted(model));

        Assert.Equal((true, "/home/me/app", "No.", true), (model.IsExistingFolder, model.Target, model.Error, model.SubmitCommand.CanExecute(null)));
    }

    [Fact]
    public async Task NewFolder_ThatCannotBeMadeSaysWhyAndStartsNoWorkspace()
    {
        connection.Setup(x => x.CreateFolder("/home/me", "code", It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("'code' already exists."));
        NewWorkspaceViewModel model = await Opened();
        model.Name = "code";

        Assert.Null(await Submitted(model));

        Assert.Equal((true, "'code' already exists."), (model.IsNewFolder, model.Error));
        connection.Verify(x => x.CreateWorkspace(It.IsAny<string>(), It.IsAny<AiService?>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Isolated_IsCreatedInOneRequestSoThatNothingIsLeftWithoutIt()
    {
        WorkspaceInfo created = new() { Id = Guid.NewGuid(), Folder = "/work", IsIsolated = true };
        connection.Setup(x => x.CreateIsolatedWorkspace("/home/me", AiService.Codex, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(created);
        NewWorkspaceViewModel model = await Opened();
        Choose(model, "ExistingFolder");
        model.IsIsolated = true;

        Assert.Equal(created, await Submitted(model));
        connection.Verify(x => x.CreateWorkspace(It.IsAny<string>(), It.IsAny<AiService?>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExistingFolder_GetsTheWorkspaceWithoutAnyFolderBeingMade()
    {
        WorkspaceInfo created = new() { Id = Guid.NewGuid(), Folder = "/home/me" };
        connection.Setup(x => x.CreateWorkspace("/home/me", AiService.Codex, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(created);
        NewWorkspaceViewModel model = await Opened();
        Choose(model, "ExistingFolder");

        Assert.Equal(created, await Submitted(model));
        connection.Verify(x => x.CreateFolder(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(" mine ", "mine")]
    public async Task Repository_IsClonedIntoTheFolderShownAndNamedAsTypedIfAtAll(string typed, string? name)
    {
        WorkspaceInfo created = new() { Id = Guid.NewGuid(), Folder = "/home/me/app", Service = AiService.Codex };
        connection.Setup(x => x.CloneWorkspace("https://x/app.git", "/home/me", name, AiService.Codex, "sk-9", null, It.IsAny<CancellationToken>())).ReturnsAsync(created);
        NewWorkspaceViewModel model = await Opened();
        Choose(model, "Repository");
        model.Provider.ApiKey = "sk-9";
        model.Url = " https://x/app.git ";
        model.Name = typed;

        Assert.Equal(created, await Submitted(model));
    }

    [Fact]
    public async Task Repository_ShowsThatItIsCloningAndKeepsItsChoiceUntilDone()
    {
        TaskCompletionSource<WorkspaceInfo> cloning = new();
        connection.Setup(x => x.CloneWorkspace("https://x/app.git", "/home/me", null, AiService.Codex, null, null, It.IsAny<CancellationToken>())).Returns(cloning.Task);
        NewWorkspaceViewModel model = await Opened();
        Choose(model, "Repository");
        model.Url = "https://x/app.git";

        model.SubmitCommand.Execute(null);
        Choose(model, "NewFolder");

        Assert.Equal((true, true, false), (model.IsCloning, model.IsRepository, model.SubmitCommand.CanExecute(null)));

        cloning.SetException(new RemoteException("not found"));
        await Task.Delay(20);

        Assert.Equal((false, "not found", true), (model.IsCloning, model.Error, model.SubmitCommand.CanExecute(null)));
    }

    [Fact]
    public async Task NewFolderBoxOfTheBrowser_ClosesOnceAnotherFolderShows()
    {
        connection.Setup(x => x.CreateFolder("/home/me", "repos", It.IsAny<CancellationToken>())).ReturnsAsync(new FolderListing { Path = "/home/me/repos", Parent = "/home/me", Folders = [] });
        NewWorkspaceViewModel model = await Opened();
        Choose(model, "Repository");
        model.ToggleNewFolderCommand.Execute(null);
        Assert.True(model.IsAddingFolder);
        model.Browser.NewFolderName = "repos";

        model.Browser.CreateFolderCommand.Execute(null);
        await Task.Delay(20);

        Assert.Equal((false, "/home/me/repos"), (model.IsAddingFolder, model.Browser.CurrentPath));
    }

    [Fact]
    public async Task Provider_OffersNoKeyFieldForLocalModelsAndSendsNoKeyForThem()
    {
        NewWorkspaceViewModel model = await Opened();
        model.Provider.ApiKey = "sk-1";

        model.Provider.SelectedService = model.Provider.Services.Single(choice => choice.Service == AiService.Local);

        Assert.False(model.Provider.TakesApiKey);
        Assert.Null(model.Provider.Key);
        model.Provider.SelectedService = model.Provider.Services.Single(choice => choice.Service == AiService.ClaudeCode);
        Assert.True(model.Provider.TakesApiKey);
        Assert.Equal("sk-1", model.Provider.Key);
    }

    [Fact]
    public async Task Provider_SendsNoKeyWhenItIsBlank()
    {
        NewWorkspaceViewModel model = await Opened();
        model.Provider.ApiKey = "   ";

        Assert.Null(model.Provider.Key);
    }
}
