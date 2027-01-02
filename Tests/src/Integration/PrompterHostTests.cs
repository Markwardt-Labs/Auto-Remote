namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class PrompterHostTests : IDisposable
{
    public PrompterHostTests()
    {
        prompter.Models = setup =>
        {
            localAsked.Add((setup as LocalSetup)?.Server);
            return failure is null ? [Choice("gemma"), Choice("qwen")] : throw failure;
        };
        prompter.ImageModels = setup =>
        {
            imageAsked.Add((setup as LocalImageSetup)?.Server);
            return [new PromptImageModel { Id = "sdxl", Name = "SDXL", Features = PromptImageFeatures.None }];
        };
    }

    private readonly TempFolder temp = new();

    private readonly FakePrompter prompter = new();

    private readonly List<string> folders = [];

    private readonly List<Uri?> localAsked = [];

    private readonly List<Uri?> imageAsked = [];

    private Exception? failure;

    private PrompterHost Host(IIsolation? isolation = null) => new((folder, environment) =>
    {
        folders.Add(folder);
        prompter.Reconfigure(environment);
        return prompter;
    }, isolation);

    private PromptModelChoice Choice(string name)
    {
        PromptModelVersion version = new() { ModelId = name };
        return new PromptModelChoice { Id = name, Name = name, Latest = version, Versions = [version] };
    }

    private readonly BuiltInInstructions builtIn = new();

    private ServerConfig Config => new() { Port = 0, Key = "k", DataFolder = temp.Path };

    private ServerConfig OldConfig(string json) => JsonSerializer.Deserialize<ServerConfig>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })! with { DataFolder = temp.Path };

    private async Task<PrompterHost> Configured()
    {
        PrompterHost host = Host();
        await host.Configure(Config, CancellationToken.None);
        return host;
    }

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task Configure_MakesThePrompterInTheLiveAiFolderOfTheDataFolderAndStartsWithDefaults()
    {
        PrompterHost host = await Configured();

        Assert.Equal([Path.Combine(temp.Path, "liveai")], folders);
        Assert.Same(prompter, host.Prompter);
        Assert.Equal(AiService.ClaudeCode, host.DefaultService);
        Assert.Equal("claude", host.Get().ClaudeCommand);
        Assert.Equal("claude", prompter.Environment.ClaudeCommand);
    }

    [Fact]
    public void Prompter_BeforeConfigureThrows() => Assert.Throws<InvalidOperationException>(() => Host().Prompter);

    [Fact]
    public async Task Set_AppliesTheEnvironmentToThePrompterAndKeepsItForTheNextStart()
    {
        PrompterHost host = await Configured();

        AiEnvironment saved = await host.Set(new AiEnvironment
        {
            DefaultService = AiService.Local,
            ClaudeCommand = " /opt/claude ",
            ClaudeConfigFolder = "/cfg/claude",
            CodexCommand = "codex",
            LocalCommand = "/opt/opencode",
            LocalServer = "http://gpu:8080/v1",
            NewWorkspaces = new WorkspaceDefaults { LocalRun = new RunChoice { Model = "gemma" } }
        }, CancellationToken.None);

        PromptEnvironment applied = prompter.Environment;
        Assert.Equal(("/opt/claude", "/cfg/claude", "/opt/opencode"), (applied.ClaudeCommand, applied.ClaudeConfigFolder, applied.LocalCommand));
        LocalSetup local = Assert.IsType<LocalSetup>(host.Setup(AiService.Local));
        // How large a context is, is for Ollama to be configured with on the system.
        Assert.Equal((new Uri("http://gpu:8080/v1"), "gemma", null), (local.Server, local.Model, local.Contexts));
        Assert.Equal(AiService.Local, saved.DefaultService);

        PrompterHost next = await Configured();
        Assert.Equal(AiService.Local, next.DefaultService);
        Assert.Equal("/opt/claude", next.Get().ClaudeCommand);
        Assert.Equal("gemma", Assert.IsType<LocalSetup>(next.Setup(AiService.Local)).Model);
    }

    [Theory]
    [InlineData(AiService.ClaudeCode, 70)]
    [InlineData(AiService.Codex, 99.5)]
    [InlineData(AiService.Codex, 100)]
    [InlineData(AiService.ClaudeCode, 1)]
    public async Task Set_KeepsTheMaximumUsageWindowLimitOfEachProviderThatReportsUsageWhichIs95PercentUntilChanged(AiService service, double percent)
    {
        PrompterHost host = await Configured();
        Assert.Equal([95d, 95d, 95d, null], Enum.GetValues<AiService>().Select(each => host.Get().MaxWindowPercentOf(each)));
        AiEnvironment changed = service == AiService.ClaudeCode ? host.Get() with { ClaudeMaxWindowPercent = percent } : host.Get() with { CodexMaxWindowPercent = percent };

        AiEnvironment saved = await host.Set(changed, CancellationToken.None);
        PrompterHost next = await Configured();

        Assert.Equal(percent, saved.MaxWindowPercentOf(service));
        Assert.Equal(percent, next.Get().MaxWindowPercentOf(service));
        Assert.Equal(95, next.Get().MaxWindowPercentOf(service == AiService.ClaudeCode ? AiService.Codex : AiService.ClaudeCode));
        Assert.Null(next.Get().MaxWindowPercentOf(AiService.Local));
    }

    [Theory]
    [InlineData(AiService.ClaudeCode, 0, "Claude Code")]
    [InlineData(AiService.Codex, 100.1, "OpenAI Codex")]
    [InlineData(AiService.ClaudeCode, double.NaN, "Claude Code")]
    [InlineData(AiService.Codex, -5, "OpenAI Codex")]
    public async Task Set_RefusesAMaximumUsageWindowLimitOutOfRangeNamingTheProviderAndKeepsTheOldOne(AiService service, double percent, string name)
    {
        PrompterHost host = await Configured();
        AiEnvironment changed = service == AiService.ClaudeCode ? host.Get() with { ClaudeMaxWindowPercent = percent } : host.Get() with { CodexMaxWindowPercent = percent };

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.Set(changed, CancellationToken.None));

        Assert.Equal($"The maximum usage window limit of {name} must be from 1 to 100 percent.", exception.Message);
        Assert.Equal(95, host.Get().MaxWindowPercentOf(service));
    }

    [Fact]
    public async Task Set_KeepsTheStatusIntervalAndRefusesOneOutOfRange()
    {
        PrompterHost host = await Configured();
        Assert.Equal(5, host.Get().StatusMinutes);

        AiEnvironment saved = await host.Set(host.Get() with { StatusMinutes = 12 }, CancellationToken.None);
        PrompterHost next = await Configured();

        Assert.Equal(12, saved.StatusMinutes);
        Assert.Equal(12, next.Get().StatusMinutes);
        await Assert.ThrowsAsync<RequestException>(() => host.Set(host.Get() with { StatusMinutes = 0 }, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => host.Set(host.Get() with { StatusMinutes = 1441 }, CancellationToken.None));
        Assert.Equal(12, host.Get().StatusMinutes);
    }

    [Fact]
    public async Task Set_KeepsTheSavedPromptsAsTheyAreGivenAlsoWhenAllWereDeleted()
    {
        PrompterHost host = await Configured();
        Assert.Equal([SavedPrompt.DefaultReview, SavedPrompt.DefaultExpand], host.Get().SavedPrompts);
        Assert.Equal(("Review", "review workspace and fix any problems or inconsistencies", "Expand", "expand upon content in workspace in areas that make sense"), (host.Get().SavedPrompts[0].Name, host.Get().SavedPrompts[0].Prompt, host.Get().SavedPrompts[1].Name, host.Get().SavedPrompts[1].Prompt));

        AiEnvironment own = await host.Set(host.Get() with { SavedPrompts = [SavedPrompt.DefaultExpand with { Name = " Grow ", Prompt = " grow it " }, new SavedPrompt { Id = Guid.Empty, Name = "Ship", Prompt = "ship it" }, new SavedPrompt { Id = SavedPrompt.DefaultExpand.Id, Name = "Copy", Prompt = "copied" }] }, CancellationToken.None);
        PrompterHost next = await Configured();

        Assert.Equal(["Grow:grow it", "Ship:ship it", "Copy:copied"], own.SavedPrompts.Select(prompt => $"{prompt.Name}:{prompt.Prompt}"));
        // Each has an identifier of its own, and the first keeps the one it had.
        Assert.Equal(SavedPrompt.DefaultExpand.Id, own.SavedPrompts[0].Id);
        Assert.Equal(3, own.SavedPrompts.Select(prompt => prompt.Id).Where(id => id != Guid.Empty).Distinct().Count());
        Assert.Equal(own.SavedPrompts, next.Get().SavedPrompts);

        await Assert.ThrowsAsync<RequestException>(() => next.Set(next.Get() with { SavedPrompts = [new SavedPrompt { Id = Guid.Empty, Name = "No text", Prompt = " " }] }, CancellationToken.None));
        Assert.Equal(own.SavedPrompts, next.Get().SavedPrompts);

        await next.Set(next.Get() with { SavedPrompts = [] }, CancellationToken.None);
        Assert.Empty((await Configured()).Get().SavedPrompts);
    }

    [Theory]
    [InlineData("""{"reviewPrompt":"look it over","expandPrompt":"grow it"}""", "look it over", "grow it")]
    [InlineData("""{"reviewPrompt":"  look it over  "}""", "look it over", "expand upon content in workspace in areas that make sense")]
    [InlineData("""{"statusMinutes":7}""", "review workspace and fix any problems or inconsistencies", "expand upon content in workspace in areas that make sense")]
    public async Task Configure_TurnsTheReviewAndExpandPromptsOfAnEarlierReleaseIntoSavedPrompts(string stored, string review, string expand)
    {
        File.WriteAllText(Path.Combine(temp.Path, "environment.json"), stored);

        PrompterHost host = await Configured();

        Assert.Equal([SavedPrompt.DefaultReview with { Prompt = review }, SavedPrompt.DefaultExpand with { Prompt = expand }], host.Get().SavedPrompts);
        string written = File.ReadAllText(Path.Combine(temp.Path, "environment.json"));
        Assert.DoesNotContain("reviewPrompt", written);
        Assert.Contains("\"version\": 5", written);
        Assert.Equal(stored, File.ReadAllText(Path.Combine(temp.Path, "environment.json.v1.bak")));
    }

    [Fact]
    public async Task Set_NeverGivesAnApiKeyBackAndMergesKeysLeftOutOrEmptied()
    {
        PrompterHost host = await Configured();
        AiEnvironment first = await host.Set(new AiEnvironment { ClaudeApiKey = " sk-claude ", CodexApiKey = "sk-codex" }, CancellationToken.None);

        Assert.Equal((true, true, null, null), (first.HasClaudeApiKey, first.HasCodexApiKey, first.ClaudeApiKey, first.CodexApiKey));
        Assert.Equal("sk-claude", prompter.Environment.ClaudeApiKey);

        AiEnvironment second = await host.Set(host.Get() with { CodexApiKey = string.Empty, ClaudeCommand = "claude2" }, CancellationToken.None);

        Assert.Equal((true, false), (second.HasClaudeApiKey, second.HasCodexApiKey));
        Assert.Equal(("sk-claude", null), (prompter.Environment.ClaudeApiKey, prompter.Environment.CodexApiKey));
        string stored = await File.ReadAllTextAsync(Path.Combine(temp.Path, "environment.json"));
        Assert.Contains("sk-claude", stored);
        Assert.DoesNotContain("sk-codex", stored);
    }

    [Fact]
    public async Task Set_WritesTheFileForTheUserOnly()
    {
        PrompterHost host = await Configured();

        await host.Set(new AiEnvironment { ClaudeApiKey = "sk-claude" }, CancellationToken.None);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(temp.Path, "environment.json")));
        }

        Assert.False(File.Exists(Path.Combine(temp.Path, "environment.json.tmp")));
    }

    [Fact]
    public async Task Set_AppliesImageGenerationOfOpenAiAndOfTheLocalServer()
    {
        PrompterHost host = await Configured();

        await host.Set(new AiEnvironment { ImageGeneration = ImageGenerationKind.OpenAi, OpenAiApiKey = "sk-image" }, CancellationToken.None);
        Assert.Equal("sk-image", Assert.IsType<OpenAiImageSetup>(prompter.Environment.ImageGeneration).ApiKey);

        await host.Set(host.Get() with { ImageGeneration = ImageGenerationKind.Local, LocalImageServer = "http://gpu:7860", LocalImageModels = new() { Fast = " turbo ", Strong = "sdxl" } }, CancellationToken.None);
        LocalImageSetup local = Assert.IsType<LocalImageSetup>(prompter.Environment.ImageGeneration);
        Assert.Equal((new Uri("http://gpu:7860"), "turbo", "sdxl"), (local.Server, local.Models!.Fast, local.Models.Strong));

        await host.Set(host.Get() with { ImageGeneration = ImageGenerationKind.None }, CancellationToken.None);
        Assert.Null(prompter.Environment.ImageGeneration);
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("opencode")]
    public async Task Set_RefusesAnEmptyCommand(string tool)
    {
        PrompterHost host = await Configured();
        AiEnvironment environment = host.Get() with { ClaudeCommand = tool == "claude" ? " " : "claude", CodexCommand = tool == "codex" ? "" : "codex", LocalCommand = tool == "opencode" ? " " : "opencode" };

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.Set(environment, CancellationToken.None));

        Assert.Contains("command", exception.Message);
    }

    [Fact]
    public async Task Set_RefusesWhatWouldBreakTheAiAndChangesNothing()
    {
        PrompterHost host = await Configured();
        AiEnvironment good = host.Get();
        AiEnvironment[] bad =
        [
            good with { LocalServer = "localhost:11434" },
            good with { NewWorkspaces = good.NewWorkspaces with { LocalRun = new RunChoice { Model = "two words" } } },
            good with { ImageGeneration = ImageGenerationKind.OpenAi },
            good with { ImageGeneration = ImageGenerationKind.Local, LocalImageModels = new() { Fast = "a" } },
            good with { ImageGeneration = ImageGenerationKind.Local, LocalImageModels = new() { Strong = "a" } },
            good with { ImageGeneration = ImageGenerationKind.Local, LocalImageServer = "ftp://x", LocalImageModels = new() { Fast = "a", Strong = "a" } },
            good with { DefaultService = (AiService)99 }
        ];

        foreach (AiEnvironment environment in bad)
        {
            await Assert.ThrowsAsync<RequestException>(() => host.Set(environment, CancellationToken.None));
        }

        Assert.Equal(good, host.Get());
        Assert.False(File.Exists(Path.Combine(temp.Path, "environment.json")));
    }

    [Fact]
    public async Task Configure_StartsWithDefaultsWhenTheStoredFileIsDamaged()
    {
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "environment.json"), "{ not json");

        PrompterHost host = await Configured();

        Assert.Equal(new AiEnvironment(), host.Get());
    }

    [Fact]
    public async Task Setup_MakesTheKindOfSetupOfTheProviderAndPutsTheKeyInIt()
    {
        PrompterHost host = await Configured();

        Assert.Equal("sk-1", Assert.IsType<ClaudeSetup>(host.Setup(AiService.ClaudeCode, " sk-1 ")).ApiKey);
        Assert.Equal("sk-2", Assert.IsType<CodexSetup>(host.Setup(AiService.Codex, "sk-2")).ApiKey);
        Assert.Null(Assert.IsType<CodexSetup>(host.Setup(AiService.Codex, "  ")).ApiKey);
        Assert.IsType<LocalSetup>(host.Setup(AiService.Local));
    }

    [Fact]
    public async Task Setup_RefusesAKeyForTheLocalProvider()
    {
        PrompterHost host = await Configured();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => Task.FromResult(host.Setup(AiService.Local, "sk-1")));

        Assert.Contains("takes no API key", exception.Message);
    }

    [Fact]
    public async Task ListLocalModels_AsksTheGivenAddressOrTheEnvironmentsOwn()
    {
        PrompterHost host = await Configured();

        IReadOnlyList<string> own = await host.ListLocalModels(null, CancellationToken.None);
        IReadOnlyList<string> given = await host.ListLocalModels(" http://other:1234/v1 ", CancellationToken.None);

        Assert.Equal(["gemma", "qwen"], own);
        Assert.Equal(["gemma", "qwen"], given);
        Assert.Equal([new Uri("http://localhost:11434/v1"), new Uri("http://other:1234/v1")], localAsked);
    }

    [Fact]
    public async Task ListImageModels_AsksTheGivenAddressOrTheEnvironmentsOwn()
    {
        PrompterHost host = await Configured();

        await host.ListImageModels(null, CancellationToken.None);
        await host.ListImageModels("http://gpu:7860", CancellationToken.None);

        Assert.Equal([new Uri("http://localhost:7860"), new Uri("http://gpu:7860")], imageAsked);
    }

    [Fact]
    public async Task ListModels_RefusesAnAddressThatIsNotHttp()
    {
        PrompterHost host = await Configured();

        await Assert.ThrowsAsync<RequestException>(() => host.ListLocalModels("localhost:11434", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => host.ListImageModels("file:///x", CancellationToken.None));
        Assert.Empty(localAsked);
    }

    [Fact]
    public async Task ListLocalModels_ReportsAServerThatCannotBeReached()
    {
        PrompterHost host = await Configured();
        failure = new PromptException(PromptFailureKind.Connection, "Connection refused");

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.ListLocalModels(null, CancellationToken.None));

        Assert.Contains("Connection refused", exception.Message);
    }

    [Fact]
    public async Task Set_StoresTheEnvironmentWithAVersionAndConfigureReadsItBack()
    {
        PrompterHost host = await Configured();
        await host.Set(new AiEnvironment { DefaultService = AiService.Codex }, CancellationToken.None);

        Assert.Equal(5, JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(temp.Path, "environment.json")))!["version"]!.GetValue<int>());
        Assert.Equal(AiService.Codex, (await Configured()).DefaultService);
    }

    [Fact]
    public async Task Configure_TakesAnEnvironmentStoredBeforeFilesWereVersionedForTheInitialVersionAndUpgradesItKeepingTheOriginal()
    {
        string path = Path.Combine(temp.Path, "environment.json");
        await File.WriteAllTextAsync(path, """{ "defaultService": "Codex", "claudeCommand": "/opt/claude" }""");

        PrompterHost host = await Configured();

        Assert.Equal((AiService.Codex, "/opt/claude"), (host.DefaultService, host.Get().ClaudeCommand));
        Assert.Equal([path + ".v1.bak"], Directory.GetFiles(temp.Path, "*.bak"));
        Assert.Equal(5, JsonNode.Parse(await File.ReadAllTextAsync(path))!["version"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(2, "Simple", true)]
    [InlineData(4, "Managed", true)]
    [InlineData(4, "Full", true)]
    [InlineData(4, "None", false)]
    public async Task Configure_TurnsTheTrackingModeOfNewWorkspacesIntoTrackedOrNot(int version, string tracking, bool expected)
    {
        string path = Path.Combine(temp.Path, "environment.json");
        await File.WriteAllTextAsync(path, $$"""{ "version": {{version}}, "defaultService": "Codex", "newWorkspaces": { "tracking": "{{tracking}}", "showWork": true } }""");

        PrompterHost host = await Configured();

        Assert.Equal((AiService.Codex, expected, true), (host.DefaultService, host.Get().NewWorkspaces.IsTracked, host.Get().NewWorkspaces.ShowWork));
        Assert.Equal([path + $".v{version}.bak"], Directory.GetFiles(temp.Path, "*.bak"));
        Assert.DoesNotContain("\"tracking\"", await File.ReadAllTextAsync(path));
    }

    [Theory]
    [InlineData("turbo", "base", "xl", "xl-max", "turbo", "xl")]
    [InlineData("", "base", " ", "xl-max", "base", "xl-max")]
    [InlineData("turbo", "", "", "", "turbo", "turbo")]
    [InlineData("", "", "", "", "", "")]
    public async Task Configure_KeepsAFastAndAStrongImageModelOfTheFour(string fast, string balanced, string strong, string max, string expectedFast, string expectedStrong)
    {
        string path = Path.Combine(temp.Path, "environment.json");
        string images = expectedFast.Length > 0 ? "Local" : "None";
        await File.WriteAllTextAsync(path, $$"""
            {
              "version": 4, "defaultService": "ClaudeCode", "claudeCommand": "claude", "imageGeneration": "{{images}}", "localImageServer": "http://gpu:7860",
              "localImageModels": { "fast": "{{fast}}", "balanced": "{{balanced}}", "strong": "{{strong}}", "max": "{{max}}" },
              "newWorkspaces": { "claudeRun": { "model": "opus", "effort": "high" }, "codexRun": { "model": "sol", "effort": "high" }, "localRun": { "model": "qwen", "effort": "high" }, "isSandboxed": false, "tracking": "Full", "isWebAllowed": true },
              "localWorkMode": "Yield", "statusMinutes": 5, "savedPrompts": []
            }
            """);

        PrompterHost host = await Configured();

        Assert.Equal(new ImageModelNames { Fast = expectedFast, Strong = expectedStrong }, host.Get().LocalImageModels);
        Assert.Equal(("opus", "http://gpu:7860"), (host.Get().NewWorkspaces.ClaudeRun.Model, host.Get().LocalImageServer));
        Assert.Equal(images == "Local" ? expectedStrong : null, (prompter.Environment.ImageGeneration as LocalImageSetup)?.Models?.Strong);
    }

    [Fact]
    public async Task Configure_RefusesToStartOnAnEnvironmentANewerReleaseStoredAndLeavesItAlone()
    {
        string path = Path.Combine(temp.Path, "environment.json");
        await File.WriteAllTextAsync(path, """{ "version": 7, "defaultService": "Codex" }""");

        await Assert.ThrowsAsync<NewerFileException>(Configured);

        Assert.Equal("""{ "version": 7, "defaultService": "Codex" }""", await File.ReadAllTextAsync(path));
    }

    private async Task<(PrompterHost Host, string SessionId)> Stored(ImageGenerationKind images = ImageGenerationKind.None)
    {
        string id;

        await using (IPromptSession session = await prompter.Create(new ClaudeSetup()))
        {
            id = session.Id;
        }

        await File.WriteAllTextAsync(Path.Combine(temp.Path, "environment.json"), $$"""{ "imageGeneration": "{{images}}", "openAiApiKey": "sk-image" }""");
        return (await Configured(), id);
    }

    [Fact]
    public async Task Adopt_GivesTheSessionWhatTheServerAlwaysRanItsSessionsWithAndClosesIt()
    {
        (PrompterHost host, string id) = await Stored(ImageGenerationKind.OpenAi);

        await host.Adopt(id, CancellationToken.None);

        FakePromptSession session = Assert.Single(prompter.Sessions);
        IPromptSessionConfiguration configuration = session.Configuration;
        Assert.Equal((true, true, true, true), (configuration.IsShellAllowed, configuration.IsWebAllowed, configuration.IsSystemAccessAllowed, configuration.IsImageGenerationAllowed));
        Assert.Null(configuration.Instructions);
        Assert.True(session.IsDisposed);
    }

    [Fact]
    public async Task Adopt_KeepsTheWorkspaceWorkingAsItDidWhateverTheNewWorkspaceDefaultsSay()
    {
        (PrompterHost host, string id) = await Stored();
        await host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { IsSandboxed = true, IsWebAllowed = false, IsImageGenerationAllowed = true, Instructions = "be brief" } }, CancellationToken.None);

        await host.Adopt(id, CancellationToken.None);

        IPromptSessionConfiguration configuration = Assert.Single(prompter.Sessions).Configuration;
        Assert.Equal((true, true, true, false, null), (configuration.IsShellAllowed, configuration.IsWebAllowed, configuration.IsSystemAccessAllowed, configuration.IsImageGenerationAllowed, configuration.Instructions));
    }

    [Fact]
    public async Task Adopt_ReportsASessionThatCannotBeLoaded()
    {
        (PrompterHost host, _) = await Stored();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.Adopt("0123456789abcdef0123456789abcdef", CancellationToken.None));

        Assert.Equal(PromptFailureKind.NotFound, exception.Kind);
    }

    [Fact]
    public async Task Set_StartsNewSessionsWithTheNewWorkspaceDefaultsAndKeepsThemForTheNextStart()
    {
        PrompterHost host = await Configured();
        WorkspaceDefaults defaults = new()
        {
            ClaudeRun = new RunChoice { Model = "opus", Version = "5.5", Effort = "low" },
            CodexRun = new RunChoice { Model = "sol", Effort = "ultra" },
            LocalRun = new RunChoice { Model = "gemma", Effort = "medium" },
            IsSandboxed = true,
            IsWebAllowed = false,
            IsImageGenerationAllowed = false,
            Instructions = "  be brief  "
        };

        AiEnvironment saved = await host.Set(host.Get() with { NewWorkspaces = defaults }, CancellationToken.None);

        await host.CreateSession(temp.Path, AiService.ClaudeCode, null, CancellationToken.None);
        IPromptSessionConfiguration configuration = Assert.Single(prompter.Sessions).Configuration;
        Assert.Equal((false, false, false, false, "be brief"), (configuration.IsShellAllowed, configuration.IsSystemAccessAllowed, configuration.IsWebAllowed, configuration.IsImageGenerationAllowed, configuration.Instructions));
        Assert.Equal(defaults with { Instructions = "be brief" }, saved.NewWorkspaces);
        Assert.Equal(saved.NewWorkspaces, (await Configured()).Get().NewWorkspaces);
    }

    [Fact]
    public async Task Set_FillsInWhatTheNewWorkspaceDefaultsLeaveOutAndRefusesWhatIsNoChoice()
    {
        PrompterHost host = await Configured();

        AiEnvironment saved = await host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { Instructions = "   ", ClaudeRun = new RunChoice(), CodexRun = new RunChoice { Version = " " }, LocalRun = new RunChoice() } }, CancellationToken.None);

        Assert.Equal(string.Empty, saved.NewWorkspaces.Instructions);
        Assert.Equal(new WorkspaceDefaults(), saved.NewWorkspaces);
        await Assert.ThrowsAsync<RequestException>(() => host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { ClaudeRun = new RunChoice { Model = "the best" } } }, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { CodexRun = new RunChoice { Version = "newest" } } }, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { LocalRun = new RunChoice { Effort = "Very High" } } }, CancellationToken.None));
    }

    [Theory]
    [InlineData("Fast", "Low", "haiku", "luna", "low")]
    [InlineData("Balanced", "Medium", "sonnet", "terra", "medium")]
    [InlineData("Strong", "High", "opus", "sol", "high")]
    [InlineData("Max", "Max", "fable", "sol", "max")]
    public async Task Configure_TurnsACapabilityAndEffortOfAnEarlierReleaseIntoTheModelsTheyStoodFor(string capability, string effort, string claude, string codex, string level)
    {
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "environment.json"), $$"""{ "newWorkspaces": { "capability": "{{capability}}", "effort": "{{effort}}" } }""");

        PrompterHost host = await Configured();

        WorkspaceDefaults defaults = host.Get().NewWorkspaces;
        Assert.Equal(new RunChoice { Model = claude, Effort = level }, defaults.ClaudeRun);
        Assert.Equal(new RunChoice { Model = codex, Effort = level }, defaults.CodexRun);
        Assert.Equal(new RunChoice { Effort = level }, defaults.LocalRun);
        Assert.Null(host.Get().LegacyLocalModels);
    }

    [Theory]
    [InlineData("""{ "localModels": { "fast": "small", "balanced": "medium", "strong": "large", "max": "huge" } }""", "medium")]
    [InlineData("""{ "localModels": { "fast": "small", "balanced": "", "strong": "large", "max": "" }, "newWorkspaces": { "capability": "Max" } }""", "large")]
    public async Task Configure_MakesTheBalancedLocalModelOfAnEarlierReleaseTheDefaultAndKeepsTheFourForSessionsThatNamedACapability(string json, string model)
    {
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "environment.json"), json);

        PrompterHost host = await Configured();

        Assert.Equal(model, host.Get().NewWorkspaces.LocalRun.Model);
        Assert.Equal("small", host.Get().LegacyLocalModels!.Fast);
        Assert.Equal(model, Assert.IsType<LocalSetup>(host.Setup(AiService.Local)).Model);

        await host.Set(host.Get() with { LegacyLocalModels = null, StatusMinutes = 7 }, CancellationToken.None);

        Assert.Equal("small", (await Configured()).Get().LegacyLocalModels!.Fast);
    }

    [Theory]
    [InlineData(AiService.ClaudeCode)]
    [InlineData(AiService.Codex)]
    [InlineData(AiService.Local)]
    public async Task ListModels_GivesTheModelsOfAProviderWithTheVersionOfItsTool(AiService service)
    {
        PrompterHost host = await Configured();
        prompter.Tools.Version = new Version(1, 2, 3);
        PromptModelVersion latest = new() { Number = "5.6", ModelId = "opus", Efforts = ["low", "high"], DefaultEffort = "high" };
        PromptModelVersion older = new() { Number = "5.5", ModelId = "claude-opus-5-5", Efforts = ["low"] };
        PromptSetup? asked = null;
        prompter.Models = setup =>
        {
            asked = setup;
            return [new PromptModelChoice { Id = "opus", Name = "Opus", Latest = latest, Versions = [latest, older] }];
        };

        ModelCatalog catalog = await host.ListModels(service, CancellationToken.None);

        Assert.Equal((service, "1.2.3"), (catalog.Service, catalog.ToolVersion));
        AiModel model = Assert.Single(catalog.Models);
        Assert.Equal(("opus", "Opus", "5.6", "high"), (model.Id, model.Name, model.Latest.Number, model.Latest.DefaultEffort));
        Assert.Equal(["5.6", "5.5"], model.Versions.Select(version => version.Number));
        Assert.Equal(["low"], model.Version("5.5").Efforts);
        Assert.IsType(service switch { AiService.Codex => typeof(CodexSetup), AiService.Local => typeof(LocalSetup), _ => typeof(ClaudeSetup) }, asked);
    }

    [Fact]
    public async Task ListModels_GivesAnEmptyListWhenTheProviderCannotSayWhatItOffers()
    {
        PrompterHost host = await Configured();
        prompter.Models = _ => throw new PromptException(PromptFailureKind.Authentication, "not signed in");

        ModelCatalog catalog = await host.ListModels(AiService.ClaudeCode, CancellationToken.None);

        Assert.Empty(catalog.Models);
        Assert.Null(catalog.ToolVersion);
    }

    [Fact]
    public async Task Configure_StartsAnEnvironmentStoredBeforeTheNewWorkspaceDefaultsExistedWithTheOriginalDefaults()
    {
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "environment.json"), """{ "defaultService": "Codex" }""");

        PrompterHost host = await Configured();

        Assert.Equal(new WorkspaceDefaults(), host.Get().NewWorkspaces);
    }

    [Fact]
    public async Task Configure_LeavesSessionsThatAreNotUpgradedAlone()
    {
        await prompter.Create(new ClaudeSetup());

        await Configured();

        Assert.False(prompter.Sessions[0].Configuration.IsShellAllowed);
        Assert.Null(prompter.Sessions[0].Configuration.Instructions);
    }

    [Fact]
    public async Task Set_StoresTheOllamaCommandWhichIsTheStandardOneWhenBlank()
    {
        PrompterHost host = await Configured();

        AiEnvironment blank = await host.Set(host.Get() with { OllamaCommand = "  " }, CancellationToken.None);
        AiEnvironment own = await host.Set(host.Get() with { OllamaCommand = " /opt/ollama " }, CancellationToken.None);

        Assert.Equal(("ollama", "/opt/ollama"), (blank.OllamaCommand, own.OllamaCommand));
        JsonElement file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(temp.Path, "environment.json"))).RootElement;
        Assert.Equal("/opt/ollama", file.GetProperty("ollamaCommand").GetString());
    }

    [Fact]
    public async Task Configure_ReadsAnEnvironmentThatStillHoldsTheContextSettingsOfAnEarlierReleaseAndLeavesThemOutOfWhatItWritesNext()
    {
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "environment.json"), """{ "version": 2, "localOptimizeContext": true, "localContexts": { "fast": 4096 }, "localServer": "http://gpu:8080/v1", "localModels": { "fast": "a", "balanced": "a", "strong": "a", "max": "a" } }""");
        PrompterHost host = await Configured();

        Assert.Equal("http://gpu:8080/v1", host.Get().LocalServer);
        Assert.Null(Assert.IsType<LocalSetup>(host.Setup(AiService.Local)).Contexts);

        await host.Set(host.Get() with { StatusMinutes = 7 }, CancellationToken.None);

        string written = await File.ReadAllTextAsync(Path.Combine(temp.Path, "environment.json"));
        Assert.DoesNotContain("localOptimizeContext", written);
        Assert.DoesNotContain("localContexts", written);
        Assert.Contains("http://gpu:8080/v1", written);
    }

    [Fact]
    public async Task DisposeAsync_DisposesOfThePrompterWhichEndsWhatItStarted()
    {
        PrompterHost host = await Configured();

        await host.DisposeAsync();

        Assert.True(prompter.IsDisposed);
    }

    [Fact]
    public async Task Configure_TakesTheAiSettingsOfAnOlderConfigOverOnceAndStoresThem()
    {
        PrompterHost host = Host();

        await host.Configure(OldConfig("""{ "key": "k", "ClaudeCommand": " /opt/claude ", "codexCommand": "/opt/codex", "openCodeCommand": "/opt/opencode", "localModelUrl": "http://gpu:1234/v1" }"""), CancellationToken.None);

        AiEnvironment environment = host.Get();
        Assert.Equal(("/opt/claude", "/opt/codex", "/opt/opencode", "http://gpu:1234/v1"), (environment.ClaudeCommand, environment.CodexCommand, environment.LocalCommand, environment.LocalServer));
        Assert.Equal("/opt/claude", prompter.Environment.ClaudeCommand);
        PrompterHost next = Host();
        await next.Configure(Config, CancellationToken.None);
        Assert.Equal("/opt/codex", next.Get().CodexCommand);
    }

    [Fact]
    public async Task Configure_IgnoresTheAiSettingsOfTheConfigOnceAnEnvironmentIsStored()
    {
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "environment.json"), """{ "claudeCommand": "/stored/claude" }""");
        PrompterHost host = Host();

        await host.Configure(OldConfig("""{ "key": "k", "claudeCommand": "/old/claude" }"""), CancellationToken.None);

        Assert.Equal("/stored/claude", host.Get().ClaudeCommand);
    }

    [Fact]
    public async Task Configure_KeepsDefaultsForOldAiSettingsThatMakeNoSense()
    {
        PrompterHost host = Host();

        await host.Configure(OldConfig("""{ "key": "k", "claudeCommand": " ", "localModelUrl": "localhost:11434", "somethingElse": 3 }"""), CancellationToken.None);

        Assert.Equal(new AiEnvironment(), host.Get());
        Assert.False(File.Exists(Path.Combine(temp.Path, "environment.json")));
    }

    [Fact]
    public async Task CreateSession_MakesASessionInTheFolderThatStartsWithWhatTheEnvironmentSaysAndAnswersItsIdentifier()
    {
        PrompterHost host = await Configured();
        string folder = Path.Combine(temp.Path, "app");
        Directory.CreateDirectory(folder);

        string id = await host.CreateSession(folder, AiService.Codex, " sk-1 ", CancellationToken.None);

        CodexSetup setup = Assert.IsType<CodexSetup>(Assert.Single(prompter.Created));
        Assert.Equal((folder, "sk-1"), (setup.WorkspacePath, setup.ApiKey));
        IPromptSessionConfiguration configuration = prompter.Sessions[0].Configuration;
        Assert.Equal(new RunChoice { Model = "terra", Effort = "high" }, configuration.Choice);
        Assert.Equal((true, true, true, false), (configuration.IsShellAllowed, configuration.IsSystemAccessAllowed, configuration.IsWebAllowed, configuration.IsImageGenerationAllowed));
        Assert.Null(configuration.Instructions);
        Assert.Equal(prompter.Sessions[0].Id, id);
        Assert.True(prompter.Sessions[0].IsDisposed);
    }

    [Theory]
    [InlineData(AiService.ClaudeCode, typeof(ClaudeSetup))]
    [InlineData(AiService.Codex, typeof(CodexSetup))]
    [InlineData(AiService.Local, typeof(LocalSetup))]
    public async Task CreateSession_UsesTheSetupOfTheProvider(AiService service, Type expected)
    {
        PrompterHost host = await Configured();
        await host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { LocalRun = new RunChoice { Model = "gemma" } } }, CancellationToken.None);

        await host.CreateSession(temp.Path, service, null, CancellationToken.None);

        Assert.IsType(expected, Assert.Single(prompter.Created));
    }

    [Theory]
    [InlineData(AiService.ClaudeCode, "opus", "5.5", "medium")]
    [InlineData(AiService.Codex, "sol", null, "ultra")]
    [InlineData(AiService.Local, "gemma", null, "low")]
    public async Task CreateSession_StartsTheSessionWithTheNewWorkspaceDefaultsOfItsProvider(AiService service, string model, string? version, string effort)
    {
        PrompterHost host = await Configured();
        RunChoice run = new() { Model = model, Version = version, Effort = effort };
        WorkspaceDefaults defaults = new() { IsSandboxed = true, Instructions = "be brief" };
        defaults = service switch { AiService.Codex => defaults with { CodexRun = run }, AiService.Local => defaults with { LocalRun = run }, _ => defaults with { ClaudeRun = run } };
        await host.Set(host.Get() with { NewWorkspaces = defaults }, CancellationToken.None);

        await host.CreateSession(temp.Path, service, null, CancellationToken.None);

        IPromptSessionConfiguration configuration = prompter.Sessions.Single().Configuration;
        Assert.Equal((run, false, "be brief"), (configuration.Choice, configuration.IsShellAllowed, configuration.Instructions));
    }

    [Fact]
    public async Task CreateSession_RefusesALocalSessionWithoutADefaultModel()
    {
        PrompterHost host = await Configured();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.CreateSession(temp.Path, AiService.Local, null, CancellationToken.None));

        Assert.Equal(PromptFailureKind.Configuration, exception.Kind);
        Assert.Empty(prompter.Sessions);
    }

    [Fact]
    public async Task CreateSession_RefusesAKeyForTheLocalProviderAndMakesNoSession()
    {
        PrompterHost host = await Configured();

        await Assert.ThrowsAsync<RequestException>(() => host.CreateSession(temp.Path, AiService.Local, "sk-1", CancellationToken.None));

        Assert.Empty(prompter.Sessions);
    }

    [Fact]
    public async Task CreateSession_ReportsWhyTheLibraryCannotMakeTheSession()
    {
        Mock<IPrompter> broken = new();
        broken.Setup(x => x.Create(It.IsAny<PromptSetup>(), It.IsAny<PromptSessionOptions?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ArgumentException("The folder cannot take a session."));
        PrompterHost host = new((_, _) => broken.Object);
        await host.Configure(Config, CancellationToken.None);

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.CreateSession(temp.Path, AiService.ClaudeCode, null, CancellationToken.None));

        Assert.Contains("cannot take a session", exception.Message);
    }

    [Fact]
    public async Task MoveSession_TellsLiveAiTheSessionIsInTheFolderNowWithoutLoadingIt()
    {
        PrompterHost host = await Configured();
        string id = await host.CreateSession(temp.Path, AiService.ClaudeCode, null, CancellationToken.None);
        string moved = Path.Combine(temp.Path, "moved");
        Directory.CreateDirectory(moved);

        await host.MoveSession(id, moved, CancellationToken.None);

        Assert.Equal(moved, prompter.Sessions[0].WorkspacePath);
        Assert.Equal(moved, Assert.Single(await prompter.List()).WorkspacePath);
    }

    [Fact]
    public async Task MoveSession_ReportsASessionThatIsNotThereOrAFolderThatIsNot()
    {
        PrompterHost host = await Configured();
        string id = await host.CreateSession(temp.Path, AiService.ClaudeCode, null, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => host.MoveSession("0123456789abcdef0123456789abcdef", temp.Path, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => host.MoveSession(id, Path.Combine(temp.Path, "missing"), CancellationToken.None));
    }

    [Fact]
    public async Task Set_RefusesAMissingCommandWithAMessageAndTreatsMissingListsAsEmptyInsteadOfFailing()
    {
        PrompterHost host = await Configured();
        AiEnvironment good = host.Get();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.Set(good with { ClaudeCommand = null! }, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => host.Set(good with { LocalServer = null! }, CancellationToken.None));
        AiEnvironment saved = await host.Set(good with { LocalImageModels = null!, NewWorkspaces = null! }, CancellationToken.None);

        Assert.Contains("command", exception.Message);
        Assert.Equal(new ImageModelNames(), saved.LocalImageModels);
        Assert.Equal(new WorkspaceDefaults(), saved.NewWorkspaces);
    }

    [Fact]
    public async Task Set_KeepsTheSavedPromptsOfARequestThatLeavesThemOut()
    {
        PrompterHost host = await Configured();
        await host.Set(host.Get() with { SavedPrompts = [new SavedPrompt { Id = Guid.Empty, Name = "Ship", Prompt = "ship it" }] }, CancellationToken.None);
        JsonSerializerOptions wire = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        JsonObject request = JsonSerializer.SerializeToNode(host.Get(), wire)!.AsObject();
        Assert.True(request.Remove("savedPrompts"));

        AiEnvironment set = await host.Set(request.Deserialize<AiEnvironment>(wire)!, CancellationToken.None);

        Assert.Equal(["Ship"], set.SavedPrompts.Select(prompt => prompt.Name));

        // A list that is sent empty is one without any.
        request["savedPrompts"] = new JsonArray();

        Assert.Empty((await host.Set(request.Deserialize<AiEnvironment>(wire)!, CancellationToken.None)).SavedPrompts);
    }

    [Fact]
    public async Task Configure_KeepsTheCopyMadeWhileUpgradingAsPrivateAsTheFileAlsoOneAnEarlierReleaseLeftOpen()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        UnixFileMode own = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        string path = Path.Combine(temp.Path, "environment.json");
        await File.WriteAllTextAsync(path, """{"claudeApiKey":"sk-secret"}""");
        File.SetUnixFileMode(path, own);

        await Configured();

        Assert.Equal((own, own), (File.GetUnixFileMode(path + ".v1.bak"), File.GetUnixFileMode(path)));

        File.SetUnixFileMode(path + ".v1.bak", own | UnixFileMode.OtherRead | UnixFileMode.GroupRead);

        await Configured();

        Assert.Equal(own, File.GetUnixFileMode(path + ".v1.bak"));
    }

    [Theory]
    [InlineData("http://localhost:11434/v1", LocalWorkMode.Yield, 1, true)]
    [InlineData("http://127.0.0.1:8080", LocalWorkMode.Simultaneous, int.MaxValue, true)]
    [InlineData("http://gpu:11434/v1", LocalWorkMode.Yield, 1, false)]
    public async Task Set_HasLiveAiStartOllamaOnThisMachineAndRunLocalWorkAsChosen(string server, LocalWorkMode mode, int prompts, bool isStarted)
    {
        PrompterHost host = await Configured();

        await host.Set(host.Get() with { LocalServer = server, LocalWorkMode = mode, OllamaCommand = "/opt/o'llama" }, CancellationToken.None);

        PromptEnvironment environment = prompter.Environment;
        Assert.Equal(prompts, environment.LocalPrompts);
        Assert.Equal(isStarted ? [new Uri(server)] : [], environment.LocalServerCommands.Keys);

        if (isStarted && !OperatingSystem.IsWindows())
        {
            Uri address = new(server);
            Assert.Equal($"OLLAMA_HOST='{address.Host}:{address.Port}' OLLAMA_LOAD_TIMEOUT='0' exec '/opt/o'\\''llama' serve", environment.LocalServerCommands[address]);
        }
    }

    [Fact]
    public async Task Set_LeavesThePrompterAsItIsUnlessSomethingTheAiRunsInChanged()
    {
        PrompterHost host = await Configured();
        PromptEnvironment before = prompter.Environment;

        await host.Set(host.Get() with { StatusMinutes = 9, DefaultService = AiService.Codex, CommitName = "A", CommitEmail = "a@b.c", SavedPrompts = [], ClaudeMaxWindowPercent = 50, NewWorkspaces = new WorkspaceDefaults { Instructions = "be brief", IsSandboxed = true } }, CancellationToken.None);

        Assert.Same(before, prompter.Environment);

        await host.Set(host.Get() with { ClaudeConfigFolder = "/cfg" }, CancellationToken.None);

        Assert.NotSame(before, prompter.Environment);
        Assert.Equal("/cfg", prompter.Environment.ClaudeConfigFolder);
    }

    private (PrompterHost Host, FakePrompter Machines, IIsolation Isolation) WithMachines(string isolatedFolder)
    {
        FakePrompter machines = new();
        Mock<IIsolation> isolation = new();
        isolation.SetupGet(x => x.FileToolCommand).Returns("dotnet /opt/files.dll");
        isolation.Setup(x => x.Contains(isolatedFolder)).Returns(true);
        PrompterHost host = new((_, environment) =>
        {
            FakePrompter made = environment.ToolProcesses is null ? prompter : machines;
            made.Reconfigure(environment);
            return made;
        }, isolation.Object);
        return (host, machines, isolation.Object);
    }

    [Fact]
    public async Task For_GivesIsolatedFoldersAPrompterOfTheirOwnWhoseCommandsRunInTheMachine()
    {
        (PrompterHost host, FakePrompter machines, IIsolation isolation) = WithMachines("/isolated/app");
        await host.Configure(Config, CancellationToken.None);

        await host.Set(host.Get() with { ClaudeCommand = "/opt/claude" }, CancellationToken.None);

        Assert.Same(prompter, host.Prompter);
        Assert.Same(prompter, host.For("/home/app"));
        Assert.Same(machines, host.For("/isolated/app"));
        Assert.Null(prompter.Environment.ToolProcesses);
        Assert.Null(prompter.Environment.FileToolCommand);
        Assert.Same(isolation, machines.Environment.ToolProcesses);
        Assert.Equal(("dotnet /opt/files.dll", "/opt/claude"), (machines.Environment.FileToolCommand, machines.Environment.ClaudeCommand));

        await host.DisposeAsync();

        Assert.True(prompter.IsDisposed && machines.IsDisposed);
    }

    [Fact]
    public async Task CreateSession_MakesTheSessionOfAnIsolatedFolderWhereItsCommandsRunInTheMachine()
    {
        (PrompterHost host, FakePrompter machines, _) = WithMachines(temp.Path);
        await host.Configure(Config, CancellationToken.None);

        await host.CreateSession(temp.Path, AiService.ClaudeCode, null, CancellationToken.None);

        Assert.Single(machines.Sessions);
        Assert.Empty(prompter.Sessions);
    }

    [Fact]
    public async Task OpenSession_ContinuesTheSessionInTheGivenFolderWithTheKeyAndSettingsItWasMadeWith()
    {
        PrompterHost host = await Configured();
        string id = await host.CreateSession(temp.Path, AiService.ClaudeCode, "sk-1", CancellationToken.None);
        string moved = Directory.CreateDirectory(Path.Combine(temp.Path, "moved")).FullName;
        await host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { IsSandboxed = true, Instructions = "new ones only", ClaudeRun = new RunChoice { Model = "haiku" } } }, CancellationToken.None);

        PromptOpened opened = await host.OpenSession(id, moved, AiService.ClaudeCode, new PromptSessionOptions { IdleRelease = TimeSpan.FromMinutes(5) }, CancellationToken.None);

        Assert.Equal((false, id), (opened.IsNew, opened.Session.Id));
        Assert.Equal((moved, "sk-1"), (opened.Session.WorkspacePath, Assert.IsType<ClaudeSetup>(Assert.IsType<FakePromptSession>(opened.Session).Setup).ApiKey));
        IPromptSessionConfiguration configuration = opened.Session.Configuration;
        Assert.Equal((true, null, TimeSpan.FromMinutes(5)), (configuration.IsShellAllowed, configuration.Instructions, configuration.IdleRelease));
        Assert.Equal("sonnet", configuration.Model.Name);
    }

    [Fact]
    public async Task OpenSession_RunsAStoredLocalSessionOnTheModelServerOfTheEnvironmentKeepingItsModel()
    {
        PrompterHost host = await Configured();
        await host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { LocalRun = new RunChoice { Model = "gemma" } } }, CancellationToken.None);
        string id = await host.CreateSession(temp.Path, AiService.Local, null, CancellationToken.None);
        await host.Set(host.Get() with { LocalServer = "http://gpu:8080/v1", NewWorkspaces = new WorkspaceDefaults { LocalRun = new RunChoice { Model = "qwen" } } }, CancellationToken.None);

        PromptOpened opened = await host.OpenSession(id, temp.Path, AiService.Local, new PromptSessionOptions(), CancellationToken.None);

        LocalSetup setup = Assert.IsType<LocalSetup>(Assert.IsType<FakePromptSession>(opened.Session).Setup);
        Assert.Equal((false, new Uri("http://gpu:8080/v1"), "gemma"), (opened.IsNew, setup.Server, setup.Model));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0123456789abcdef0123456789abcdef")]
    public async Task OpenSession_MakesASessionWithTheNewWorkspaceDefaultsWhenThereIsNoneToContinue(string? id)
    {
        PrompterHost host = await Configured();
        await host.Set(host.Get() with { NewWorkspaces = new WorkspaceDefaults { Instructions = "be brief", IsWebAllowed = false, CodexRun = new RunChoice { Model = "sol", Effort = "ultra" } } }, CancellationToken.None);

        PromptOpened opened = await host.OpenSession(id, temp.Path, AiService.Codex, new PromptSessionOptions { IdleRelease = TimeSpan.FromMinutes(5) }, CancellationToken.None);

        IPromptSessionConfiguration configuration = opened.Session.Configuration;
        Assert.True(opened.IsNew);
        Assert.IsType<CodexSetup>(Assert.IsType<FakePromptSession>(opened.Session).Setup);
        Assert.Equal((new RunChoice { Model = "sol", Effort = "ultra" }, "be brief", true, false, TimeSpan.FromMinutes(5)), (configuration.Choice, configuration.Instructions, configuration.IsShellAllowed, configuration.IsWebAllowed, configuration.IdleRelease));
    }

    [Fact]
    public async Task OpenSession_ReportsWhatKindOfFailureItWas()
    {
        PrompterHost host = await Configured();

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => host.OpenSession(null, Path.Combine(temp.Path, "missing"), AiService.ClaudeCode, new PromptSessionOptions(), CancellationToken.None));

        Assert.Equal(PromptFailureKind.WorkspaceMissing, exception.Kind);
    }

    [Fact]
    public async Task Instructions_AreTheServersOwnAndThoseOfAnEarlierReleaseAreTakenOffTheUsers()
    {
        PrompterHost host = await Configured();

        Assert.Equal(builtIn.Compose(), host.Instructions());
        Assert.Equal(builtIn.Compose("You are a side session."), host.Instructions("You are a side session."));
        Assert.Equal("be brief", host.UserInstructions($"<auto-remote-instructions>\n{builtIn.Compose()}\n</auto-remote-instructions>\n\nbe brief"));
        Assert.Null(host.UserInstructions(null));
    }
}
