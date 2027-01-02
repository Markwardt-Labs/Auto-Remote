namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Owns the Live AI prompters of the server and the environment they run in, which the user sets from the clients and the server keeps in its data folder, replacing what the server config used to say about the AI. There are two over the same stored sessions: one for isolated workspaces, whose commands run in their machines, and one for everything else.
/// </summary>
internal interface IPrompterHost : IAsyncDisposable
{
    /// <summary>
    /// Gets the prompter for what needs no workspace, and for the sessions of every workspace that is not isolated.
    /// </summary>
    /// <exception cref="InvalidOperationException">The host was not configured yet.</exception>
    IPrompter Prompter { get; }

    /// <summary>
    /// Gives the prompter that opens the sessions of a folder.
    /// </summary>
    /// <param name="folder">The folder of the workspace.</param>
    /// <returns>The one whose commands run in the machine the folder is in, or <see cref="Prompter" />.</returns>
    IPrompter For(string folder);

    /// <summary>
    /// Gets the provider that new workspaces start with.
    /// </summary>
    AiService DefaultService { get; }

    /// <summary>
    /// Takes over the AI settings an older release kept in the server config when there is no stored environment yet, makes the prompter over the sessions in the data folder (Live AI upgrades the ones an earlier version stored itself) and applies the environment the server kept, which also holds what every new session starts with.
    /// </summary>
    /// <param name="config">The server settings.</param>
    /// <param name="cancellation">Cancels the read of the stored environment.</param>
    Task Configure(ServerConfig config, CancellationToken cancellation);

    /// <summary>
    /// Reads the environment, without the API keys.
    /// </summary>
    /// <returns>The environment.</returns>
    AiEnvironment Get();

    /// <summary>
    /// Replaces the environment, keeps it and applies it to the prompter.
    /// </summary>
    /// <param name="environment">The new environment; an API key that is <see langword="null" /> stays as it is and an empty one removes it.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The environment as it now is, without the API keys.</returns>
    /// <exception cref="RequestException">The environment is not valid.</exception>
    Task<AiEnvironment> Set(AiEnvironment environment, CancellationToken cancellation);

    /// <summary>
    /// Writes the instructions every AI gets from the server itself, which the user does not see.
    /// </summary>
    /// <param name="note">What else the AI has to know about where it works, or <see langword="null" />.</param>
    /// <returns>The instructions.</returns>
    string Instructions(string? note = null);

    /// <summary>
    /// Takes the instructions an earlier release put in front of the user's own off what a session was stored with.
    /// </summary>
    /// <param name="stored">The instructions of the session.</param>
    /// <returns>The user's own instructions, or <see langword="null" /> when there are none.</returns>
    string? UserInstructions(string? stored);

    /// <summary>
    /// Continues the AI session of a workspace, in the folder it is in now, or makes one that starts as <see cref="CreateSession(string, AiService, string?, CancellationToken)" /> makes it when there is none to continue.
    /// </summary>
    /// <param name="sessionId">The session, or <see langword="null" /> when the workspace has none.</param>
    /// <param name="folder">The folder of the workspace.</param>
    /// <param name="service">The provider.</param>
    /// <param name="options">What the session is opened with.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The open session and whether it is new.</returns>
    /// <exception cref="RequestException">The session cannot be opened.</exception>
    Task<PromptOpened> OpenSession(string? sessionId, string folder, AiService service, PromptSessionOptions options, CancellationToken cancellation);

    /// <summary>
    /// Makes the AI session of a new workspace: in the folder, on the provider, on an API key of its own when one is given (which Live AI stores with the session; the server keeps no copy), with the model and effort new workspaces start with, the shell, the web and, when the environment has an image service, image generation on, no sandbox, and the instructions of the environment. The session is closed again; it is loaded when it is first used.
    /// </summary>
    /// <param name="folder">The folder of the workspace.</param>
    /// <param name="service">The provider.</param>
    /// <param name="apiKey">The API key of the session, or <see langword="null" /> for the key of the environment.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The identifier of the session.</returns>
    /// <exception cref="RequestException">The provider takes no API key, the folder does not exist, or the session cannot be made, such as on a local server no model is chosen for.</exception>
    Task<string> CreateSession(string folder, AiService service, string? apiKey, CancellationToken cancellation);

    /// <summary>
    /// Tells Live AI that a session's workspace is in another folder now, which it tracks without loading the session, so it works when the old folder is gone. Nothing on disk is moved. The session must not be open.
    /// </summary>
    /// <param name="sessionId">The session.</param>
    /// <param name="folder">The existing folder that is the workspace now.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <exception cref="RequestException">The folder does not exist, or the session cannot be moved.</exception>
    Task MoveSession(string sessionId, string folder, CancellationToken cancellation);

