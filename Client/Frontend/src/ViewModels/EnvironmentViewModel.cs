namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The environment settings of the server's AI: the default provider for new workspaces, where the tools are and the keys they sign in with, the model new workspaces of each provider start with and the image generation service. The server keeps them and applies them to every workspace; API keys are only ever written, the server says whether one is set.
/// </summary>
internal sealed class EnvironmentViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EnvironmentViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="update">Looks for newer releases, which shows the section with the manual check, or <see langword="null" /> when this screen has no update system.</param>
    public EnvironmentViewModel(IServerConnection connection, UpdateViewModel? update = null)
    {
        this.connection = connection;
        Update = update;
        Resources = new ResourcesViewModel(connection) { IsOnScreen = false };
        IsolationSetup = new IsolationSetupViewModel(connection);
        Tabs.PropertyChanged += (_, _) => Resources.IsExpanded = Tabs.Selected == "Status";
        selectedDefault = Services[0];
        selectedImage = ImageKinds[0];
        selectedWorkMode = WorkModes[0];
        CloseCommand = new AsyncCommand(async _ =>
        {
            if (await Leave())
            {
                Closed?.Invoke();
            }
        });
        RefreshLocalModelsCommand = new AsyncCommand(_ => RefreshLocal());
        RefreshImageModelsCommand = new AsyncCommand(_ => RefreshImage());
        ClaudeAccount = new ProviderAccountViewModel(connection, AiService.ClaudeCode, Apart);
        CodexAccount = new ProviderAccountViewModel(connection, AiService.Codex, Apart);
        CopilotAccount = new ProviderAccountViewModel(connection, AiService.Copilot, Apart);
        LocalAccount = new ProviderAccountViewModel(connection, AiService.Local, Apart);
    }

    private readonly IServerConnection connection;

    private ServiceChoice selectedDefault;

    private Choice<ImageGenerationKind> selectedImage;

    private string claudeCommand = string.Empty;

    private string claudeConfigFolder = string.Empty;

    private string claudeApiKey = string.Empty;

    private bool hasClaudeApiKey;

    private bool clearClaudeApiKey;

    private string codexCommand = string.Empty;

    private string codexConfigFolder = string.Empty;

    private string codexApiKey = string.Empty;

    private bool hasCodexApiKey;

    private bool clearCodexApiKey;

    private string? claudeVersion;

    private string? codexVersion;

    private string? localVersion;

    private string? copilotVersion;

    private string claudeBaseUrl = string.Empty;

    private string codexBaseUrl = string.Empty;

    private string copilotCommand = string.Empty;

    private string copilotConfigFolder = string.Empty;

    private string copilotApiKey = string.Empty;

    private bool hasCopilotApiKey;

    private bool clearCopilotApiKey;

    private decimal? copilotMaxWindowPercent = 95;

    private string openAiImageUrl = string.Empty;

    private string openAiFastModel = string.Empty;

    private string openAiStrongModel = string.Empty;

    private string toolVariables = string.Empty;

    private string localCommand = string.Empty;

    private string localServer = string.Empty;

    private string ollamaCommand = string.Empty;

    private string openAiApiKey = string.Empty;

    private bool hasOpenAiApiKey;

    private bool clearOpenAiApiKey;

    private string localImageServer = string.Empty;

    private string commitName = string.Empty;

    private string commitEmail = string.Empty;

    private decimal? statusMinutes = 5;

    private Choice<LocalWorkMode> selectedWorkMode;

    private decimal? claudeMaxWindowPercent = 95;

    private decimal? codexMaxWindowPercent = 95;

    private IReadOnlyList<string> localModelNames = [];

    private IReadOnlyList<string> imageModelNames = [];

    private string? notice;

    private WorkspaceDefaults defaults = new();

    private AiEnvironment? baseline;

    /// <summary>
    /// Raised when the user closes the screen.
    /// </summary>
    public event Action? Closed;

    /// <summary>
    /// Gets what the workspaces take of the server's computer.
    /// </summary>
    public ResourcesViewModel Resources { get; }

    /// <summary>
    /// Gets the tabs of the screen.
    /// </summary>
    public SettingsTabsViewModel Tabs { get; } = new("General");

    /// <summary>
    /// Gets the sub-tabs of the Providers tab.
    /// </summary>
    public SettingsTabsViewModel ProviderTabs { get; } = new("Claude");

    /// <summary>
    /// Gets the isolation section: what the server's computer needs for isolated workspaces and the button that configures it.
    /// </summary>
    public IsolationSetupViewModel IsolationSetup { get; }

    /// <summary>
    /// Gets the providers to choose the default from.
    /// </summary>
    public IReadOnlyList<ServiceChoice> Services { get; } = [.. Enum.GetValues<AiService>().Select(service => new ServiceChoice(service, service.Label()))];

    /// <summary>
    /// Gets the image generation services to choose from.
    /// </summary>
    public IReadOnlyList<Choice<ImageGenerationKind>> ImageKinds { get; } =
    [
        new(ImageGenerationKind.None, "None"),
        new(ImageGenerationKind.OpenAi, "OpenAI"),
        new(ImageGenerationKind.Local, "Local Stable Diffusion server")
    ];

    /// <summary>
    /// Gets the ways local AI work can run when several workspaces have work.
    /// </summary>
    public IReadOnlyList<Choice<LocalWorkMode>> WorkModes { get; } =
    [
        new(LocalWorkMode.Yield, "Yield: one at a time"),
        new(LocalWorkMode.Simultaneous, "Simultaneous: side by side")
    ];

    /// <summary>
    /// Gets or sets how local AI work runs when several workspaces have work.
    /// </summary>
    public Choice<LocalWorkMode> SelectedWorkMode
    {
        get => selectedWorkMode;
        set
        {
            if (value is not null)
            {
                Set(ref selectedWorkMode, value);
            }
        }
    }

    /// <summary>
    /// Gets the pickers of the model new workspaces of Claude Code start with.
    /// </summary>
    public RunPickerViewModel ClaudeRun { get; } = new(false);

    /// <summary>
    /// Gets the pickers of the model new workspaces of Codex start with.
    /// </summary>
    public RunPickerViewModel CodexRun { get; } = new(false);

    /// <summary>
    /// Gets the pickers of the local models, of which only the effort shows, since the model is typed or picked by name.
    /// </summary>
    public RunPickerViewModel LocalRun { get; } = new(false);

    /// <summary>
    /// Gets what new GitHub Copilot workspaces start with.
    /// </summary>
    public RunPickerViewModel CopilotRun { get; } = new(false);

    /// <summary>
    /// Gets the tool and accounts of Claude Code.
    /// </summary>
    public ProviderAccountViewModel ClaudeAccount { get; }

    /// <summary>
    /// Gets the tool and accounts of OpenAI Codex.
    /// </summary>
    public ProviderAccountViewModel CodexAccount { get; }

    /// <summary>
    /// Gets the tool and accounts of GitHub Copilot.
    /// </summary>
    public ProviderAccountViewModel CopilotAccount { get; }

    /// <summary>
    /// Gets the tool of the local models.
    /// </summary>
    public ProviderAccountViewModel LocalAccount { get; }

    /// <summary>
    /// Gets the installed version of GitHub Copilot.
    /// </summary>
    public string? CopilotVersion => copilotVersion;

    /// <summary>
    /// Gets or sets the server Claude Code sends its requests to, empty for Anthropic's.
    /// </summary>
    public string ClaudeBaseUrl
    {
        get => claudeBaseUrl;
        set => Set(ref claudeBaseUrl, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the server Codex sends its requests to, empty for OpenAI's.
    /// </summary>
    public string CodexBaseUrl
    {
        get => codexBaseUrl;
        set => Set(ref codexBaseUrl, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the command that runs GitHub Copilot.
    /// </summary>
    public string CopilotCommand
    {
        get => copilotCommand;
        set => Set(ref copilotCommand, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the configuration folder of GitHub Copilot.
    /// </summary>
    public string CopilotConfigFolder
    {
        get => copilotConfigFolder;
        set => Set(ref copilotConfigFolder, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets a GitHub token to set.
    /// </summary>
    public string CopilotApiKey
    {
        get => copilotApiKey;
        set => Set(ref copilotApiKey, value ?? string.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether the server holds a GitHub token.
    /// </summary>
    public bool HasCopilotApiKey => hasCopilotApiKey;

    /// <summary>
    /// Gets or sets a value indicating whether the GitHub token is removed.
    /// </summary>
    public bool ClearCopilotApiKey
    {
        get => clearCopilotApiKey;
        set => Set(ref clearCopilotApiKey, value);
    }

    /// <summary>
    /// Gets or sets the share of a GitHub Copilot usage window at which the AI pauses.
    /// </summary>
    public decimal? CopilotMaxWindowPercent
    {
        get => copilotMaxWindowPercent;
        set => Set(ref copilotMaxWindowPercent, value);
    }

    /// <summary>
    /// Gets or sets the server OpenAI images are asked of, empty for OpenAI's.
    /// </summary>
    public string OpenAiImageUrl
    {
        get => openAiImageUrl;
        set => Set(ref openAiImageUrl, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the OpenAI image model for fast pictures, empty for the default.
    /// </summary>
    public string OpenAiFastModel
    {
        get => openAiFastModel;
        set => Set(ref openAiFastModel, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the OpenAI image model for strong pictures, empty for the default.
    /// </summary>
    public string OpenAiStrongModel
    {
        get => openAiStrongModel;
        set => Set(ref openAiStrongModel, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the environment variables the AI's tools get.
    /// </summary>
    public string ToolVariables
    {
        get => toolVariables;
        set => Set(ref toolVariables, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the AI of new workspaces may edit images.
    /// </summary>
    public bool NewIsImageEditingAllowed
    {
        get => defaults.IsImageEditingAllowed;
        set
        {
            defaults = defaults with { IsImageEditingAllowed = value };
            Raise(nameof(NewIsImageEditingAllowed));
        }
    }

    /// <summary>
    /// Gets or sets the model new local workspaces start with; empty when none is chosen, without which there is no local workspace.
    /// </summary>
    public string LocalModel
    {
        get => LocalRun.Choice.Model ?? string.Empty;
        set
        {
            string? model = Blank(value ?? string.Empty);

            // The box writes back nothing while the list of names changes.
            if (value is not null && model != LocalRun.Choice.Model)
            {
                LocalRun.Show(LocalRun.Choice with { Model = model, Version = null });
                Raise(nameof(LocalModel));
            }
        }
    }

    /// <summary>
    /// Gets the version of Claude Code on the server, or <see langword="null" /> when it is not known.
    /// </summary>
    public string? ClaudeVersion => claudeVersion;

    /// <summary>
    /// Gets the version of Codex on the server, or <see langword="null" /> when it is not known.
    /// </summary>
    public string? CodexVersion => codexVersion;

    /// <summary>
    /// Gets the version of OpenCode on the server, or <see langword="null" /> when it is not known.
    /// </summary>
    public string? LocalVersion => localVersion;

    /// <summary>
    /// Gets the rows for the checkpoints of the local image server: the one for a quick image and the one for a fine image.
    /// </summary>
    public IReadOnlyList<ImageModelRowViewModel> ImageRows { get; } = [new("Fast"), new("Strong")];

    /// <summary>
    /// Gets the command that closes the screen, which first sends what was changed to the server; the screen stays open, showing why, when the server refuses it.
    /// </summary>
    public AsyncCommand CloseCommand { get; }

    /// <summary>
    /// Gets the command that asks the local model server which models it offers.
    /// </summary>
    public AsyncCommand RefreshLocalModelsCommand { get; }

    /// <summary>
    /// Gets the command that asks the image server which checkpoints it offers.
    /// </summary>
    public AsyncCommand RefreshImageModelsCommand { get; }

    /// <summary>
    /// Gets the models the local model server offered the last time they were refreshed.
    /// </summary>
    public IReadOnlyList<string> LocalModelNames => localModelNames;

    /// <summary>
    /// Gets the checkpoints the image server offered the last time they were refreshed.
    /// </summary>
    public IReadOnlyList<string> ImageModelNames => imageModelNames;

    /// <summary>
    /// Gets what the last action did, or <see langword="null" />.
    /// </summary>
    public string? Notice
    {
        get => notice;
        private set
        {
            if (Set(ref notice, value))
            {
                Raise(nameof(HasNotice));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether there is something to tell about the last action.
    /// </summary>
    public bool HasNotice => notice is not null;

    /// <summary>
    /// Gets or sets the provider new workspaces start with.
    /// </summary>
    public ServiceChoice SelectedDefault
    {
        get => selectedDefault;
        set
        {
            if (value is not null)
            {
                Set(ref selectedDefault, value);
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the git repository of new workspaces is tracked.
    /// </summary>
    public bool NewIsTracked
    {
        get => defaults.IsTracked;
        set
        {
            defaults = defaults with { IsTracked = value };
            Raise(nameof(NewIsTracked));
        }
    }

    /// <summary>
    /// Gets or sets whether the AI of new workspaces is sandboxed.
    /// </summary>
    public bool NewIsSandboxed
    {
        get => defaults.IsSandboxed;
        set
        {
            defaults = defaults with { IsSandboxed = value };
            Raise(nameof(NewIsSandboxed));
        }
    }

    /// <summary>
    /// Gets or sets whether the AI of new workspaces may use the web.
    /// </summary>
    public bool NewIsWebAllowed
    {
        get => defaults.IsWebAllowed;
        set
        {
            defaults = defaults with { IsWebAllowed = value };
            Raise(nameof(NewIsWebAllowed));
        }
    }

    /// <summary>
    /// Gets or sets whether the AI of new workspaces may generate images, which needs an image generation service below.
    /// </summary>
    public bool NewIsImageGenerationAllowed
    {
        get => defaults.IsImageGenerationAllowed;
        set
        {
            defaults = defaults with { IsImageGenerationAllowed = value };
            Raise(nameof(NewIsImageGenerationAllowed));
        }
    }

    /// <summary>
    /// Gets or sets whether the chat of new workspaces shows the work of the AI, its tool calls and results, dimmed; each workspace can change it afterwards.
    /// </summary>
    public bool NewShowWork
    {
        get => defaults.ShowWork;
        set
        {
            defaults = defaults with { ShowWork = value };
            Raise(nameof(NewShowWork));
        }
    }

    /// <summary>
    /// Gets or sets the standing instructions of new workspaces; empty for none.
    /// </summary>
    public string NewInstructions
    {
        get => defaults.Instructions;
        set
        {
            defaults = defaults with { Instructions = value ?? string.Empty };
            Raise(nameof(NewInstructions));
        }
    }

    /// <summary>
    /// Gets or sets the Claude Code executable.
    /// </summary>
    public string ClaudeCommand
    {
        get => claudeCommand;
        set => Set(ref claudeCommand, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the folder Claude Code keeps its configuration in; empty for its own default.
    /// </summary>
    public string ClaudeConfigFolder
    {
        get => claudeConfigFolder;
        set => Set(ref claudeConfigFolder, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets a new API key for Claude Code; empty keeps the key as it is.
    /// </summary>
    public string ClaudeApiKey
    {
        get => claudeApiKey;
        set => Set(ref claudeApiKey, value ?? string.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether the server holds an API key for Claude Code.
    /// </summary>
    public bool HasClaudeApiKey => hasClaudeApiKey;

    /// <summary>
    /// Gets or sets whether the server's Claude Code key is removed when saving.
    /// </summary>
    public bool ClearClaudeApiKey
    {
        get => clearClaudeApiKey;
        set => Set(ref clearClaudeApiKey, value);
    }

    /// <summary>
    /// Gets or sets the Codex executable.
    /// </summary>
    public string CodexCommand
    {
        get => codexCommand;
        set => Set(ref codexCommand, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the folder Codex keeps its configuration in; empty for its own default.
    /// </summary>
    public string CodexConfigFolder
    {
        get => codexConfigFolder;
        set => Set(ref codexConfigFolder, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets a new API key for Codex; empty keeps the key as it is.
    /// </summary>
    public string CodexApiKey
    {
        get => codexApiKey;
        set => Set(ref codexApiKey, value ?? string.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether the server holds an API key for Codex.
    /// </summary>
    public bool HasCodexApiKey => hasCodexApiKey;

    /// <summary>
    /// Gets or sets whether the server's Codex key is removed when saving.
    /// </summary>
    public bool ClearCodexApiKey
    {
        get => clearCodexApiKey;
        set => Set(ref clearCodexApiKey, value);
    }

    /// <summary>
    /// Gets or sets the OpenCode executable that runs the local models.
    /// </summary>
    public string LocalCommand
    {
        get => localCommand;
        set => Set(ref localCommand, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the address of the OpenAI compatible server that runs the local models.
    /// </summary>
    public string LocalServer
    {
        get => localServer;
        set => Set(ref localServer, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the Ollama executable Auto Remote starts when the model server is on this machine and not running.
    /// </summary>
    public string OllamaCommand
    {
        get => ollamaCommand;
        set => Set(ref ollamaCommand, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the image generation service.
    /// </summary>
    public Choice<ImageGenerationKind> SelectedImage
    {
        get => selectedImage;
        set
        {
            if (value is not null && Set(ref selectedImage, value))
            {
                Raise(nameof(UsesOpenAi));
                Raise(nameof(UsesLocalImages));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether images are generated by OpenAI.
    /// </summary>
    public bool UsesOpenAi => selectedImage.Value == ImageGenerationKind.OpenAi;

    /// <summary>
    /// Gets a value indicating whether images are generated by a local Stable Diffusion server.
    /// </summary>
    public bool UsesLocalImages => selectedImage.Value == ImageGenerationKind.Local;

    /// <summary>
    /// Gets or sets a new OpenAI API key for image generation; empty keeps the key as it is.
    /// </summary>
    public string OpenAiApiKey
    {
        get => openAiApiKey;
        set => Set(ref openAiApiKey, value ?? string.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether the server holds an OpenAI API key.
    /// </summary>
    public bool HasOpenAiApiKey => hasOpenAiApiKey;

    /// <summary>
    /// Gets or sets whether the server's OpenAI key is removed when saving.
    /// </summary>
    public bool ClearOpenAiApiKey
    {
        get => clearOpenAiApiKey;
        set => Set(ref clearOpenAiApiKey, value);
    }

    /// <summary>
    /// Gets or sets the address of the local Stable Diffusion server.
    /// </summary>
    public string LocalImageServer
    {
        get => localImageServer;
        set => Set(ref localImageServer, value ?? string.Empty);
    }

    /// <summary>
    /// Gets the update system whose manual check this screen offers, or <see langword="null" /> when there is none.
    /// </summary>
    public UpdateViewModel? Update { get; }

    /// <summary>
    /// Gets a value indicating whether this screen offers the manual update check.
    /// </summary>
    public bool HasUpdate => Update is not null;

    /// <summary>
    /// Gets the saved prompts every workspace offers, unless it turns one off.
    /// </summary>
    public SavedPromptListViewModel SavedPrompts { get; } = new();

    /// <summary>
    /// Gets or sets the name commits are made with in workspaces that set none.
    /// </summary>
    public string CommitName
    {
        get => commitName;
        set => Set(ref commitName, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the email that goes with <see cref="CommitName" />.
    /// </summary>
    public string CommitEmail
    {
        get => commitEmail;
        set => Set(ref commitEmail, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets how often, in minutes, the AI is told to report its status in every workspace that has no interval of its own; empty restores the default of 5.
    /// </summary>
    public decimal? StatusMinutes
    {
        get => statusMinutes;
        set => Set(ref statusMinutes, value);
    }

    /// <summary>
    /// Gets or sets the share, in percent, of a usage window of Claude Code at which the AI is told to pause its work in every workspace that uses it, which it is told to resume from once no window is at or past it; empty restores the default of 95.
    /// </summary>
    public decimal? ClaudeMaxWindowPercent
    {
        get => claudeMaxWindowPercent;
        set => Set(ref claudeMaxWindowPercent, value);
    }

    /// <summary>
    /// Gets or sets the share, in percent, of a usage window of OpenAI Codex at which the AI is told to pause its work in every workspace that uses it; empty restores the default of 95.
    /// </summary>
    public decimal? CodexMaxWindowPercent
    {
        get => codexMaxWindowPercent;
        set => Set(ref codexMaxWindowPercent, value);
    }

    /// <summary>
    /// Gets a value indicating whether the server cannot fully sandbox an AI.
    /// </summary>
    public bool IsSandboxPartial { get; private set; }

    /// <summary>
    /// Reads the environment from the server.
    /// </summary>
    /// <returns>A task that completes once the read has finished.</returns>
    public Task Load() => Task.WhenAll(Read(), IsolationSetup.Load(), ListModels(AiService.ClaudeCode), ListModels(AiService.Codex), ListModels(AiService.Local), ListModels(AiService.Copilot), ClaudeAccount.Load(), CodexAccount.Load(), CopilotAccount.Load(), LocalAccount.Load());

    /// <summary>
    /// Sends the edits still pending, as is done before the screen gives way to another.
    /// </summary>
    /// <returns><see langword="true" /> if there were none or the server took them; <see langword="false" /> when the screen should stay to show why not.</returns>
    public Task<bool> Leave() => Apply();

    // The list of one provider is no part of the settings, so one that cannot be read leaves the rest of the screen as it is.
    private async Task ListModels(AiService service)
    {
        ModelCatalog? listed;

        try
        {
            listed = await connection.ListModels(service, null, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
            return;
        }

        if (listed is null)
        {
            return;
        }

        switch (service)
        {
            case AiService.ClaudeCode:
                claudeVersion = listed.ToolVersion;
                ClaudeRun.List(listed);
                Raise(nameof(ClaudeVersion));
                break;
            case AiService.Copilot:
                copilotVersion = listed.ToolVersion;
                CopilotRun.List(listed);
                Raise(nameof(CopilotVersion));
                break;
            case AiService.Codex:
                codexVersion = listed.ToolVersion;
                CodexRun.List(listed);
                Raise(nameof(CodexVersion));
                break;
            default:
                localVersion = listed.ToolVersion;
                LocalRun.List(listed);
                Raise(nameof(LocalVersion));

                if (localModelNames.Count == 0)
                {
                    localModelNames = [.. listed.Models.Select(model => model.Id)];
                    Raise(nameof(LocalModelNames));
                }

                break;
        }
    }

    private async Task Read()
    {
        AiEnvironment? read = null;
        WorkspaceCatalog? catalog = null;

        if (await Attempt(async () =>
        {
            read = await connection.GetAiEnvironment(CancellationToken.None);
            catalog = await connection.ListWorkspaces(CancellationToken.None);
        }) && read is not null)
        {
            IsSandboxPartial = catalog?.IsSandboxPartial == true;
            Show(read);
        }
    }

    private double Percent(decimal? percent) => percent is { } value ? (double)Math.Clamp(Math.Round(value, 1), 1, 100) : 95;

    private string? KeyUpdate(string entered, bool clear) => clear ? string.Empty : entered.Trim().Length > 0 ? entered.Trim() : null;

    private string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private AiEnvironment Build()
    {
        return new AiEnvironment
        {
            DefaultService = selectedDefault.Service,
            ClaudeCommand = claudeCommand.Trim(),
            ClaudeConfigFolder = Blank(claudeConfigFolder),
            ClaudeApiKey = KeyUpdate(claudeApiKey, clearClaudeApiKey),
            CodexCommand = codexCommand.Trim(),
            CodexConfigFolder = Blank(codexConfigFolder),
            CodexApiKey = KeyUpdate(codexApiKey, clearCodexApiKey),
            LocalCommand = localCommand.Trim(),
            LocalServer = localServer.Trim(),
            OllamaCommand = ollamaCommand.Trim(),
            ImageGeneration = selectedImage.Value,
            OpenAiApiKey = KeyUpdate(openAiApiKey, clearOpenAiApiKey),
            LocalImageServer = localImageServer.Trim(),
            LocalImageModels = new() { Fast = ImageRows[0].Model.Trim(), Strong = ImageRows[1].Model.Trim() },
            ClaudeBaseUrl = claudeBaseUrl.Trim(),
            CodexBaseUrl = codexBaseUrl.Trim(),
            CopilotCommand = copilotCommand.Trim(),
            CopilotConfigFolder = Blank(copilotConfigFolder),
            CopilotApiKey = KeyUpdate(copilotApiKey, clearCopilotApiKey),
            CopilotMaxWindowPercent = Percent(copilotMaxWindowPercent),
            OpenAiImageUrl = openAiImageUrl.Trim(),
            OpenAiImageModels = new() { Fast = openAiFastModel.Trim(), Strong = openAiStrongModel.Trim() },
            ToolVariables = toolVariables.Trim(),
            NewWorkspaces = defaults with { Instructions = defaults.Instructions.Trim(), ClaudeRun = ClaudeRun.Choice, CodexRun = CodexRun.Choice, LocalRun = LocalRun.Choice, CopilotRun = CopilotRun.Choice },
            StatusMinutes = statusMinutes is { } minutes ? (int)Math.Clamp(Math.Round(minutes), 1, 1440) : 5,
            LocalWorkMode = selectedWorkMode.Value,
            ClaudeMaxWindowPercent = Percent(claudeMaxWindowPercent),
            CodexMaxWindowPercent = Percent(codexMaxWindowPercent),
            SavedPrompts = SavedPrompts.Build(),
            CommitName = Blank(commitName),
            CommitEmail = Blank(commitEmail)
        };
    }

    private void Show(AiEnvironment environment)
    {
        selectedDefault = Services.First(choice => choice.Service == environment.DefaultService);
        selectedImage = ImageKinds.First(choice => choice.Value == environment.ImageGeneration);
        claudeCommand = environment.ClaudeCommand;
        claudeConfigFolder = environment.ClaudeConfigFolder ?? string.Empty;
        claudeApiKey = string.Empty;
        hasClaudeApiKey = environment.HasClaudeApiKey;
        clearClaudeApiKey = false;
        codexCommand = environment.CodexCommand;
        codexConfigFolder = environment.CodexConfigFolder ?? string.Empty;
        codexApiKey = string.Empty;
        hasCodexApiKey = environment.HasCodexApiKey;
        clearCodexApiKey = false;
        localCommand = environment.LocalCommand;
        localServer = environment.LocalServer;
        ollamaCommand = environment.OllamaCommand;
        openAiApiKey = string.Empty;
        hasOpenAiApiKey = environment.HasOpenAiApiKey;
        clearOpenAiApiKey = false;
        localImageServer = environment.LocalImageServer;
        statusMinutes = environment.StatusMinutes;
        commitName = environment.CommitName ?? string.Empty;
        commitEmail = environment.CommitEmail ?? string.Empty;
        selectedWorkMode = WorkModes.First(choice => choice.Value == environment.LocalWorkMode);
        claudeMaxWindowPercent = (decimal)environment.ClaudeMaxWindowPercent;
        codexMaxWindowPercent = (decimal)environment.CodexMaxWindowPercent;
        SavedPrompts.Show(environment.SavedPrompts);
        defaults = environment.NewWorkspaces;
        ClaudeRun.Show(defaults.ClaudeRun);
        CodexRun.Show(defaults.CodexRun);
        LocalRun.Show(defaults.LocalRun);
        CopilotRun.Show(defaults.CopilotRun);
        claudeBaseUrl = environment.ClaudeBaseUrl;
        codexBaseUrl = environment.CodexBaseUrl;
        copilotCommand = environment.CopilotCommand;
        copilotConfigFolder = environment.CopilotConfigFolder ?? string.Empty;
        copilotApiKey = string.Empty;
        hasCopilotApiKey = environment.HasCopilotApiKey;
        clearCopilotApiKey = false;
        copilotMaxWindowPercent = (decimal)environment.CopilotMaxWindowPercent;
        openAiImageUrl = environment.OpenAiImageUrl;
        openAiFastModel = environment.OpenAiImageModels.Fast;
        openAiStrongModel = environment.OpenAiImageModels.Strong;
        toolVariables = environment.ToolVariables;

        foreach (ProviderAccountViewModel account in (ProviderAccountViewModel[])[ClaudeAccount, CodexAccount, CopilotAccount, LocalAccount])
        {
            account.Show(environment.Accounts);
        }
        ImageRows[0].Model = environment.LocalImageModels.Fast;
        ImageRows[1].Model = environment.LocalImageModels.Strong;
        baseline = Build();
        Raise(null);
    }

    private async Task<bool> Apply()
    {
        AiEnvironment wanted = Build();
        Notice = null;

        // A record compares its list as the one object it is, so the prompts are compared apart from the rest.
        if (baseline is null || wanted with { SavedPrompts = baseline.SavedPrompts } == baseline && wanted.SavedPrompts.SequenceEqual(baseline.SavedPrompts))
        {
            return true;
        }

        AiEnvironment? saved = null;

        if (await Attempt(async () => saved = await connection.SetAiEnvironment(wanted, CancellationToken.None)) && saved is not null)
        {
            Show(saved);
            return true;
        }

        return false;
    }

    private async Task Apart(Func<Task> change)
    {
        if (await Apply())
        {
            await change();
            await Read();
        }
    }

    private async Task RefreshLocal()
    {
        IReadOnlyList<string> found = [];
        Notice = null;

        if (await Attempt(async () => found = await connection.ListLocalModels(Blank(localServer), CancellationToken.None)))
        {
            localModelNames = found;
            Raise(nameof(LocalModelNames));
            Notice = found.Count == 0 ? "The server offers no models." : $"Found {found.Count} model{(found.Count == 1 ? string.Empty : "s")}.";
        }
    }

    private async Task RefreshImage()
    {
        IReadOnlyList<string> found = [];
        Notice = null;

        if (await Attempt(async () => found = await connection.ListImageModels(Blank(localImageServer), CancellationToken.None)))
        {
            imageModelNames = found;
            Raise(nameof(ImageModelNames));
            Notice = found.Count == 0 ? "The server offers no checkpoints." : $"Found {found.Count} checkpoint{(found.Count == 1 ? string.Empty : "s")}.";
        }
    }
}
