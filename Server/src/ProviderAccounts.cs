namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The tools of the providers and the accounts they are signed in to: what is installed and signed in, signing in and out, and the services linked to an account.
/// </summary>
internal interface IProviderAccounts : IAsyncDisposable
{
    /// <summary>
    /// Tells what is known of the tool and sign-in of an account.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account, empty for the sign-in of the server's computer.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The status, with the sign-in that is under way or just ended.</returns>
    /// <exception cref="RequestException">There is no such account.</exception>
    Task<ProviderStatus> Status(AiService service, string account, CancellationToken cancellation);

    /// <summary>
    /// Starts signing an account in, or gives the sign-in that already waits for the user.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account, empty for the sign-in of the server's computer.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The status, with the page to open.</returns>
    /// <exception cref="RequestException">The sign-in could not be started.</exception>
    Task<ProviderStatus> SignIn(AiService service, string account, CancellationToken cancellation);

    /// <summary>
    /// Gives the sign-in under way the code its page showed.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account.</param>
    /// <param name="code">The code.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The status.</returns>
    /// <exception cref="RequestException">No sign-in is under way, or the code was refused.</exception>
    Task<ProviderStatus> Enter(AiService service, string account, string code, CancellationToken cancellation);

    /// <summary>
    /// Cancels the sign-in under way.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ProviderStatus> Cancel(AiService service, string account, CancellationToken cancellation);

    /// <summary>
    /// Signs an account out.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The status.</returns>
    /// <exception cref="RequestException">It could not be signed out.</exception>
    Task<ProviderStatus> SignOut(AiService service, string account, CancellationToken cancellation);

    /// <summary>
    /// Installs the tool of a provider with its maker's installer, and uses it from then on.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The status.</returns>
    /// <exception cref="RequestException">It could not be installed.</exception>
    Task<ProviderStatus> Install(AiService service, CancellationToken cancellation);

    /// <summary>
    /// Adds an account to a provider, which is then signed in.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="name">What it is called.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The environment with the account.</returns>
    /// <exception cref="RequestException">The provider has no accounts, or the name is not valid or taken.</exception>
    Task<AiEnvironment> Add(AiService service, string name, CancellationToken cancellation);

    /// <summary>
    /// Removes an account with its sign-in and its conversations.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The environment without the account.</returns>
    /// <exception cref="RequestException">It could not be removed.</exception>
    Task<AiEnvironment> Remove(AiService service, string account, CancellationToken cancellation);

    /// <summary>
    /// Lists the services linked to an account, and which of them its workspaces are given.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The status with the linked services.</returns>
    /// <exception cref="RequestException">The provider has none, or they could not be read.</exception>
    Task<ProviderStatus> Connectors(AiService service, string account, CancellationToken cancellation);

    /// <summary>
    /// Sets which linked services the workspaces of an account are given.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <param name="account">The account.</param>
    /// <param name="names">Their names.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The environment.</returns>
    /// <exception cref="RequestException">The provider has none.</exception>
    Task<AiEnvironment> SetConnectors(AiService service, string account, IReadOnlyList<string> names, CancellationToken cancellation);
}

/// <summary>
/// Accounts and tools as Live AI handles them.
/// </summary>
/// <param name="host">Holds the prompter and the environment.</param>
/// <param name="log">Where failures are written.</param>
internal sealed class ProviderAccounts(IPrompterHost host, ILog log) : IProviderAccounts
{
    private readonly ConcurrentDictionary<(AiService Service, string Account), IPromptSignIn> signingIn = new();

    private readonly SemaphoreSlim changing = new(1, 1);

    private readonly int nameLimit = 40;