    /// <summary>
    /// Gives a session an earlier version of Live AI stored what the server ran every session with before sessions kept their own settings, which that version never stored, so that the workspace keeps working as it did: the shell, the web and the files outside the workspace allowed, and image generation when the environment has an image service. These do not follow the defaults of new workspaces, which are for workspaces that did not exist yet. The session must not be open.
    /// </summary>
    /// <param name="sessionId">The session.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <exception cref="RequestException">The session cannot be loaded.</exception>
    Task Adopt(string sessionId, CancellationToken cancellation);

    /// <summary>
    /// Makes the setup of a provider.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="apiKey">The API key of the session, or <see langword="null" /> for the key of the environment.</param>
    /// <returns>The setup, with nothing else chosen.</returns>
    /// <exception cref="RequestException">An API key was given for a provider that takes none.</exception>
    PromptSetup Setup(AiService service, string? apiKey = null);

    /// <summary>
    /// Asks the model server which models it offers.
    /// </summary>
    /// <param name="server">The address of the server, or <see langword="null" /> for the one of the environment.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The names of the models.</returns>
    /// <exception cref="RequestException">The address is not valid or the server could not be asked.</exception>
    Task<IReadOnlyList<string>> ListLocalModels(string? server, CancellationToken cancellation);

    /// <summary>
    /// Asks the Stable Diffusion server which checkpoints it offers.
    /// </summary>
    /// <param name="server">The address of the server, or <see langword="null" /> for the one of the environment.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The names of the checkpoints.</returns>
    /// <exception cref="RequestException">The address is not valid or the server could not be asked.</exception>
    Task<IReadOnlyList<string>> ListImageModels(string? server, CancellationToken cancellation);

    /// <summary>
    /// Lists the models a provider offers in the environment, with their versions and effort levels, and reads the version of its tool.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="cancellation">Cancels the calls.</param>
    /// <returns>The models, which are none when the provider cannot be asked and Live AI knows none.</returns>
    Task<ModelCatalog> ListModels(AiService service, CancellationToken cancellation);

    /// <summary>
    /// Makes an AI session like <see cref="CreateSession(string, AiService, string?, CancellationToken)" /> that works with an account the server keeps.
    /// </summary>
    /// <param name="folder">The workspace folder.</param>
    /// <param name="service">The provider.</param>
    /// <param name="apiKey">A key of its own, or <see langword="null" />.</param>
    /// <param name="account">The identifier of the account.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The identifier of the session.</returns>
    Task<string> CreateSession(string folder, AiService service, string? apiKey, string account, CancellationToken cancellation);

    /// <summary>
    /// Gets the setup of a provider for an account the server keeps.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The identifier of the account.</param>
    /// <returns>The setup.</returns>
    PromptSetup AccountSetup(AiService service, string account);

    /// <summary>
    /// Changes what the server itself keeps in the environment, such as the accounts.
    /// </summary>
    /// <param name="change">Makes the new environment from the one kept.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The environment as clients see it.</returns>
    Task<AiEnvironment> Change(Func<AiEnvironment, AiEnvironment> change, CancellationToken cancellation);

