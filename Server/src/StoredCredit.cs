namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Who the commits of a session are to be credited to.
/// </summary>
internal sealed record StoredCredit
{
    /// <summary>
    /// Gets whose work changed the files, the one who started first.
    /// </summary>
    public IReadOnlyList<Contributor> Contributors { get; init; } = [];

    /// <summary>
    /// Gets who gave work that is still under way.
    /// </summary>
    public IReadOnlyList<PendingCredit> Pending { get; init; } = [];

    /// <summary>
    /// Gets who gave the work that ended last, who is credited when what they asked for is only done later, as after a limit.
    /// </summary>
    public IReadOnlyList<Contributor> Asked { get; init; } = [];

    /// <summary>
    /// Gets who last gave work or ran a script, the committer of what the AI or the script commits itself.
    /// </summary>
    public Contributor? Asker { get; init; }

    /// <summary>
    /// Gets who asked for the work to be merged or brought in, if anyone did.
    /// </summary>
    public Contributor? Merger { get; init; }

    /// <summary>
    /// Gets a value indicating whether nothing of the work is left to commit, so that the next work starts anew.
    /// </summary>
    public bool Settled { get; init; }

    /// <summary>
    /// Gets who reworded each input that is yet to be sent, by the input.
    /// </summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<Contributor>> Queued { get; init; } = new Dictionary<Guid, IReadOnlyList<Contributor>>();

    /// <summary>
    /// Gets who started the loop of the session and changed it since.
    /// </summary>
    public IReadOnlyList<Contributor> Loop { get; init; } = [];
}
