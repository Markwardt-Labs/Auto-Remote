namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps who gave each session work and tells who a commit of it is to be credited to: whoever started the work is its author, everyone else who added to it a co-author, and whoever asked for it to be committed or merged its committer, which is the owner for what the server commits by itself.
/// </summary>
internal interface ICommitCredits
{
    /// <summary>
    /// Records that someone gave a session work.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who it was, or <see langword="null" /> to only read what is recorded.</param>
    /// <returns>What was recorded before, to put back when the work is refused after all.</returns>
    Task<StoredCredit?> Record(Guid id, Contributor? who);

    /// <summary>
    /// Puts a record back as it was.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="previous">What <see cref="Record" /> returned.</param>
    /// <returns>A task that completes once it is put back.</returns>
    Task Restore(Guid id, StoredCredit? previous);

    /// <summary>
    /// Records who queued or reworded an input, who is credited once it is sent.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="inputId">The input.</param>
    /// <param name="who">Who it was.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task RecordQueued(Guid id, Guid inputId, Contributor who);

    /// <summary>
    /// Tells whether it is recorded who queued an input.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="inputId">The input.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    bool HasQueued(Guid id, Guid inputId);

    /// <summary>
    /// Credits whoever queued an input that is now sent.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="inputId">The input.</param>
    /// <returns>A task that completes once they are credited.</returns>
    Task Sent(Guid id, Guid inputId);

    /// <summary>
    /// Records who started or changed the loop of a session, who is credited with what its runs commit.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who it was.</param>
    /// <param name="anew">Whether the loop is a new one.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task RecordLoop(Guid id, Contributor who, bool anew);

    /// <summary>
    /// Records who asked for the work of a session to be merged or brought in.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who asked.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task SetMerger(Guid id, Contributor who);

    /// <summary>
    /// Adds who worked on a side session to its workspace, whose files the side session's work is brought into.
    /// </summary>
    /// <param name="mainId">The workspace.</param>
    /// <param name="sideId">The side session.</param>
    /// <returns>A task that completes once they are added.</returns>
    Task Bring(Guid mainId, Guid sideId);

    /// <summary>
    /// Tells the signature of a commit the server makes by itself, or of the merge someone asked for.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The signature.</returns>
    Task<CommitSignature> Automatic(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Tells the signature of a commit someone makes themselves.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who commits.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The signature.</returns>
    Task<CommitSignature> By(Guid id, Contributor who, CancellationToken cancellation);

    /// <summary>
    /// Records that the work of a session was committed.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task Committed(Guid id);

    /// <summary>
    /// Uses a signature for the git commands of the calling flow until disposed.
    /// </summary>
    /// <param name="signature">The signature.</param>
    /// <returns>What ends it.</returns>
    IDisposable Use(CommitSignature signature);
}

/// <inheritdoc />
internal sealed class CommitCredits : ICommitCredits
{
    public CommitCredits(IWorkspaceManager workspaces, IGitService git, IEventHub events, ICommitScope scope)
    {
        this.workspaces = workspaces;
        this.git = git;
        this.scope = scope;
        events.Subscribe(Heard);
    }

    private readonly IWorkspaceManager workspaces;

    private readonly IGitService git;

    private readonly ICommitScope scope;

    /// <inheritdoc />
    public async Task<StoredCredit?> Record(Guid id, Contributor? who)
    {
        StoredCredit? previous = workspaces.GetCredit(id);

        if (who is not null)
        {
            await workspaces.UpdateCredit(id, credit => Add(Open(credit), [who]));
        }

        return previous;
    }

    /// <inheritdoc />
    public Task Restore(Guid id, StoredCredit? previous) => workspaces.UpdateCredit(id, _ => previous);

    /// <inheritdoc />
    public Task RecordQueued(Guid id, Guid inputId, Contributor who) => workspaces.UpdateCredit(id, credit =>
    {
        StoredCredit record = credit ?? new() { Settled = true };
        Dictionary<Guid, IReadOnlyList<Contributor>> queued = new(record.Queued) { [inputId] = [.. record.Queued.GetValueOrDefault(inputId, []).Append(who).Distinct()] };
        return record with { Queued = queued };
    });

    /// <inheritdoc />
    public bool HasQueued(Guid id, Guid inputId) => workspaces.GetCredit(id)?.Queued.ContainsKey(inputId) == true;

    /// <inheritdoc />
    public Task Sent(Guid id, Guid inputId) => workspaces.UpdateCredit(id, credit =>
    {
        if (credit is null || !credit.Queued.TryGetValue(inputId, out IReadOnlyList<Contributor>? who))
        {
            return credit;
        }

        Dictionary<Guid, IReadOnlyList<Contributor>> queued = new(credit.Queued);
        queued.Remove(inputId);
        return Add(Open(credit), who) with { Queued = queued };
    });

