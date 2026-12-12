namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Who the next commit of a session is to be credited to.
/// </summary>
internal sealed record StoredCredit
{
    /// <summary>
    /// Gets who gave the session work, the one who started it first.
    /// </summary>
    public IReadOnlyList<Contributor> Contributors { get; init; } = [];

    /// <summary>
    /// Gets who asked for the work to be merged or brought in, if anyone did.
    /// </summary>
    public Contributor? Merger { get; init; }

    /// <summary>
    /// Gets a value indicating whether nothing of the work is left to commit, so that the next work starts anew.
    /// </summary>
    public bool Settled { get; init; }

    /// <summary>
    /// Gets who queued or reworded each input that is yet to be sent, by the input.
    /// </summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<Contributor>> Queued { get; init; } = new Dictionary<Guid, IReadOnlyList<Contributor>>();

    /// <summary>
    /// Gets who started the loop of the session and changed it since.
    /// </summary>
    public IReadOnlyList<Contributor> Loop { get; init; } = [];
}
