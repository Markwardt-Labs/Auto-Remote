namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Picks the AI provider a new workspace runs on for good and, for Claude Code and Codex, an optional API key used for just that workspace's session. The provider starts as the default of the server's environment.
/// </summary>
internal sealed class ProviderPickerViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ProviderPickerViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    public ProviderPickerViewModel(IServerConnection connection)
    {
        this.connection = connection;
        selected = Services[0];
    }

    private readonly IServerConnection connection;

    private ServiceChoice selected;

    private string apiKey = string.Empty;

    private IReadOnlyList<ProviderAccount> kept = [];

    private IReadOnlyList<Choice<string>> accounts = [new(string.Empty, "This Computer")];

    private Choice<string> account = new(string.Empty, "This Computer");

    /// <summary>
    /// Gets the providers to choose from.
    /// </summary>
    public IReadOnlyList<ServiceChoice> Services { get; } = [.. Enum.GetValues<AiService>().Select(service => new ServiceChoice(service, service.Label()))];

    /// <summary>
    /// Gets or sets the provider.
    /// </summary>
    public ServiceChoice SelectedService
    {
        get => selected;
        set
        {
            if (value is not null && Set(ref selected, value))
            {
                Raise(nameof(TakesApiKey));
                Raise(nameof(KeyLabel));
                ListAccounts();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the chosen provider signs in with an API key.
    /// </summary>
    public bool TakesApiKey => selected.Service.TakesApiKey();

    /// <summary>
    /// Gets what the provider calls its key.
    /// </summary>
    public string KeyLabel => selected.Service == AiService.Copilot ? "GitHub Token" : "API Key";

    /// <summary>
    /// Gets the accounts of the picked provider, the sign-in of the server's computer first.
    /// </summary>
    public IReadOnlyList<Choice<string>> Accounts => accounts;

    /// <summary>
    /// Gets a value indicating whether there is an account to pick.
    /// </summary>
    public bool ShowAccounts => accounts.Count > 1;

    /// <summary>
    /// Gets or sets the picked account.
    /// </summary>
    public Choice<string>? SelectedAccount
    {
        get => account;
        set
        {
            // A combo box writes back nothing while its items change.
            if (value is not null)
            {
                Set(ref account, value);
            }
        }
    }

    /// <summary>
    /// Gets the identifier of the picked account, or <see langword="null" /> for the sign-in of the server's computer.
    /// </summary>
    public string? Account => account.Value.Length > 0 ? account.Value : null;

    /// <summary>
    /// Gets or sets the API key for the workspace's session; empty signs in the way the tool is signed in on the server.
    /// </summary>
    public string ApiKey
    {
        get => apiKey;
        set => Set(ref apiKey, value);
    }

    /// <summary>
    /// Gets the chosen provider.
    /// </summary>
    public AiService Service => selected.Service;

    /// <summary>
    /// Gets the API key to give the server, or <see langword="null" /> when the provider takes none or none is entered.
    /// </summary>
    public string? Key => TakesApiKey && !string.IsNullOrWhiteSpace(apiKey) ? apiKey.Trim() : null;

    /// <summary>
    /// Gets what the server's environment says of new workspaces, once it was read.
    /// </summary>
    public WorkspaceDefaults Defaults { get; private set; } = new();

    /// <summary>
    /// Reads the server's environment and selects its default provider.
    /// </summary>
    /// <returns>A task that completes once the environment is read; a failure leaves the first provider selected.</returns>
    public async Task Load()
    {
        AiEnvironment? environment = null;

        if (await Attempt(async () => environment = await connection.GetAiEnvironment(CancellationToken.None)) && environment is not null)
        {
            kept = environment.Accounts;
            SelectedService = Services.First(choice => choice.Service == environment.DefaultService);
            ListAccounts();
            Defaults = environment.NewWorkspaces;
        }
    }

    private void ListAccounts()
    {
        accounts = [new(string.Empty, "This Computer"), .. kept.Where(entry => entry.Service == selected.Service && entry.Id.Length > 0).Select(entry => new Choice<string>(entry.Id, entry.Name))];
        account = accounts[0];
        Raise(nameof(Accounts));
        Raise(nameof(ShowAccounts));
        Raise(nameof(SelectedAccount));
    }
}