    /// <inheritdoc />
    public Task RecordLoop(Guid id, Contributor who, bool anew) => workspaces.UpdateCredit(id, credit =>
    {
        StoredCredit record = credit ?? new() { Settled = true };
        return record with { Loop = [.. (anew ? [] : record.Loop).Append(who).Distinct()] };
    });

    /// <inheritdoc />
    public Task SetMerger(Guid id, Contributor who) => workspaces.UpdateCredit(id, credit => (credit ?? new()) with { Merger = who });

    /// <inheritdoc />
    public async Task Bring(Guid mainId, Guid sideId)
    {
        if (workspaces.GetCredit(sideId) is { } side)
        {
            await workspaces.UpdateCredit(mainId, credit => Add(Open(credit), side.Contributors) with { Merger = side.Merger });
        }
    }

    /// <inheritdoc />
    public async Task<CommitSignature> Automatic(Guid id, CancellationToken cancellation)
    {
        StoredCredit credit = workspaces.GetCredit(id) ?? new();
        // What a loop commits after its first commit is still the work of whoever started it.
        return await Sign(id, credit is { Settled: false, Contributors.Count: > 0 } ? credit.Contributors : credit.Loop, credit.Merger ?? new(), cancellation);
    }

    /// <inheritdoc />
    public Task<CommitSignature> By(Guid id, Contributor who, CancellationToken cancellation)
        => Sign(id, workspaces.GetCredit(id) is { Settled: false } credit ? credit.Contributors : [], who, cancellation);

    /// <inheritdoc />
    public async Task Committed(Guid id)
    {
        // The work of a change stays one until the change is merged.
        if (!IsChange(id) && workspaces.GetCredit(id) is not null)
        {
            await workspaces.UpdateCredit(id, credit => credit is null ? null : credit with { Settled = true, Merger = null });
        }
    }

    /// <inheritdoc />
    public IDisposable Use(CommitSignature signature) => scope.Use(signature);

    private bool IsChange(Guid id) => workspaces.GetSide(id) is { Title: not null };

    private StoredCredit Open(StoredCredit? credit) => credit is null ? new() : credit.Settled ? new() { Queued = credit.Queued, Loop = credit.Loop } : credit;

    private StoredCredit Add(StoredCredit credit, IEnumerable<Contributor> more) => credit with { Contributors = [.. credit.Contributors.Concat(more).Distinct()] };

    private async Task<CommitSignature> Sign(Guid id, IReadOnlyList<Contributor> contributors, Contributor committer, CancellationToken cancellation)
    {
        string folder = (await workspaces.Get(id, cancellation)).Folder;
        List<GitPerson> authors = [];

        foreach (Contributor contributor in contributors.Count > 0 ? contributors : [committer])
        {
            if (await Person(id, folder, contributor, cancellation) is { } person && !authors.Any(other => string.Equals(other.Email, person.Email, StringComparison.OrdinalIgnoreCase)))
            {
                authors.Add(person);
            }
        }

        return new() { Author = authors.FirstOrDefault(), Committer = await Person(id, folder, committer, cancellation), CoAuthors = [.. authors.Skip(1)] };
    }

    private async Task<GitPerson?> Person(Guid id, string folder, Contributor contributor, CancellationToken cancellation)
    {
        if ((contributor.Guest ?? workspaces.GetOwner(id)) is { } known)
        {
            return known;
        }

        string name = (await git.Run(folder, ["config", "user.name"], cancellation)).Output.Trim();
        string email = (await git.Run(folder, ["config", "user.email"], cancellation)).Output.Trim();
        return name.Length > 0 && email.Length > 0 ? new(name, email) : null;
    }

    // Work that ends with nothing to commit, as a question does, credits nobody with what is changed later.
    private void Heard(RemoteEvent heard)
    {
        if (heard is { Kind: RemoteEventKind.StateChanged, State: WorkspaceState.Ready } && workspaces.GetCredit(heard.WorkspaceId) is { Settled: false } credit && !IsChange(heard.WorkspaceId))
        {
            _ = Task.Run(() => Settle(heard.WorkspaceId, credit));
        }
    }

    private async Task Settle(Guid id, StoredCredit seen)
    {
        try
        {
            WorkspaceInfo workspace = await workspaces.Get(id, CancellationToken.None);

            // Without optional locks, so this look at the folder never gets in the way of a commit.
            GitOutput status = await git.Run(workspace.Folder, ["status", "--porcelain"], new Dictionary<string, string> { ["GIT_OPTIONAL_LOCKS"] = "0" }, CancellationToken.None);

            if (status.ExitCode == 0 && status.Output.Trim().Length == 0)
            {
                await workspaces.UpdateCredit(id, credit => ReferenceEquals(credit, seen) ? credit with { Settled = true, Merger = null } : credit);
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
        }
    }
}