    /// <summary>
    /// Lists the models a provider offers to an account the server keeps.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The identifier of the account.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The models.</returns>
    Task<ModelCatalog> ListModels(AiService service, string account, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class PrompterHost(Func<string, PromptEnvironment, IPrompter>? createPrompter = null, IIsolation? isolation = null) : IPrompterHost
{
    private readonly Func<string, PromptEnvironment, IPrompter> create = createPrompter ?? ((folder, environment) => new Prompter(folder, environment: environment));

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IBuiltInInstructions builtIn = new BuiltInInstructions();

    private readonly IStoredFile stored = new StoredFile([UpgradeToSavedPrompts, RenameSimpleTracking, UpgradeToModelChoices, UpgradeToTwoImageModels], true);

    private IPrompter? prompter;

    private IPrompter? isolated;

    private string? applied;

    private string? file;

    private string dataFolder = string.Empty;

    private readonly AiEnvironment defaults = new();

    private AiEnvironment kept = new();

    /// <inheritdoc />
    public IPrompter Prompter => prompter ?? throw new InvalidOperationException("The AI is not set up yet.");

    /// <inheritdoc />
    public IPrompter For(string folder) => isolated is not null && isolation?.Contains(folder) == true ? isolated : Prompter;

    /// <inheritdoc />
    public AiService DefaultService => kept.DefaultService;

    /// <inheritdoc />
    public async Task Configure(ServerConfig config, CancellationToken cancellation)
    {
        file = Path.Combine(config.DataFolder, "environment.json");
        dataFolder = config.DataFolder;
        bool stored = File.Exists(file);
        kept = await Read(cancellation);

        if (!stored && Imported(config) is { } imported)
        {
            kept = imported;
            await Write(kept, cancellation);
        }

        string folder = Path.Combine(config.DataFolder, "liveai");
        PromptEnvironment environment = Build(kept);
        prompter = create(folder, environment);
        isolated = isolation is null ? null : create(folder, Isolated(environment));
        applied = Facts(kept);
    }

    /// <inheritdoc />
    public string Instructions(string? note = null) => builtIn.Compose(note);

    /// <inheritdoc />
    public string? UserInstructions(string? stored) => builtIn.Visible(stored);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (IPrompter open in new[] { prompter, isolated }.OfType<IPrompter>())
        {
            await open.DisposeAsync();
        }
    }

    /// <inheritdoc />
    public AiEnvironment Get() => kept with { ClaudeApiKey = null, CodexApiKey = null, OpenAiApiKey = null, HasClaudeApiKey = !string.IsNullOrEmpty(kept.ClaudeApiKey), HasCodexApiKey = !string.IsNullOrEmpty(kept.CodexApiKey), HasOpenAiApiKey = !string.IsNullOrEmpty(kept.OpenAiApiKey), CopilotApiKey = null, HasCopilotApiKey = !string.IsNullOrEmpty(kept.CopilotApiKey) };

    /// <inheritdoc />
    public async Task<AiEnvironment> Set(AiEnvironment environment, CancellationToken cancellation)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            AiEnvironment given = environment with
            {
                ClaudeCommand = environment.ClaudeCommand ?? string.Empty,
                CodexCommand = environment.CodexCommand ?? string.Empty,
                LocalCommand = environment.LocalCommand ?? string.Empty,
                LocalServer = environment.LocalServer ?? string.Empty,
                OllamaCommand = environment.OllamaCommand ?? string.Empty,
                LocalImageServer = environment.LocalImageServer ?? string.Empty,
                LocalImageModels = environment.LocalImageModels ?? new ImageModelNames(),
                ClaudeBaseUrl = environment.ClaudeBaseUrl?.Trim() ?? string.Empty,
                CodexBaseUrl = environment.CodexBaseUrl?.Trim() ?? string.Empty,
                CopilotCommand = environment.CopilotCommand?.Trim() is { Length: > 0 } copilot ? copilot : defaults.CopilotCommand,
                OpenAiImageUrl = environment.OpenAiImageUrl?.Trim() ?? string.Empty,
                OpenAiImageModels = environment.OpenAiImageModels ?? new ImageModelNames { Fast = string.Empty, Strong = string.Empty },
                ToolVariables = environment.ToolVariables?.Trim() ?? string.Empty,
                NewWorkspaces = environment.NewWorkspaces ?? new WorkspaceDefaults()
            };
            AiEnvironment next = given with
            {
                ClaudeApiKey = Merge(environment.ClaudeApiKey, kept.ClaudeApiKey),
                CodexApiKey = Merge(environment.CodexApiKey, kept.CodexApiKey),
                OpenAiApiKey = Merge(environment.OpenAiApiKey, kept.OpenAiApiKey),
                CopilotApiKey = Merge(environment.CopilotApiKey, kept.CopilotApiKey),
                CopilotConfigFolder = Blank(environment.CopilotConfigFolder),
                // The accounts are the server's to keep, whatever a client sends back.
                Accounts = kept.Accounts,
                ClaudeConfigFolder = Blank(environment.ClaudeConfigFolder),
                CodexConfigFolder = Blank(environment.CodexConfigFolder),
                NewWorkspaces = Cleaned(given.NewWorkspaces),
                LegacyLocalModels = kept.LegacyLocalModels,
                // A request that leaves the list out reads as holding the very list a new server starts with, which is not to replace the one kept.
                SavedPrompts = (environment.SavedPrompts is null || ReferenceEquals(environment.SavedPrompts, SavedPrompt.Defaults) ? kept.SavedPrompts : environment.SavedPrompts).Checked(),
                ClaudeCommand = given.ClaudeCommand.Trim(),
                CodexCommand = given.CodexCommand.Trim(),
                LocalCommand = given.LocalCommand.Trim(),
                LocalServer = given.LocalServer.Trim(),
                OllamaCommand = string.IsNullOrWhiteSpace(given.OllamaCommand) ? defaults.OllamaCommand : given.OllamaCommand.Trim(),
                CommitName = Blank(environment.CommitName)?.Trim(),
                CommitEmail = Blank(environment.CommitEmail)?.Trim(),
                LocalImageServer = given.LocalImageServer.Trim()
            };
            Check(next);
            Apply(next);
            kept = next;
            await Write(next, cancellation);

            return Get();
        }
        finally
        {
            writing.Release();
        }
    }

    /// <inheritdoc />
    public Task<string> CreateSession(string folder, AiService service, string? apiKey, CancellationToken cancellation) => Create(folder, service, Setup(service, apiKey), cancellation);

    /// <inheritdoc />
    public Task<string> CreateSession(string folder, AiService service, string? apiKey, string account, CancellationToken cancellation)
    {
        PromptSetup setup = WithKey(AccountSetup(service, account), service, apiKey);
        return Create(folder, service, setup, cancellation);
    }

    private async Task<string> Create(string folder, AiService service, PromptSetup given, CancellationToken cancellation)
    {
        PromptSetup setup = Linked(given, isolation?.Contains(folder) == true) with { WorkspacePath = folder };

        try
        {
            await using IPromptSession session = await For(folder).Create(setup, Defaults(service), cancellation);
            return session.Id;
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw exception.Reported();
        }
    }

    /// <inheritdoc />
    public async Task<PromptOpened> OpenSession(string? sessionId, string folder, AiService service, PromptSessionOptions options, CancellationToken cancellation)
    {
        try
        {
            PromptSetup? stored = sessionId is null ? null : await Stored(sessionId, cancellation);
            // A session keeps the key and the model it was made with, while the model server is the one of the environment.
            PromptSetup setup = stored switch
            {
                LocalSetup local => local with { Server = Server() },
                { } known => Linked(known, isolation?.Contains(folder) == true),
                _ => Linked(Setup(service), isolation?.Contains(folder) == true)
            };
            PromptOpened opened = await For(folder).LoadOrCreate(stored is null ? null : sessionId, setup with { WorkspacePath = folder }, options, cancellation);

            if (opened.IsNew)
            {
                opened.Session.Apply(Defaults(service));
            }

            return opened;
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw exception.Reported();
        }
    }

    private async Task<PromptSetup?> Stored(string sessionId, CancellationToken cancellation)
    {
        try
        {
            return (await Prompter.Read(sessionId, cancellation)).Setup;
        }
        catch (PromptException exception) when (exception.Failure.Kind == PromptFailureKind.NotFound)
        {
            return null;
        }
    }

    private PromptSessionOptions Defaults(AiService service)
    {
        WorkspaceDefaults defaults = kept.NewWorkspaces;
        RunChoice run = defaults.Of(service);
        string instructions = defaults.Instructions.Trim();
        return new()
        {
            Model = run.Target,
            Effort = run.EffortTarget ?? PromptEffort.High,
            IsShellAllowed = !defaults.IsSandboxed,
            IsSystemAccessAllowed = !defaults.IsSandboxed,
            IsWebAllowed = defaults.IsWebAllowed,
            IsImageGenerationAllowed = defaults.IsImageGenerationAllowed,
            IsImageEditingAllowed = defaults.IsImageEditingAllowed,
            Instructions = instructions.Length > 0 ? instructions : null
        };
    }

    /// <inheritdoc />
    public async Task MoveSession(string sessionId, string folder, CancellationToken cancellation)
    {
        try
        {
            await Prompter.Move(sessionId, folder, cancellation);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw exception.Reported();
        }
    }

    /// <inheritdoc />
    public async Task Adopt(string sessionId, CancellationToken cancellation)
    {
        try
        {
            PromptSessionOptions options = new() { IsShellAllowed = true, IsWebAllowed = true, IsSystemAccessAllowed = true, IsImageGenerationAllowed = kept.ImageGeneration != ImageGenerationKind.None };
            await using IPromptSession session = await Prompter.Load(sessionId, options, cancellation);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw exception.Reported();
        }
    }

    /// <inheritdoc />
    public PromptSetup Setup(AiService service, string? apiKey = null)
    {
        string? key = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();

        if (key is not null && !service.TakesApiKey())
        {
            throw new RequestException($"{service.Label()} takes no API key.");
        }

        return service switch
        {
            AiService.Codex => new CodexSetup { ApiKey = key },
            AiService.Copilot => new CopilotSetup { ApiKey = key },
            AiService.Local => new LocalSetup { Server = Server(), Model = kept.NewWorkspaces.LocalRun.Model },
            _ => new ClaudeSetup { ApiKey = key }
        };
    }

    /// <inheritdoc />
    public PromptSetup AccountSetup(AiService service, string account)
    {
        // Each account has a folder of its own, which the tool keeps its sign-in and its conversations in.
        string folder = Path.Combine(dataFolder, "accounts", service.ToString(), account);

        return Setup(service) switch
        {
            ClaudeSetup claude => claude with { Account = folder },
            CodexSetup codex => codex with { Account = folder },
            CopilotSetup copilot => copilot with { Account = folder },
            _ => throw new RequestException($"{service.Label()} has no accounts.")
        };
    }

    /// <inheritdoc />
    public async Task<AiEnvironment> Change(Func<AiEnvironment, AiEnvironment> change, CancellationToken cancellation)
    {
        await writing.WaitAsync(cancellation);

        try
        {
            AiEnvironment next = change(kept);
            Apply(next);
            kept = next;
            await Write(next, cancellation);
            return Get();
        }
        finally
        {
            writing.Release();
        }
    }

    private PromptSetup WithKey(PromptSetup setup, AiService service, string? apiKey)
    {
        string? key = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();

        return setup switch
        {
            ClaudeSetup claude => claude with { ApiKey = key },
            CodexSetup codex => codex with { ApiKey = key },
            CopilotSetup copilot => copilot with { ApiKey = key },
            _ => key is null ? setup : throw new RequestException($"{service.Label()} takes no API key.")
        };
    }

    // The linked services chosen for the account are given to its workspaces, but none to an isolated one, which is to reach nothing beyond its machine.
    private PromptSetup Linked(PromptSetup setup, bool isolated)
    {
        IReadOnlyList<string>? Chosen(AiService service, string? folder)
        {
            string id = folder is null ? string.Empty : Path.GetFileName(folder);
            return !isolated && kept.Accounts.FirstOrDefault(account => account.Service == service && account.Id == id) is { Connectors.Count: > 0 } found ? found.Connectors : null;
        }

        return setup switch
        {
            ClaudeSetup claude => claude with { Connectors = Chosen(AiService.ClaudeCode, claude.Account) },
            CodexSetup codex => codex with { Connectors = Chosen(AiService.Codex, codex.Account) },
            _ => setup
        };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ListLocalModels(string? server, CancellationToken cancellation)
        => List(server ?? kept.LocalServer, async address => (await Prompter.ListModels(new LocalSetup { Server = address }, cancellation)).Models.Select(model => model.Id), cancellation);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ListImageModels(string? server, CancellationToken cancellation)
        => List(server ?? kept.LocalImageServer, async address => (await Prompter.ListModels(new LocalImageSetup { Server = address }, cancellation)).Select(model => model.Id), cancellation);

    /// <inheritdoc />
    public Task<ModelCatalog> ListModels(AiService service, CancellationToken cancellation) => ListModels(service, Setup(service), cancellation);

    /// <inheritdoc />
    public Task<ModelCatalog> ListModels(AiService service, string account, CancellationToken cancellation) => ListModels(service, AccountSetup(service, account), cancellation);

    private async Task<ModelCatalog> ListModels(AiService service, PromptSetup setup, CancellationToken cancellation)
    {
        Task<string?> version = ToolVersion(setup, cancellation);
        IReadOnlyList<PromptModelChoice> choices;

        try
        {
            choices = (await Prompter.ListModels(setup, cancellation)).Models;
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            choices = [];
        }

        return new ModelCatalog { Service = service, ToolVersion = await version, Models = [.. choices.Select(choice => new AiModel { Id = choice.Id, Name = choice.Name, Latest = Version(choice.Latest), Versions = [.. choice.Versions.Select(Version)] })] };
    }

    private async Task<string?> ToolVersion(PromptSetup setup, CancellationToken cancellation)
    {
        try
        {
            return (await Prompter.GetStatus(setup, cancellation)).Version?.ToString();
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            return null;
        }
    }

    private AiModelVersion Version(PromptModelVersion version) => new() { Number = version.Number, Efforts = version.Efforts, DefaultEffort = version.DefaultEffort };

    // A blank model is none, and a client of an earlier release sends none of them at all.
    private WorkspaceDefaults Cleaned(WorkspaceDefaults given)
    {
        WorkspaceDefaults standard = new();

        RunChoice Clean(RunChoice? run, RunChoice otherwise, bool needsModel) => new() { Model = Blank(run?.Model) ?? (needsModel ? otherwise.Model : null), Version = Blank(run?.Version), Effort = Blank(run?.Effort) ?? otherwise.Effort };

        return given with
        {
            Instructions = (given.Instructions ?? string.Empty).Trim(),
            ClaudeRun = Clean(given.ClaudeRun, standard.ClaudeRun, true),
            CodexRun = Clean(given.CodexRun, standard.CodexRun, true),
            LocalRun = Clean(given.LocalRun, standard.LocalRun, false),
            CopilotRun = Clean(given.CopilotRun, standard.CopilotRun, false)
        };
    }

    private async Task<IReadOnlyList<string>> List(string server, Func<Uri, Task<IEnumerable<string>>> list, CancellationToken cancellation)
    {
        Uri address = Address(server, "The address of the server");

        try
        {
            return [.. await list(address)];
        }
        catch (PromptException exception)
        {
            cancellation.ThrowIfCancellationRequested();
            throw new RequestException($"The server at {address} could not be asked for its models: {exception.Message}");
        }
    }

    private Uri Server() => Address(kept.LocalServer, "The address of the model server");

    private string? Merge(string? given, string? current) => given is null ? current : given.Length == 0 ? null : given.Trim();

    private string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private Uri Address(string text, string what)
        => Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https" ? address : throw new RequestException($"{what} must be an http or https address.");

    private void Check(AiEnvironment environment)
    {
        if (!Enum.IsDefined(environment.LocalWorkMode))
        {
            throw new RequestException("Choose how local AI work runs.");
        }

        if (CommitIdentity.Problem(environment.CommitName, environment.CommitEmail) is { } problem)
        {
            throw new RequestException(problem);
        }

        if (environment.StatusMinutes is < 1 or > 1440)
        {
            throw new RequestException("The status interval must be from 1 to 1440 minutes.");
        }

        foreach (AiService service in Enum.GetValues<AiService>().Where(service => service.ReportsUsage()))
        {
            double max = environment.MaxWindowPercentOf(service)!.Value;

            if (double.IsNaN(max) || max is < 1 or > 100)
            {
                throw new RequestException($"The maximum usage window limit of {service.Label()} must be from 1 to 100 percent.");
            }
        }

        foreach (RunChoice run in Enum.GetValues<AiService>().Select(environment.NewWorkspaces.Of))
        {
            if (run.Problem is { } wrong)
            {
                throw new RequestException(wrong);
            }
        }

        if (!Enum.IsDefined(environment.DefaultService) || !Enum.IsDefined(environment.ImageGeneration))
        {
            throw new RequestException("The provider or the image generation service is not one the server knows.");
        }

        foreach ((string command, string what) in new[] { (environment.ClaudeCommand, "Claude Code"), (environment.CodexCommand, "Codex"), (environment.CopilotCommand, "GitHub Copilot"), (environment.LocalCommand, "OpenCode") })
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new RequestException($"The command of {what} is empty.");
            }
        }

        Address(environment.LocalServer, "The address of the model server");

        foreach ((string address, string what) in new[] { (environment.ClaudeBaseUrl, "The server address of Claude Code"), (environment.CodexBaseUrl, "The server address of Codex"), (environment.OpenAiImageUrl, "The server address of OpenAI images") })
        {
            if (address.Length > 0)
            {
                Address(address, what);
            }
        }

        if (string.IsNullOrWhiteSpace(environment.OpenAiImageModels.Fast) != string.IsNullOrWhiteSpace(environment.OpenAiImageModels.Strong))
        {
            throw new RequestException("Name both the fast and the strong OpenAI image model, or neither.");
        }

        Variables(environment.ToolVariables);

        if (environment.ImageGeneration == ImageGenerationKind.OpenAi && string.IsNullOrEmpty(environment.OpenAiApiKey))
        {
            throw new RequestException("Image generation with OpenAI needs an API key.");
        }

        if (environment.ImageGeneration == ImageGenerationKind.Local)
        {
            Address(environment.LocalImageServer, "The address of the image server");

            if (string.IsNullOrWhiteSpace(environment.LocalImageModels.Fast) || string.IsNullOrWhiteSpace(environment.LocalImageModels.Strong))
            {
                throw new RequestException("Local image generation needs both the fast and the strong checkpoint.");
            }
        }
    }

    // An open session keeps the environment it was opened in, so one is only made when something in it changed.
    private void Apply(AiEnvironment environment)
    {
        string facts = Facts(environment);

        if (facts != applied)
        {
            PromptEnvironment built = Build(environment);
            Prompter.Reconfigure(built);
            isolated?.Reconfigure(Isolated(built));
            applied = facts;
        }
    }

    private string Facts(AiEnvironment environment) => JsonSerializer.Serialize(new object?[]
    {
        environment.ClaudeCommand, environment.ClaudeConfigFolder, environment.ClaudeApiKey, environment.CodexCommand, environment.CodexConfigFolder, environment.CodexApiKey, environment.LocalCommand, environment.LocalServer, environment.OllamaCommand,
        environment.LocalWorkMode, environment.ImageGeneration, environment.OpenAiApiKey, environment.LocalImageServer, environment.LocalImageModels.Fast, environment.LocalImageModels.Strong,
        environment.ClaudeBaseUrl, environment.CodexBaseUrl, environment.CopilotCommand, environment.CopilotConfigFolder, environment.CopilotApiKey, environment.OpenAiImageUrl, environment.OpenAiImageModels.Fast, environment.OpenAiImageModels.Strong, environment.ToolVariables,
        // Open sessions take up a change of the linked services when they are opened again, as with the rest.
        environment.Accounts
    });

    private PromptEnvironment Build(AiEnvironment environment)
    {
        Uri server = Address(environment.LocalServer, "The address of the model server");
        return new()
        {
            ClaudeCommand = environment.ClaudeCommand.Trim(),
            ClaudeConfigFolder = environment.ClaudeConfigFolder,
            ClaudeApiKey = environment.ClaudeApiKey,
            CodexCommand = environment.CodexCommand.Trim(),
            CodexConfigFolder = environment.CodexConfigFolder,
            CodexApiKey = environment.CodexApiKey,
            ClaudeBaseUrl = OptionalAddress(environment.ClaudeBaseUrl),
            CodexBaseUrl = OptionalAddress(environment.CodexBaseUrl),
            CopilotCommand = environment.CopilotCommand.Trim(),
            CopilotConfigFolder = environment.CopilotConfigFolder,
            CopilotApiKey = environment.CopilotApiKey,
            ToolVariables = Variables(environment.ToolVariables),
            LocalCommand = environment.LocalCommand.Trim(),
            LocalPrompts = environment.LocalWorkMode == LocalWorkMode.Simultaneous ? int.MaxValue : 1,
            LocalServerCommands = server.IsLoopback ? new Dictionary<Uri, string> { [server] = Serve(environment.OllamaCommand, server) } : new Dictionary<Uri, string>(),
            LocalServerStartLimit = TimeSpan.FromSeconds(30),
            ImageGeneration = environment.ImageGeneration switch
            {
                ImageGenerationKind.OpenAi => new OpenAiImageSetup { ApiKey = environment.OpenAiApiKey!, BaseUrl = OptionalAddress(environment.OpenAiImageUrl), Models = environment.OpenAiImageModels.Fast.Length > 0 ? new PromptImageModels { Fast = environment.OpenAiImageModels.Fast.Trim(), Strong = environment.OpenAiImageModels.Strong.Trim() } : null },
                ImageGenerationKind.Local => new LocalImageSetup { Server = Address(environment.LocalImageServer, "The address of the image server"), Models = new PromptImageModels { Fast = environment.LocalImageModels.Fast.Trim(), Strong = environment.LocalImageModels.Strong.Trim() } },
                _ => null
            }
        };
    }

    private PromptEnvironment Isolated(PromptEnvironment environment) => environment with { ToolProcesses = isolation, FileToolCommand = isolation!.FileToolCommand };

    // Ollama gives up on a model that loads slowly unless it is told not to.
    private string Serve(string command, Uri server)
    {
        string program = string.IsNullOrWhiteSpace(command) ? defaults.OllamaCommand : command.Trim();
        (string Name, string Value)[] variables = [("OLLAMA_HOST", $"{server.Host}:{server.Port}"), ("OLLAMA_LOAD_TIMEOUT", "0")];
        return OperatingSystem.IsWindows()
            ? $"{string.Concat(variables.Select(variable => $"set \"{variable.Name}={variable.Value}\" && "))}\"{program}\" serve"
            : $"{string.Concat(variables.Select(variable => $"{variable.Name}='{variable.Value}' "))}exec '{program.Replace("'", "'\\''")}' serve";
    }

    private IReadOnlyDictionary<string, string?> Variables(string lines)
    {
        Dictionary<string, string?> variables = [];

        foreach (string line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int separator = line.IndexOf('=');
            variables[separator > 0 && Regex.IsMatch(line[..separator], "^[A-Za-z_][A-Za-z0-9_]*$") ? line[..separator] : throw new RequestException("Each environment variable is a line such as NAME=value.")] = line[(separator + 1)..];
        }

        return variables;
    }

    private Uri? OptionalAddress(string text) => text.Length > 0 ? Address(text, "The server address") : null;

    private AiEnvironment? Imported(ServerConfig config)
    {
        string? Text(string name) => config.Other?.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.String } value && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()!.Trim() : null;

        string? claude = Text("claudeCommand");
        string? codex = Text("codexCommand");
        string? local = Text("openCodeCommand");
        string? server = Text("localModelUrl");
        bool valid = server is not null && Uri.TryCreate(server, UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https";

        if (claude is null && codex is null && local is null && !valid)
        {
            return null;
        }

        AiEnvironment defaults = new();
        return defaults with { ClaudeCommand = claude ?? defaults.ClaudeCommand, CodexCommand = codex ?? defaults.CodexCommand, LocalCommand = local ?? defaults.LocalCommand, LocalServer = valid ? server! : defaults.LocalServer };
    }

    // The review and expand prompts become the first two saved prompts, with the texts they had.
    private static void UpgradeToSavedPrompts(JsonObject content)
    {
        JsonArray prompts = [];

        foreach ((string field, SavedPrompt standard) in new[] { ("reviewPrompt", SavedPrompt.DefaultReview), ("expandPrompt", SavedPrompt.DefaultExpand) })
        {
            string? prompt = content[field] is JsonValue value && value.TryGetValue(out string? text) ? text?.Trim() : null;
            content.Remove(field);
            prompts.Add(new JsonObject { ["id"] = standard.Id, ["name"] = standard.Name, ["prompt"] = string.IsNullOrEmpty(prompt) ? standard.Prompt : prompt });
        }

        content["savedPrompts"] = prompts;
    }

    // A capability and an effort give way to a model and an effort level for each provider, and the four local models to one default, the balanced one.
    private static void UpgradeToModelChoices(JsonObject content)
    {
        string Text(JsonObject? from, string name) => from?[name] is JsonValue value && value.TryGetValue(out string? text) ? text?.Trim() ?? string.Empty : string.Empty;

        JsonObject? slots = content["localModels"] as JsonObject;
        content.Remove("localModels");
        JsonObject? defaults = content["newWorkspaces"] as JsonObject;
        string capability = Text(defaults, "capability");
        string effort = Text(defaults, "effort").ToLowerInvariant();
        string local = new[] { "balanced", "strong", "max", "fast" }.Select(slot => Text(slots, slot)).FirstOrDefault(name => name.Length > 0) ?? string.Empty;

        if (local.Length > 0)
        {
            content["legacyLocalModels"] = slots!.DeepClone();
        }

        if (defaults is null)
        {
            if (local.Length == 0)
            {
                return;
            }

            content["newWorkspaces"] = defaults = [];
        }

        defaults.Remove("capability");
        defaults.Remove("effort");
        JsonObject Run(string? model)
        {
            JsonObject run = new() { ["effort"] = effort.Length > 0 ? effort : "high" };

            if (!string.IsNullOrEmpty(model))
            {
                run["model"] = model;
            }

            return run;
        }

        string chosen = capability.Length > 0 ? capability : "Balanced";
        defaults["claudeRun"] = Run(AiService.ClaudeCode.ModelOf(chosen));
        defaults["codexRun"] = Run(AiService.Codex.ModelOf(chosen));
        defaults["localRun"] = Run(local);
    }

    // Tracking of new workspaces became on or off, and the four image models became a fast and a strong one.
    private static void UpgradeToTwoImageModels(JsonObject content)
    {
        string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;

        if (content["newWorkspaces"] is JsonObject defaults)
        {
            defaults["isTracked"] = Text(defaults["tracking"]) != "None";
            defaults.Remove("tracking");
        }

        if (content["localImageModels"] is JsonObject models)
        {
            string First(params string[] slots) => slots.Select(slot => Text(models[slot])).FirstOrDefault(name => name is not null) ?? string.Empty;

            content["localImageModels"] = new JsonObject { ["fast"] = First("fast", "balanced", "strong", "max"), ["strong"] = First("strong", "max", "balanced", "fast") };
        }
    }

    // The managed tracking mode was saved as Simple.
    private static void RenameSimpleTracking(JsonObject content)
    {
        if (content["newWorkspaces"] is JsonObject defaults && defaults["tracking"]?.GetValue<string>() == "Simple")
        {
            defaults["tracking"] = "Managed";
        }
    }

    private async Task<AiEnvironment> Read(CancellationToken cancellation)
    {
        try
        {
            if (file is not null && await stored.Read(file, cancellation) is { } content)
            {
                return content.Deserialize<AiEnvironment>(options) ?? new AiEnvironment();
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException and not NewerFileException or UnauthorizedAccessException)
        {
        }

        return new AiEnvironment();
    }

    private async Task Write(AiEnvironment environment, CancellationToken cancellation)
    {
        if (file is not null)
        {
            await stored.Write(file, JsonSerializer.SerializeToNode(environment with { HasClaudeApiKey = false, HasCodexApiKey = false, HasOpenAiApiKey = false, HasCopilotApiKey = false }, options)!.AsObject(), cancellation);
        }
    }
}
