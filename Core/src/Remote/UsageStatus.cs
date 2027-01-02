namespace Markwardt.AutoRemote;

/// <summary>
/// The usage limits of an AI service.
/// </summary>
public sealed record UsageStatus
{
    /// <summary>
    /// Gets the AI service the limits belong to.
    /// </summary>
    public required AiService Service { get; init; }

    /// <summary>
    /// Gets the account the windows are of, or <see langword="null" /> for the sign-in of the server's computer.
    /// </summary>
    public string? Account { get; init; }

    /// <summary>
    /// Gets every window the service reports, in the order it reports them; empty when it reports none.
    /// </summary>
    public IReadOnlyList<UsagePeriod> Windows { get; init; } = [];
}
