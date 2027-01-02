namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The tool and the accounts of one provider as the server settings show them: what is installed and signed in, signing in and out, adding and removing accounts and choosing linked services. Each action is done at once, apart from the settings.
/// </summary>
internal sealed class ProviderAccountViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ProviderAccountViewModel" /> class.
    /// </summary>
    /// <param name="connection">The connection to the server.</param>
    /// <param name="service">The provider.</param>
    /// <param name="aroundSettings">Runs what changes the settings on the server with the pending ones saved before and reread after.</param>
    /// <param name="interval">How often a sign-in under way is asked about, 1.5 seconds by default.</param>
    public ProviderAccountViewModel(IServerConnection connection, AiService service, Func<Func<Task>, Task> aroundSettings, TimeSpan? interval = null)
    {
        this.connection = connection;
        this.service = service;
        this.aroundSettings = aroundSettings;
        this.interval = interval ?? TimeSpan.FromSeconds(1.5);
        selected = accounts[0];
        SignInCommand = new AsyncCommand(_ => Ask(RemoteCommand.SignIn));
        EnterCodeCommand = new AsyncCommand(_ => Ask(RemoteCommand.EnterSignInCode, code.Trim()));
        CancelSignInCommand = new AsyncCommand(_ => Ask(RemoteCommand.CancelSignIn));
        InstallCommand = new AsyncCommand(_ => Confirm("Runs the maker's installer on the server's computer.", "Install", Install));
        SignOutCommand = new AsyncCommand(_ => Confirm(selected.Value.Length == 0 ? $"This signs {service.Label()} out on the server's computer, also for its own use in a terminal." : "Signs this account out.", "Sign Out", () => Ask(RemoteCommand.SignOut)));
        RemoveCommand = new AsyncCommand(_ => Confirm("Removes the sign-in and the conversations of this account.", "Remove Account", Remove));
        ConfirmCommand = new AsyncCommand(async _ =>
        {
            Func<Task>? action = confirmed;
            Dismiss();

            if (action is not null)
            {
                await action();
            }
        });
        DismissCommand = new AsyncCommand(_ =>
        {
            Dismiss();
            return Task.CompletedTask;
        });
        BeginAddCommand = new AsyncCommand(_ =>
        {
            AccountName = string.Empty;
            Error = null;
            IsAdding = !IsAdding;
            return Task.CompletedTask;
        });
        AddCommand = new AsyncCommand(_ => Add());
        LinkedCommand = new AsyncCommand(_ => LoadLinked());
    }

    private readonly IServerConnection connection;

    private readonly AiService service;

    // Runs what changes the settings on the server with the pending ones saved before and reread after.
    private readonly Func<Func<Task>, Task> aroundSettings;

    private readonly TimeSpan interval;

    private readonly CancellationTokenSource stopping = new();

    private IReadOnlyList<Choice<string>> accounts = [new(string.Empty, "This Computer")];

    private IReadOnlyList<ProviderAccount> kept = [];

    private Choice<string> selected;

    private ProviderStatus? status;

    private IReadOnlyList<LinkedServiceViewModel> linked = [];

    private Func<Task>? confirmed;

    private string question = string.Empty;

    private string confirmText = string.Empty;

    private string code = string.Empty;

    private string accountName = string.Empty;

    private bool isAdding;

    private bool isInstalling;

    private bool polling;

    /// <summary>
    /// Gets a value indicating whether the provider has accounts.
    /// </summary>
    public bool HasAccounts => service != AiService.Local;

    /// <summary>
    /// Gets a value indicating whether services can be linked to the accounts of the provider.
    /// </summary>
    public bool HasLinkedServices => service is AiService.ClaudeCode or AiService.Codex;

    /// <summary>
    /// Gets the accounts to pick from, the sign-in of the server's computer first.
    /// </summary>
    public IReadOnlyList<Choice<string>> Accounts => accounts;

    /// <summary>
    /// Gets or sets the account shown.
    /// </summary>
    public Choice<string>? SelectedAccount
    {
        get => selected;
        set
        {
            // A combo box writes back nothing while its items change, which is no pick of the user's.
            if (value is not null && value.Value != selected.Value)
            {
                selected = value;
                status = null;
                linked = [];
                Dismiss();
                RaiseAll();
                _ = Load();
            }
        }
    }

    /// <summary>
    /// Gets who is signed in, or <see langword="null" /> when there is nothing to say.
    /// </summary>
    public string? SignedIn => status?.IsSignedIn switch
    {
        true when status.SignedInAs is { } name => status.Plan is { } plan ? $"Signed in as {name} ({plan})" : $"Signed in as {name}",
        true => "Signed in",
        false when HasAccounts => "Not signed in",
        _ => null
    };

    /// <summary>
    /// Gets why the tool or its sign-in could not be read.
    /// </summary>
    public string? Problem => status?.Problem;

    /// <summary>
    /// Gets a value indicating whether the tool can be installed or is being installed.
    /// </summary>
    public bool ShowInstall => isInstalling || status is { IsInstalled: false };

    /// <summary>
    /// Gets a value indicating whether the tool is being installed.
    /// </summary>
    public bool IsInstalling => isInstalling;

    /// <summary>
    /// Gets the text of the install button.
    /// </summary>
    public string InstallText => isInstalling ? "Installing…" : "Install";

    /// <summary>
    /// Gets a value indicating whether an account can be added.
    /// </summary>
    public bool ShowAdd => HasAccounts && !IsAdding;

    /// <summary>
    /// Gets a value indicating whether a sign-in can be started.
    /// </summary>
    public bool ShowSignIn => HasAccounts && status is { IsInstalled: true, IsSignedIn: not true } && !IsSigningIn;

    /// <summary>
    /// Gets a value indicating whether the account can be signed out.
    /// </summary>
    public bool ShowSignOut => HasAccounts && status is { IsSignedIn: true } && !IsSigningIn;

    /// <summary>
    /// Gets a value indicating whether the account can be removed.
    /// </summary>
    public bool ShowRemove => selected.Value.Length > 0;

    /// <summary>
    /// Gets a value indicating whether the linked services can be read.
    /// </summary>
    public bool ShowLinkedButton => HasLinkedServices && status is { IsInstalled: true } && linked.Count == 0;

    /// <summary>
    /// Gets the services linked to the account, once read.
    /// </summary>
    public IReadOnlyList<LinkedServiceViewModel> Linked => linked;

    /// <summary>
    /// Gets a value indicating whether there are linked services to show.
    /// </summary>
    public bool HasLinked => linked.Count > 0;

    /// <summary>
    /// Gets a value indicating whether a sign-in is under way.
    /// </summary>
    public bool IsSigningIn => status?.SignIn?.State is SignInState.Waiting or SignInState.Checking;

    /// <summary>
    /// Gets the page to open to sign in.
    /// </summary>
    public string? SignInAddress => status?.SignIn?.Address;

    /// <summary>
    /// Gets the code to type on that page, where it asks for one.
    /// </summary>
    public string? SignInCode => status?.SignIn?.Code;

    /// <summary>
    /// Gets a value indicating whether the page shows a code to enter here.
    /// </summary>
    public bool NeedsCode => status?.SignIn?.NeedsCode == true;

    /// <summary>
    /// Gets why the sign-in ended without signing in.
    /// </summary>
    public string? SignInError => status?.SignIn?.State switch
    {
        SignInState.Failed => status.SignIn.Error ?? "The sign-in failed.",
        SignInState.Expired => status.SignIn.Error ?? "The sign-in expired.",
        _ => null
    };

    /// <summary>
    /// Gets or sets the code the user brought back from the page.
    /// </summary>
    public string EnteredCode
    {
        get => code;
        set => Set(ref code, value ?? string.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether the name of a new account is asked for.
    /// </summary>
    public bool IsAdding
    {
        get => isAdding;
        private set
        {
            if (Set(ref isAdding, value))
            {
                Raise(nameof(ShowAdd));
            }
        }
    }

    /// <summary>
    /// Gets or sets the name of the account to add.
    /// </summary>
    public string AccountName
    {
        get => accountName;
        set => Set(ref accountName, value ?? string.Empty);
    }

    /// <summary>
    /// Gets a value indicating whether an action waits to be confirmed.
    /// </summary>
    public bool IsConfirming => confirmed is not null;

    /// <summary>
    /// Gets what confirming does.
    /// </summary>
    public string Question => question;

    /// <summary>
    /// Gets the text of the button that confirms.
    /// </summary>
    public string ConfirmText => confirmText;

    /// <summary>
    /// Gets a value indicating whether the action that waits is the install, which destroys nothing.
    /// </summary>
    public bool IsInstallQuestion => confirmText == "Install";

    /// <summary>
    /// Gets the command that starts a sign-in.
    /// </summary>
    public AsyncCommand SignInCommand { get; }

    /// <summary>
    /// Gets the command that gives the sign-in the entered code.
    /// </summary>
    public AsyncCommand EnterCodeCommand { get; }

    /// <summary>
    /// Gets the command that cancels the sign-in.
    /// </summary>
    public AsyncCommand CancelSignInCommand { get; }

    /// <summary>
    /// Gets the command that asks to install the tool.
    /// </summary>
    public AsyncCommand InstallCommand { get; }

    /// <summary>
    /// Gets the command that asks to sign the account out.
    /// </summary>
    public AsyncCommand SignOutCommand { get; }

    /// <summary>
    /// Gets the command that asks to remove the account.
    /// </summary>
    public AsyncCommand RemoveCommand { get; }

    /// <summary>
    /// Gets the command that does the action that waits.
    /// </summary>
    public AsyncCommand ConfirmCommand { get; }

    /// <summary>
    /// Gets the command that drops the action that waits.
    /// </summary>
    public AsyncCommand DismissCommand { get; }

    /// <summary>
    /// Gets the command that asks for the name of a new account, or stops asking.
    /// </summary>
    public AsyncCommand BeginAddCommand { get; }

    /// <summary>
    /// Gets the command that adds the account and signs it in.
    /// </summary>
    public AsyncCommand AddCommand { get; }

    /// <summary>
    /// Gets the command that reads the linked services.
    /// </summary>
    public AsyncCommand LinkedCommand { get; }

    /// <summary>
    /// Offers the accounts of the provider among those the server keeps, staying on the one shown while it exists.
    /// </summary>
    /// <param name="all">The accounts of every provider.</param>
    public void Show(IReadOnlyList<ProviderAccount> all)
    {
        kept = [.. all.Where(account => account.Service == service)];
        accounts = [new(string.Empty, "This Computer"), .. kept.Where(account => account.Id.Length > 0).Select(account => new Choice<string>(account.Id, account.Name))];
        selected = accounts.FirstOrDefault(account => account.Value == selected.Value) ?? accounts[0];
        Raise(nameof(Accounts));
        Raise(nameof(SelectedAccount));
        Raise(nameof(ShowRemove));
    }

    /// <summary>
    /// Reads the status of the account shown.
    /// </summary>
    /// <returns>A task that completes once it is read or could not be.</returns>
    public async Task Load()
    {
        string account = selected.Value;

        try
        {
            Take(account, await connection.Provider(RemoteCommand.GetProviderStatus, service, account, null, stopping.Token));
        }
        // The status is no part of the settings, so one that cannot be read leaves the rest of the screen as it is.
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        stopping.Cancel();
        stopping.Dispose();
    }

    private void Take(string account, ProviderStatus? read)
    {
        if (account != selected.Value || read is null)
        {
            return;
        }

        status = read;

        if (read.IsSignedIn == false)
        {
            linked = [];
        }

        RaiseAll();

        if (IsSigningIn && !polling)
        {
            _ = Poll();
        }
    }

    private async Task Poll()
    {
        polling = true;
        CancellationToken stopped = stopping.Token;

        try
        {
            while (IsSigningIn)
            {
                await Task.Delay(interval, stopped);
                await Load();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            polling = false;
        }
    }

    private async Task Ask(RemoteCommand command, string? text = null)
    {
        string account = selected.Value;
        ProviderStatus? read = null;

        if (await Attempt(async () => read = await connection.Provider(command, service, account, text, CancellationToken.None)))
        {
            EnteredCode = string.Empty;
            Take(account, read);
        }
    }

    private async Task Install()
    {
        isInstalling = true;
        RaiseInstalling();

        try
        {
            await aroundSettings(() => Ask(RemoteCommand.InstallTool));
        }
        finally
        {
            isInstalling = false;
            RaiseInstalling();
        }
    }

    private void RaiseInstalling()
    {
        Raise(nameof(IsInstalling));
        Raise(nameof(InstallText));
        Raise(nameof(ShowInstall));
    }

    private async Task Add()
    {
        string name = accountName.Trim();
        AiEnvironment? environment = null;

        if (name.Length == 0)
        {
            Error = "Enter a name.";
            return;
        }

        if (!await Attempt(async () => environment = await connection.Accounts(RemoteCommand.AddAccount, service, string.Empty, name, null, CancellationToken.None)) || environment is null)
        {
            return;
        }

        AccountName = string.Empty;
        IsAdding = false;
        Show(environment.Accounts);

        if (accounts.FirstOrDefault(account => account.Name == name) is { } added)
        {
            selected = added;
            status = null;
            linked = [];
            RaiseAll();
            await Ask(RemoteCommand.SignIn);
        }
    }

    private async Task Remove()
    {
        string account = selected.Value;
        AiEnvironment? environment = null;

        if (await Attempt(async () => environment = await connection.Accounts(RemoteCommand.RemoveAccount, service, account, null, null, CancellationToken.None)) && environment is not null)
        {
            selected = accounts[0];
            status = null;
            linked = [];
            Show(environment.Accounts);
            RaiseAll();
            await Load();
        }
    }

    private async Task LoadLinked()
    {
        string account = selected.Value;
        ProviderStatus? read = null;

        if (!await Attempt(async () => read = await connection.Provider(RemoteCommand.ListConnectors, service, account, null, CancellationToken.None)) || account != selected.Value || read?.Connectors is not { } found)
        {
            return;
        }

        IReadOnlyList<string> chosen = kept.FirstOrDefault(entry => entry.Id == account)?.Connectors ?? [];
        linked = [.. found.Select(connector => new LinkedServiceViewModel(connector.Name, connector.IsUsable, chosen.Contains(connector.Name), SaveLinked))];
        RaiseAll();
    }

    private async Task SaveLinked()
    {
        string account = selected.Value;
        IReadOnlyList<string> names = [.. linked.Where(item => item.IsChosen).Select(item => item.Name)];
        AiEnvironment? environment = null;

        if (await Attempt(async () => environment = await connection.Accounts(RemoteCommand.SetConnectors, service, account, null, names, CancellationToken.None)) && environment is not null)
        {
            Show(environment.Accounts);
        }
    }

    private Task Confirm(string asked, string action, Func<Task> then)
    {
        question = asked;
        confirmText = action;
        confirmed = then;
        RaiseConfirmation();
        return Task.CompletedTask;
    }

    private void Dismiss()
    {
        confirmed = null;
        RaiseConfirmation();
    }

    private void RaiseConfirmation()
    {
        Raise(nameof(IsConfirming));
        Raise(nameof(Question));
        Raise(nameof(ConfirmText));
        Raise(nameof(IsInstallQuestion));
    }

    private void RaiseAll()
    {
        foreach (string name in (string[])[
            nameof(SelectedAccount), nameof(SignedIn), nameof(Problem), nameof(ShowInstall), nameof(ShowSignIn), nameof(ShowSignOut), nameof(ShowRemove), nameof(ShowLinkedButton), nameof(Linked), nameof(HasLinked),
            nameof(IsSigningIn), nameof(SignInAddress), nameof(SignInCode), nameof(NeedsCode), nameof(SignInError)])
        {
            Raise(name);
        }
    }
}
