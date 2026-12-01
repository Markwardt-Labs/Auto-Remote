namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class EnvironmentViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly List<AiEnvironment> saved = [];

    private AiEnvironment Current => new()
    {
        DefaultService = AiService.Codex,
        ClaudeCommand = "claude",
        ClaudeConfigFolder = "/home/me/.claude-work",
        HasClaudeApiKey = true,
        CodexCommand = "codex",
        LocalCommand = "opencode",
        LocalServer = "http://localhost:11434/v1",
        LocalModels = new CapabilityNames { Fast = "small", Balanced = "mid", Strong = "big", Max = "huge" },
        LocalContexts = new CapabilityContexts { Fast = 8192, Max = 65536 },
        ImageGeneration = ImageGenerationKind.Local,
        LocalImageServer = "http://localhost:7860",
        LocalImageModels = new CapabilityNames { Fast = "a", Balanced = "b", Strong = "c", Max = "d" },
        NewWorkspaces = new WorkspaceDefaults { Capability = AiCapability.Strong, Effort = AiEffort.Low, IsSandboxed = true, IsWebAllowed = false, IsImageGenerationAllowed = true, Instructions = "be brief" },
        SavedPrompts = [new SavedPrompt { Id = new Guid("22222222-2222-2222-2222-222222222222"), Name = "Check", Prompt = "check everything" }, new SavedPrompt { Id = new Guid("33333333-3333-3333-3333-333333333333"), Name = "Write", Prompt = "write more" }]
    };

    private SwarmStatus swarm = new() { Server = new SwarmServer { Name = "here", Fingerprint = "AAAA-BBBB" } };

    public EnvironmentViewModelTests()
    {
        connection.Setup(x => x.GetSwarm(It.IsAny<CancellationToken>())).ReturnsAsync(() => swarm);
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private bool closed;

    private EnvironmentViewModel Open(AiEnvironment? environment = null)
    {
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(environment ?? Current);
        connection.Setup(x => x.SetAiEnvironment(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>())).ReturnsAsync((AiEnvironment given, CancellationToken _) =>
        {
            saved.Add(given);
            return given with { ClaudeApiKey = null, CodexApiKey = null, OpenAiApiKey = null, HasClaudeApiKey = !string.IsNullOrEmpty(given.ClaudeApiKey) || (environment ?? Current).HasClaudeApiKey && given.ClaudeApiKey != string.Empty };
        });
        EnvironmentViewModel model = new(connection.Object);
        model.Closed += () => closed = true;
        return model;
    }

    [Fact]
    public async Task Closing_SendsTheEditsOfTheSwarmSectionAndStaysOpenWhileOneIsRefused()
    {
        connection.Setup(x => x.SetSwarm(It.IsAny<SwarmServer>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The server needs a name."));
        using EnvironmentViewModel model = Open();
        await model.Load();
        Assert.Equal("here", model.Swarm.ServerName);
        model.Swarm.ServerName = " ";

        model.CloseCommand.Execute(null);

        Assert.False(closed);
        Assert.Equal("The server needs a name.", model.Swarm.Error);
        connection.Setup(x => x.SetSwarm(It.IsAny<SwarmServer>(), It.IsAny<CancellationToken>())).ReturnsAsync((SwarmServer server, CancellationToken _) => swarm = swarm with { Server = server });
        model.Swarm.ServerName = "box";

        model.CloseCommand.Execute(null);

        Assert.True(closed);
        Assert.Equal("box", swarm.Server.Name);
        Assert.Empty(saved);
    }

    [Fact]
    public async Task Dispose_StopsFollowingTheSwarm()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        connection.Invocations.Clear();

        model.Dispose();
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.SwarmChanged, WorkspaceId = Guid.Empty });

        connection.Verify(x => x.GetSwarm(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Load_ShowsEverythingTheEnvironmentHolds()
    {
        EnvironmentViewModel model = Open();

        await model.Load();

        Assert.Equal(AiService.Codex, model.SelectedDefault.Service);
        Assert.Equal(("claude", "/home/me/.claude-work", true), (model.ClaudeCommand, model.ClaudeConfigFolder, model.HasClaudeApiKey));
        Assert.Equal(string.Empty, model.ClaudeApiKey);
        Assert.Equal(("opencode", "http://localhost:11434/v1"), (model.LocalCommand, model.LocalServer));
        Assert.Equal(["small", "mid", "big", "huge"], model.LocalRows.Select(row => row.Model));
        Assert.Equal([8192m, null, null, 65536m], model.LocalRows.Select(row => row.Context));
        Assert.Equal(ImageGenerationKind.Local, model.SelectedImage.Value);
        Assert.True(model.UsesLocalImages);
        Assert.False(model.UsesOpenAi);
        Assert.Equal(["a", "b", "c", "d"], model.ImageRows.Select(row => row.Model));
    }

    [Fact]
    public async Task TheOllamaSettingsAreShownEditedAndSentWhileTheNoteOfTheServerIsOnlyShown()
    {
        EnvironmentViewModel model = Open(Current with { OllamaCommand = "/opt/ollama", LocalOptimizeContext = true, LocalServerNote = "Ollama already runs outside Auto Remote." });

        await model.Load();

        Assert.Equal(("/opt/ollama", true, true, "Ollama already runs outside Auto Remote."), (model.OllamaCommand, model.LocalOptimizeContext, model.HasLocalServerNote, model.LocalServerNote));

        model.LocalOptimizeContext = false;
        model.OllamaCommand = " ollama ";
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        AiEnvironment sent = Assert.Single(saved);
        Assert.Equal(("ollama", false, null), (sent.OllamaCommand, sent.LocalOptimizeContext, sent.LocalServerNote));
    }

    [Fact]
    public async Task Load_ShowsWhatNewWorkspacesStartWith()
    {
        EnvironmentViewModel model = Open();

        await model.Load();

        Assert.Equal((AiCapability.Strong, AiEffort.Low), (model.NewCapability.Value, model.NewEffort.Value));
        Assert.Equal((true, false, true, "be brief"), (model.NewIsSandboxed, model.NewIsWebAllowed, model.NewIsImageGenerationAllowed, model.NewInstructions));
        Assert.Equal(["Fast", "Balanced", "Strong", "Max"], model.Capabilities.Select(choice => choice.Name));
        Assert.Equal(["Low", "Medium", "High", "Max"], model.Efforts.Select(choice => choice.Name));
    }

    [Fact]
    public async Task Close_SendsTheEditedNewWorkspaceDefaultsWithBlankInstructionsAsEmpty()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.NewCapability = model.Capabilities.Single(choice => choice.Value == AiCapability.Max);
        model.NewEffort = model.Efforts.Single(choice => choice.Value == AiEffort.High);
        model.NewIsSandboxed = false;
        model.NewIsWebAllowed = true;
        model.NewIsImageGenerationAllowed = false;
        model.NewInstructions = "   ";

        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal(new WorkspaceDefaults { Capability = AiCapability.Max, Effort = AiEffort.High, IsSandboxed = false, IsWebAllowed = true, IsImageGenerationAllowed = false, Instructions = string.Empty }, saved[0].NewWorkspaces);
    }

    [Fact]
    public async Task TheChoiceToShowTheWorkOfTheAiInNewWorkspacesIsLoadedEditedAndSent()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        Assert.False(model.NewShowWork);

        model.NewShowWork = true;
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.True(saved[0].NewWorkspaces.ShowWork);
    }

    [Fact]
    public void Update_IsOnlyThereWhenTheScreenWasGivenAnUpdateSystem()
    {
        Mock<IAppInfo> info = new();
        info.SetupGet(x => x.Version).Returns("1.0.0");
        using UpdateViewModel update = new(info.Object, connection.Object, null, null);

        Assert.Null(new EnvironmentViewModel(connection.Object).Update);
        Assert.Same(update, new EnvironmentViewModel(connection.Object, update).Update);
    }

    [Fact]
    public async Task StatusInterval_IsReadFromTheEnvironmentAndSentClampedWhenTheSettingsClose()
    {
        EnvironmentViewModel model = Open(Current with { StatusMinutes = 8 });
        await model.Load();
        Assert.Equal(8m, model.StatusMinutes);

        model.StatusMinutes = 5000;
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal(1440, saved[0].StatusMinutes);

        EnvironmentViewModel blank = Open(Current with { StatusMinutes = 8 });
        await blank.Load();
        blank.StatusMinutes = null;
        blank.CloseCommand.Execute(null);
        await Until(() => saved.Count == 2);

        Assert.Equal(5, saved[1].StatusMinutes);
    }

    [Fact]
    public async Task MaxWindowLimits_AreReadPerProviderAndSentClampedToOneToHundredWithOneDecimalWhenTheSettingsClose()
    {
        EnvironmentViewModel model = Open(Current with { ClaudeMaxWindowPercent = 80, CodexMaxWindowPercent = 85 });
        await model.Load();
        Assert.Equal((80m, 85m), (model.ClaudeMaxWindowPercent, model.CodexMaxWindowPercent));

        model.ClaudeMaxWindowPercent = 250;
        model.CodexMaxWindowPercent = null;
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal((100d, 95d), (saved[0].ClaudeMaxWindowPercent, saved[0].CodexMaxWindowPercent));

        EnvironmentViewModel fine = Open(Current with { ClaudeMaxWindowPercent = 80 });
        await fine.Load();
        fine.ClaudeMaxWindowPercent = 92.46m;
        fine.CloseCommand.Execute(null);
        await Until(() => saved.Count == 2);
        Assert.Equal(92.5d, saved[1].ClaudeMaxWindowPercent);
    }

    [Fact]
    public async Task SavedPrompts_AreReadFromTheEnvironmentAndSentAsEditedWhenTheSettingsClose()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        Assert.Equal([("Check", "check everything"), ("Write", "write more")], model.SavedPrompts.Rows.Select(row => (row.Name, row.Prompt)));

        model.SavedPrompts.Rows[0].Prompt = "  check it twice  ";
        model.SavedPrompts.Rows[1].DeleteCommand.Execute(null);
        model.SavedPrompts.AddCommand.Execute(null);
        model.SavedPrompts.Rows[1].Name = "Ship";
        model.SavedPrompts.Rows[1].Prompt = "ship it";
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal([("Check", "check it twice"), ("Ship", "ship it")], saved[0].SavedPrompts.Select(prompt => (prompt.Name, prompt.Prompt)));
        Assert.Equal(new Guid("22222222-2222-2222-2222-222222222222"), saved[0].SavedPrompts[0].Id);
    }

    [Fact]
    public async Task SavedPrompts_LeftAsTheyAreSendNothing()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        int closed = 0;
        model.Closed += () => closed++;
        model.SavedPrompts.Rows[0].IsExpanded = true;
        model.SavedPrompts.AddCommand.Execute(null);

        model.CloseCommand.Execute(null);
        await Until(() => closed == 1);

        Assert.Empty(saved);
    }

    [Fact]
    public async Task Close_KeepsTheNewWorkspaceDefaultsTheServerGivesBack()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.NewInstructions = "  changed  ";

        model.CloseCommand.Execute(null);
        await Until(() => closed);

        Assert.Equal("changed", saved[0].NewWorkspaces.Instructions);
        Assert.Equal("changed", model.NewInstructions);
    }

    [Fact]
    public async Task Close_SendsTheEditedValuesAndNoKeyThatWasNotTyped()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.SelectedDefault = model.Services.Single(choice => choice.Service == AiService.Local);
        model.ClaudeCommand = " /opt/claude ";
        model.LocalRows[0].Model = "tiny";
        model.LocalRows[0].Context = 4096;

        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        AiEnvironment sent = saved[0];
        Assert.Equal(AiService.Local, sent.DefaultService);
        Assert.Equal("/opt/claude", sent.ClaudeCommand);
        Assert.Null(sent.ClaudeApiKey);
        Assert.Null(sent.CodexApiKey);
        Assert.Equal("/home/me/.claude-work", sent.ClaudeConfigFolder);
        Assert.Null(sent.CodexConfigFolder);
        Assert.Equal(new CapabilityNames { Fast = "tiny", Balanced = "mid", Strong = "big", Max = "huge" }, sent.LocalModels);
        Assert.Equal(new CapabilityContexts { Fast = 4096, Max = 65536 }, sent.LocalContexts);
        await Until(() => closed);
    }

    [Fact]
    public async Task Close_SendsATypedKeyAndAnEmptyOneToRemoveAKeyThatIsSet()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.CodexApiKey = " sk-codex ";
        model.ClearClaudeApiKey = true;
        model.ClaudeApiKey = "ignored";

        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal("sk-codex", saved[0].CodexApiKey);
        Assert.Equal(string.Empty, saved[0].ClaudeApiKey);
        Assert.Null(saved[0].OpenAiApiKey);
    }

    [Fact]
    public async Task Close_SendsNoContextsWhenNoneIsSet()
    {
        EnvironmentViewModel model = Open(Current with { LocalContexts = null });
        await model.Load();
        model.ClaudeCommand = "claude2";

        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Null(saved[0].LocalContexts);
    }

    [Fact]
    public async Task Close_ClearsTheTypedKeysOnceTheServerHasThem()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.CodexApiKey = "sk-codex";

        model.CloseCommand.Execute(null);
        await Until(() => closed);

        Assert.Equal(string.Empty, model.CodexApiKey);
        Assert.False(model.ClearClaudeApiKey);
        Assert.True(closed);
    }

    [Fact]
    public async Task Close_ShowsWhyTheServerRefusedTheEnvironment()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        connection.Setup(x => x.SetAiEnvironment(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("Local image generation needs a checkpoint for every capability."));
        model.SelectedImage = model.ImageKinds.Single(choice => choice.Value == ImageGenerationKind.OpenAi);

        model.CloseCommand.Execute(null);
        await Until(() => model.HasError);

        Assert.Equal("Local image generation needs a checkpoint for every capability.", model.Error);
        Assert.False(model.HasNotice);
        Assert.False(closed);
    }

    [Fact]
    public async Task Switching_TheImageServiceShowsItsOwnFields()
    {
        EnvironmentViewModel model = Open(Current with { ImageGeneration = ImageGenerationKind.None });
        await model.Load();

        Assert.False(model.UsesOpenAi || model.UsesLocalImages);
        model.SelectedImage = model.ImageKinds.Single(choice => choice.Value == ImageGenerationKind.OpenAi);
        Assert.True(model.UsesOpenAi);
        Assert.False(model.UsesLocalImages);
    }

    [Fact]
    public async Task RefreshLocalModels_AsksTheServerAddressOnScreenAndOffersWhatItFinds()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.LocalServer = " http://other:1234/v1 ";
        connection.Setup(x => x.ListLocalModels("http://other:1234/v1", It.IsAny<CancellationToken>())).ReturnsAsync(["gemma", "qwen"]);

        model.RefreshLocalModelsCommand.Execute(null);
        await Until(() => model.LocalModelNames.Count == 2);

        Assert.Equal(["gemma", "qwen"], model.LocalModelNames);
        Assert.Equal("Found 2 models.", model.Notice);
    }

    [Fact]
    public async Task RefreshLocalModels_SaysSoWhenTheServerOffersNone()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        connection.Setup(x => x.ListLocalModels(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        model.RefreshLocalModelsCommand.Execute(null);
        await Until(() => model.HasNotice);

        Assert.Equal("The server offers no models.", model.Notice);
    }

    [Fact]
    public async Task RefreshLocalModels_ShowsWhyTheServerCouldNotBeReached()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        connection.Setup(x => x.ListLocalModels(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The model server could not be reached."));

        model.RefreshLocalModelsCommand.Execute(null);
        await Until(() => model.HasError);

        Assert.Equal("The model server could not be reached.", model.Error);
        Assert.Empty(model.LocalModelNames);
    }

    [Fact]
    public async Task RefreshImageModels_AsksTheImageServerAddressOnScreenAndOffersWhatItFinds()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.LocalImageServer = "http://gpu:7860";
        connection.Setup(x => x.ListImageModels("http://gpu:7860", It.IsAny<CancellationToken>())).ReturnsAsync(["sdxl"]);

        model.RefreshImageModelsCommand.Execute(null);
        await Until(() => model.ImageModelNames.Count == 1);

        Assert.Equal(["sdxl"], model.ImageModelNames);
        Assert.Equal("Found 1 checkpoint.", model.Notice);
    }

    [Fact]
    public async Task Close_WithoutChangesSendsNothingAndCloses()
    {
        EnvironmentViewModel model = Open();
        await model.Load();

        model.CloseCommand.Execute(null);
        await Until(() => closed);

        connection.Verify(x => x.SetAiEnvironment(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Close_WithEditsThatWereUndoneSendsNothing()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.ClaudeCommand = "other";
        model.ClaudeCommand = "claude";

        model.CloseCommand.Execute(null);
        await Until(() => closed);

        connection.Verify(x => x.SetAiEnvironment(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Close_BeforeTheEnvironmentWasReadOnlyClosesSoNothingIsOverwritten()
    {
        EnvironmentViewModel model = Open();

        model.CloseCommand.Execute(null);
        await Until(() => closed);

        connection.Verify(x => x.SetAiEnvironment(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Close_StaysOpenWhenTheServerRefusesAndClosesOnceTheEditIsFixed()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.ClaudeCommand = " ";
        connection.Setup(x => x.SetAiEnvironment(It.Is<AiEnvironment>(sent => sent.ClaudeCommand.Length == 0), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The command of Claude Code is empty."));

        model.CloseCommand.Execute(null);
        await Until(() => model.HasError);
        Assert.False(closed);

        await Until(() => model.CloseCommand.CanExecute(null));
        model.ClaudeCommand = "claude2";
        model.CloseCommand.Execute(null);
        await Until(() => closed);

        Assert.False(model.HasError);
        Assert.Equal("claude2", saved.Single().ClaudeCommand);
    }

    [Fact]
    public async Task SwitchingOptimizeContextWithoutAControllableServiceOpensNoDialog()
    {
        EnvironmentViewModel model = Open();
        await model.Load();

        model.LocalOptimizeContext = true;

        Assert.False(model.IsServiceDialogOpen);
        Assert.False(model.OllamaServiceControl);
    }

    [Fact]
    public async Task SwitchingOptimizeContextOnAControllableServiceAsksForThePasswordTheServerNeeds()
    {
        EnvironmentViewModel model = Open(Current with { OllamaServiceControl = true, OllamaServiceNeedsPassword = true });
        await model.Load();

        model.LocalOptimizeContext = true;

        Assert.True(model.IsServiceDialogOpen);
        Assert.True(model.NeedsServicePassword);
        Assert.Equal(("Optimize and Restart", "Optimize Ollama context?"), (model.ServiceConfirm, model.ServiceTitle));
        Assert.Contains("password", model.ServiceText);

        model.CancelServiceCommand.Execute(null);

        Assert.False(model.IsServiceDialogOpen);
        Assert.False(model.LocalOptimizeContext);
        connection.Verify(x => x.ConfigureOllamaService(It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ConfirmingSendsThePasswordAppliesTheSettingAndKeepsOtherEditsUnsaved()
    {
        EnvironmentViewModel model = Open(Current with { OllamaServiceControl = true, OllamaServiceNeedsPassword = true });
        await model.Load();
        model.ClaudeCommand = "claude2";
        model.LocalOptimizeContext = true;
        model.ServicePassword = "hunter2";
        connection.Setup(x => x.ConfigureOllamaService(true, "hunter2", It.IsAny<CancellationToken>())).ReturnsAsync(Current with { OllamaServiceControl = true, OllamaServiceNeedsPassword = false, LocalOptimizeContext = true, LocalServerNote = "Configured." });

        model.ConfirmServiceCommand.Execute(null);
        await Until(() => !model.IsServiceDialogOpen);

        Assert.Equal(("", true, "claude2", "Configured."), (model.ServicePassword, model.LocalOptimizeContext, model.ClaudeCommand, model.LocalServerNote));
        Assert.False(model.NeedsServicePassword);
        Assert.Empty(saved);

        model.CloseCommand.Execute(null);
        await Until(() => closed);

        Assert.Equal(("claude2", true), (saved.Single().ClaudeCommand, saved.Single().LocalOptimizeContext));
    }

    [Fact]
    public async Task ConfirmingWithoutAPasswordNeededSendsNone()
    {
        EnvironmentViewModel model = Open(Current with { OllamaServiceControl = true, LocalOptimizeContext = true });
        await model.Load();
        model.LocalOptimizeContext = false;
        model.ServicePassword = "stray";
        connection.Setup(x => x.ConfigureOllamaService(false, null, It.IsAny<CancellationToken>())).ReturnsAsync(Current with { OllamaServiceControl = true });

        model.ConfirmServiceCommand.Execute(null);
        await Until(() => !model.IsServiceDialogOpen);

        Assert.Equal(("Restore and Restart", false), (model.ServiceConfirm, model.LocalOptimizeContext));
        connection.Verify(x => x.ConfigureOllamaService(false, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AWrongPasswordIsShownInTheDialogWhichStaysOpenWithTheFieldCleared()
    {
        EnvironmentViewModel model = Open(Current with { OllamaServiceControl = true, OllamaServiceNeedsPassword = true });
        await model.Load();
        model.LocalOptimizeContext = true;
        model.ServicePassword = "bad";
        connection.Setup(x => x.ConfigureOllamaService(true, "bad", It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The password was not accepted."));

        model.ConfirmServiceCommand.Execute(null);
        await Until(() => model.HasServiceError);

        Assert.Equal("The password was not accepted.", model.ServiceError);
        Assert.True(model.IsServiceDialogOpen);
        Assert.Equal(string.Empty, model.ServicePassword);
        Assert.False(model.HasError);
    }
}
