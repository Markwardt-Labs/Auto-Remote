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
        ImageGeneration = ImageGenerationKind.Local,
        LocalImageServer = "http://localhost:7860",
        LocalImageModels = new ImageModelNames { Fast = "a", Strong = "b" },
        NewWorkspaces = new WorkspaceDefaults { ClaudeRun = new RunChoice { Model = "opus", Effort = "low" }, CodexRun = new RunChoice { Model = "sol", Effort = "ultra" }, LocalRun = new RunChoice { Model = "ollama/gemma4:26b", Effort = "low" }, IsSandboxed = true, IsWebAllowed = false, IsImageGenerationAllowed = true, Instructions = "be brief" },
        SavedPrompts = [new SavedPrompt { Id = new Guid("22222222-2222-2222-2222-222222222222"), Name = "Check", Prompt = "check everything" }, new SavedPrompt { Id = new Guid("33333333-3333-3333-3333-333333333333"), Name = "Write", Prompt = "write more" }]
    };

    public EnvironmentViewModelTests()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });
        connection.Setup(x => x.ListModels(It.IsAny<AiService?>(), null, It.IsAny<CancellationToken>())).ReturnsAsync((AiService? service, Guid? _, CancellationToken _) => new TestModels().Of(service!.Value) with { ToolVersion = $"{(int)service + 1}.0" });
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Load_NotesWhetherTheServerCannotFullySandbox(bool partial)
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [], IsSandboxPartial = partial });
        EnvironmentViewModel model = Open();

        await model.Load();

        Assert.Equal(partial, model.IsSandboxPartial);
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
        Assert.Equal("ollama/gemma4:26b", model.LocalModel);
        Assert.Equal(["ollama/gemma4:26b", "ollama/qwen3:8b"], model.LocalModelNames);
        Assert.Equal(("1.0", "2.0", "3.0", "4.0"), (model.ClaudeVersion, model.CodexVersion, model.CopilotVersion, model.LocalVersion));
        Assert.Equal(ImageGenerationKind.Local, model.SelectedImage.Value);
        Assert.True(model.UsesLocalImages);
        Assert.False(model.UsesOpenAi);
        Assert.Equal([("Fast", "a"), ("Strong", "b")], model.ImageRows.Select(row => (row.Name, row.Model)));
    }

    [Fact]
    public async Task TheImageModelsAndTheTrackingOfNewWorkspacesAreEditedAndSent()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        Assert.True(model.NewIsTracked);

        model.ImageRows[1].Model = " fine ";
        model.NewIsTracked = false;
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        AiEnvironment sent = Assert.Single(saved);
        Assert.Equal((new ImageModelNames { Fast = "a", Strong = "fine" }, false), (sent.LocalImageModels, sent.NewWorkspaces.IsTracked));
    }

    [Fact]
    public async Task TheOllamaCommandIsShownEditedAndSent()
    {
        EnvironmentViewModel model = Open(Current with { OllamaCommand = "/opt/ollama" });

        await model.Load();

        Assert.Equal("/opt/ollama", model.OllamaCommand);

        model.OllamaCommand = " ollama ";
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal("ollama", Assert.Single(saved).OllamaCommand);
    }

    [Fact]
    public async Task Load_ShowsWhatNewWorkspacesStartWith()
    {
        EnvironmentViewModel model = Open();

        await model.Load();

        Assert.Equal(("opus", "low", "sol", "ultra"), (model.ClaudeRun.SelectedModel!.Value, model.ClaudeRun.SelectedEffort!.Value, model.CodexRun.SelectedModel!.Value, model.CodexRun.SelectedEffort!.Value));
        Assert.Equal((true, false, true, "be brief"), (model.NewIsSandboxed, model.NewIsWebAllowed, model.NewIsImageGenerationAllowed, model.NewInstructions));
        Assert.Equal(["Fable", "Opus", "Sonnet", "Haiku"], model.ClaudeRun.Models.Select(choice => choice.Name));
        Assert.Equal(["Latest (5.6)", "5.6", "5.5"], model.ClaudeRun.Versions.Select(choice => choice.Name));
        Assert.Equal(["Low", "Medium", "High", "Extra High", "Max", "Ultra"], model.CodexRun.Efforts.Select(choice => choice.Name));
    }

    [Fact]
    public async Task Close_SendsTheEditedNewWorkspaceDefaultsWithBlankInstructionsAsEmpty()
    {
        EnvironmentViewModel model = Open();
        await model.Load();
        model.ClaudeRun.SelectedModel = model.ClaudeRun.Models.Single(choice => choice.Value == "fable");
        model.ClaudeRun.SelectedVersion = model.ClaudeRun.Versions.Single(choice => choice.Value == "5.1");
        model.CodexRun.SelectedEffort = model.CodexRun.Efforts.Single(choice => choice.Value == "high");
        model.LocalModel = " ollama/qwen3:8b ";
        model.NewIsSandboxed = false;
        model.NewIsWebAllowed = true;
        model.NewIsImageGenerationAllowed = false;
        model.NewInstructions = "   ";

        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal(new WorkspaceDefaults { ClaudeRun = new RunChoice { Model = "fable", Version = "5.1", Effort = "low" }, CodexRun = new RunChoice { Model = "sol", Effort = "high" }, LocalRun = new RunChoice { Model = "ollama/qwen3:8b", Effort = "low" }, IsSandboxed = false, IsWebAllowed = true, IsImageGenerationAllowed = false, Instructions = string.Empty }, saved[0].NewWorkspaces);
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
    public async Task CommitNameAndEmail_AreReadFromTheEnvironmentAndSentWhenTheSettingsClose()
    {
        EnvironmentViewModel model = Open(Current with { CommitName = "Ada", CommitEmail = "ada@example.com" });
        await model.Load();
        Assert.Equal(("Ada", "ada@example.com"), (model.CommitName, model.CommitEmail));

        model.CommitName = " Ben ";
        model.CommitEmail = string.Empty;
        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        Assert.Equal(("Ben", null), (saved[0].CommitName, saved[0].CommitEmail));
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
        model.LocalModel = "tiny";

        model.CloseCommand.Execute(null);
        await Until(() => saved.Count == 1);

        AiEnvironment sent = saved[0];
        Assert.Equal(AiService.Local, sent.DefaultService);
        Assert.Equal("/opt/claude", sent.ClaudeCommand);
        Assert.Null(sent.ClaudeApiKey);
        Assert.Null(sent.CodexApiKey);
        Assert.Equal("/home/me/.claude-work", sent.ClaudeConfigFolder);
        Assert.Null(sent.CodexConfigFolder);
        Assert.Equal("tiny", sent.NewWorkspaces.LocalRun.Model);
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
        Assert.Equal(["ollama/gemma4:26b", "ollama/qwen3:8b"], model.LocalModelNames);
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
}
