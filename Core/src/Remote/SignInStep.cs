namespace Markwardt.AutoRemote;

/// <summary>
/// How far a sign-in to a provider is, and what the user has to do for it.
/// </summary>
public sealed record SignInStep
{
    /// <summary>
    /// Gets the page to open.
    /// </summary>
    public required string Address { get; init; }

    /// <summary>
    /// Gets the code to enter on that page, or <see langword="null" />.
    /// </summary>
    public string? Code { get; init; }

    /// <summary>
    /// Gets whether the page gives a code that has to be entered back.
    /// </summary>
    public bool NeedsCode { get; init; }

    /// <summary>
    /// Gets where the sign-in stands.
    /// </summary>
    public required SignInState State { get; init; }

    /// <summary>
    /// Gets why it failed, or <see langword="null" />.
    /// </summary>
    public string? Error { get; init; }
}
