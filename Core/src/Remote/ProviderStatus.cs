namespace Markwardt.AutoRemote;

/// <summary>
/// What is known of the tool and the sign-in of a provider's account on the server's computer.
/// </summary>
public sealed record ProviderStatus
{
    /// <summary>
    /// Gets the provider.
    /// </summary>
    public required AiService Service { get; init; }

    /// <summary>
    /// Gets the identifier of the account, empty for the sign-in of the server's computer.
    /// </summary>
    public string Account { get; init; } = string.Empty;

    /// <summary>
    /// Gets whether the tool of the provider is installed.
    /// </summary>
    public bool IsInstalled { get; init; }

    /// <summary>
    /// Gets where the tool is, or <see langword="null" /> when it is not installed.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// Gets the version of the tool, or <see langword="null" /> when it cannot be read.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    /// Gets whether there is a sign-in or a key, or <see langword="null" /> when that is not known.
    /// </summary>
    public bool? IsSignedIn { get; init; }

    /// <summary>
    /// Gets who is signed in, or <see langword="null" /> when that is not known.
    /// </summary>
    public string? SignedInAs { get; init; }

    /// <summary>
    /// Gets the plan of who is signed in, or <see langword="null" /> when that is not known.
    /// </summary>
    public string? Plan { get; init; }

    /// <summary>
    /// Gets what is wrong, or <see langword="null" />.
    /// </summary>
    public string? Problem { get; init; }

    /// <summary>
    /// Gets the sign-in that is under way or has just ended, or <see langword="null" />.
    /// </summary>
    public SignInStep? SignIn { get; init; }

    /// <summary>
    /// Gets the services linked to the account, or <see langword="null" /> when they were not asked for.
    /// </summary>
    public IReadOnlyList<AccountConnector>? Connectors { get; init; }
}
