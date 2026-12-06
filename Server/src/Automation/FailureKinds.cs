namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Tells apart what a failure was about.
/// </summary>
internal interface IFailureKinds
{
    /// <summary>
    /// Checks whether a failure means the AI cannot run for now: an outage, a usage limit, being signed out, or a tool or service that cannot be reached.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <returns><see langword="true" /> if it does.</returns>
    bool IsPassing(string? error);

    /// <summary>
    /// Checks whether a failure says a usage limit of the AI service was reached.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <returns><see langword="true" /> if it does.</returns>
    bool IsLimit(string? error);
}

/// <inheritdoc />
internal sealed class FailureKinds : IFailureKinds
{
    private readonly Regex limit = new(@"usage limit|session limit|weekly limit|limit reached|reached (?:your|the) .*limit|hit your .*limit|quota", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly Regex passing = new(@"usage limit|limit reached|reached (?:your|the) .*limit|hit your .*limit|rate.?limit|limit exceeded|exceeded (?:your|the) .*limit|quota|credit|overloaded|unavailable|temporar|try again|timed? ?out|network|connect|socket|dns|ECONN|ENOTFOUND|EAI_AGAIN|sign(?:ed)? ?(?:in|out)|log(?:ged)? ?(?:in|out)|authenticat|unauthori[sz]ed|forbidden|api.?key|\b(?:401|403|429|500|502|503|504|529)\b|could not be started|could not start|is not installed|command not found|no such file or directory.*(?:claude|codex|opencode)|model server", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <inheritdoc />
    public bool IsPassing(string? error) => error is not null && passing.IsMatch(error);

    /// <inheritdoc />
    public bool IsLimit(string? error) => error is not null && limit.IsMatch(error);
}