    /// <inheritdoc />
    public async Task<ProviderStatus> Status(AiService service, string account, CancellationToken cancellation)
    {
        PromptSetup setup = Setup(service, account);

        // Read before the tool, so that a sign-in reported as completed is never beside an account read as not yet signed in.
        SignInStep? step = Step(service, account);
        ProviderStatus status;

        try
        {
            PromptToolStatus tool = await host.Prompter.GetStatus(setup, cancellation);
            status = new() { Service = service, Account = account, IsInstalled = tool.IsInstalled, Path = tool.Path, Version = tool.Version?.ToString(), IsSignedIn = tool.IsSignedIn, SignedInAs = tool.Account?.Name, Plan = tool.Account?.Plan, Problem = tool.Failure?.Message };
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            status = new() { Service = service, Account = account, Problem = exception.Message };
        }

        return status with { SignIn = step };
    }

    /// <inheritdoc />
    public async Task<ProviderStatus> SignIn(AiService service, string account, CancellationToken cancellation)
    {
        RequireAccounts(service);
        PromptSetup setup = Setup(service, account);

        await changing.WaitAsync(cancellation);

        try
        {
            if (!signingIn.TryGetValue((service, account), out IPromptSignIn? flow) || flow.State is not (PromptSignInState.Waiting or PromptSignInState.Checking))
            {
                if (flow is not null)
                {
                    await flow.DisposeAsync();
                }

                // The sign-in of the computer is the user's own, which they asked to change.
                flow = await host.Prompter.Accounts.SignIn(setup, account.Length == 0, null, cancellation);
                _ = flow.Completion.ContinueWith(ended => log.Write($"Signing in to {service.Label()} failed: {ended.Exception?.GetBaseException().Message}"), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                signingIn[(service, account)] = flow;
            }
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw new RequestException(exception.Message);
        }
        finally
        {
            changing.Release();
        }

        return await Status(service, account, cancellation);
    }

    /// <inheritdoc />
    public async Task<ProviderStatus> Enter(AiService service, string account, string code, CancellationToken cancellation)
    {
        if (!signingIn.TryGetValue((service, account), out IPromptSignIn? flow))
        {
            throw new RequestException("No sign-in is under way.");
        }

        try
        {
            await flow.Enter(code.Trim(), cancellation);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw new RequestException(exception.Message);
        }

        return await Status(service, account, cancellation);
    }

    /// <inheritdoc />
    public async Task<ProviderStatus> Cancel(AiService service, string account, CancellationToken cancellation)
    {
        if (signingIn.TryRemove((service, account), out IPromptSignIn? flow))
        {
            await flow.DisposeAsync();
        }

        return await Status(service, account, cancellation);
    }

    /// <inheritdoc />
    public async Task<ProviderStatus> SignOut(AiService service, string account, CancellationToken cancellation)
    {
        RequireAccounts(service);
        PromptSetup setup = Setup(service, account);

        try
        {
            await host.Prompter.Accounts.SignOut(setup, account.Length == 0, cancellation);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw new RequestException(exception.Message);
        }

        return await Status(service, account, cancellation);
    }

    /// <inheritdoc />
    public async Task<ProviderStatus> Install(AiService service, CancellationToken cancellation)
    {
        try
        {
            string path = await host.Prompter.Tools.Install(Provider(service), null, cancellation);
            await host.Change(environment => service switch
            {
                AiService.ClaudeCode => environment with { ClaudeCommand = path },
                AiService.Codex => environment with { CodexCommand = path },
                AiService.Copilot => environment with { CopilotCommand = path },
                _ => environment with { LocalCommand = path }
            }, cancellation);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw new RequestException(exception.Message);
        }

        return await Status(service, string.Empty, cancellation);
    }

    /// <inheritdoc />
    public async Task<AiEnvironment> Add(AiService service, string name, CancellationToken cancellation)
    {
        RequireAccounts(service);
        string given = name.Trim();

        if (given.Length == 0 || given.Length > nameLimit)
        {
            throw new RequestException($"The name of an account has 1 to {nameLimit} characters.");
        }

        return await host.Change(environment =>
        {
            if (environment.Accounts.Any(account => account.Service == service && account.Id.Length > 0 && string.Equals(account.Name, given, StringComparison.OrdinalIgnoreCase)))
            {
                throw new RequestException($"{service.Label()} already has an account called {given}.");
            }

            return environment with { Accounts = [.. environment.Accounts, new ProviderAccount { Service = service, Id = Guid.NewGuid().ToString("N")[..12], Name = given }] };
        }, cancellation);
    }

    /// <inheritdoc />
    public async Task<AiEnvironment> Remove(AiService service, string account, CancellationToken cancellation)
    {
        if (account.Length == 0)
        {
            throw new RequestException("The sign-in of the server's computer cannot be removed.");
        }

        PromptSetup setup = Setup(service, account);

        if (signingIn.TryRemove((service, account), out IPromptSignIn? flow))
        {
            await flow.DisposeAsync();
        }

        try
        {
            await host.Prompter.Accounts.Forget(setup, cancellation);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw new RequestException(exception.Message);
        }

        return await host.Change(environment => environment with { Accounts = [.. environment.Accounts.Where(kept => kept.Service != service || kept.Id != account)] }, cancellation);
    }

    /// <inheritdoc />
    public async Task<ProviderStatus> Connectors(AiService service, string account, CancellationToken cancellation)
    {
        RequireConnectors(service);
        PromptSetup setup = Setup(service, account);

        try
        {
            IReadOnlyList<PromptConnector> linked = await host.Prompter.Accounts.ListConnectors(setup, cancellation);
            ProviderStatus status = await Status(service, account, cancellation);
            return status with { Connectors = [.. linked.Select(connector => new AccountConnector { Name = connector.Name, IsUsable = connector.IsUsable })] };
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException)
        {
            throw new RequestException(exception.Message);
        }
    }

    /// <inheritdoc />
    public Task<AiEnvironment> SetConnectors(AiService service, string account, IReadOnlyList<string> names, CancellationToken cancellation)
    {
        RequireConnectors(service);
        Setup(service, account);

        return host.Change(environment =>
        {
            ProviderAccount kept = environment.Accounts.FirstOrDefault(entry => entry.Service == service && entry.Id == account) ?? new ProviderAccount { Service = service, Id = account };
            return environment with { Accounts = [.. environment.Accounts.Where(entry => entry.Service != service || entry.Id != account), kept with { Connectors = [.. names.Distinct()] }] };
        }, cancellation);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (IPromptSignIn flow in signingIn.Values)
        {
            await flow.DisposeAsync();
        }

        signingIn.Clear();
    }

    private void RequireAccounts(AiService service)
    {
        if (service == AiService.Local)
        {
            throw new RequestException("Local models have no accounts.");
        }
    }

    private void RequireConnectors(AiService service)
    {
        if (service is not (AiService.ClaudeCode or AiService.Codex))
        {
            throw new RequestException($"{service.Label()} has no linked services.");
        }
    }

    private PromptSetup Setup(AiService service, string account)
    {
        if (account.Length == 0)
        {
            return host.Setup(service);
        }

        return host.Get().Accounts.Any(kept => kept.Service == service && kept.Id == account) ? host.AccountSetup(service, account) : throw new RequestException("The account no longer exists.");
    }

    private PromptProvider Provider(AiService service) => service switch
    {
        AiService.Codex => PromptProvider.Codex,
        AiService.Copilot => PromptProvider.Copilot,
        AiService.Local => PromptProvider.Local,
        _ => PromptProvider.Claude
    };

    private SignInStep? Step(AiService service, string account)
    {
        if (!signingIn.TryGetValue((service, account), out IPromptSignIn? flow))
        {
            return null;
        }

        SignInState state = flow.State switch
        {
            PromptSignInState.Checking => SignInState.Checking,
            PromptSignInState.Completed => SignInState.Completed,
            PromptSignInState.Failed => SignInState.Failed,
            PromptSignInState.Expired => SignInState.Expired,
            PromptSignInState.Canceled => SignInState.Canceled,
            _ => SignInState.Waiting
        };

        return new SignInStep { Address = flow.Address.AbsoluteUri, Code = flow.Code, NeedsCode = flow.NeedsCode, State = state, Error = flow.Completion.IsFaulted ? flow.Completion.Exception?.GetBaseException().Message : null };
    }
}
