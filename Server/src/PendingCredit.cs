namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Someone who gave a session work that is not yet known to have changed anything.
/// </summary>
internal sealed record PendingCredit
{
    /// <summary>
    /// Gets what tells this entry apart, to take it back when the work is refused.
    /// </summary>
    public required Guid Ticket { get; init; }

    /// <summary>
    /// Gets who it was.
    /// </summary>
    public required Contributor Who { get; init; }

    /// <summary>
    /// Gets the content of the files when the work was given, or <see langword="null" /> when it could not be read, which credits them in any case.
    /// </summary>
    public string? Before { get; init; }
}
