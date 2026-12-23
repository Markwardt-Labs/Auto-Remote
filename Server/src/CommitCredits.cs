namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps who gave each session work and tells who a commit of it is to be credited to: whoever first changed the files is its author, everyone else whose work changed them a co-author, and whoever asked for it to be committed or merged its committer, which is the owner for what the server commits by itself. Someone who gives work counts once the files differ from what they were then.
/// </summary>
internal interface ICommitCredits
{
    /// <summary>
    /// Records that someone gives a session work, before it is sent.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who it is.</param>
    /// <returns>What to take back when the work is refused.</returns>
    Task<Guid> Record(Guid id, Contributor who);

    /// <summary>
    /// Takes back work that was not taken.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="tickets">What recording it returned.</param>
    /// <returns>A task that completes once it is taken back.</returns>
    Task Withdraw(Guid id, IReadOnlyList<Guid> tickets);

    /// <summary>
    /// Credits people for a session without changing who last asked, such as those who wrote a prompt that another sent.
    /// </summary>
    /// <param name="id">The workspace or session.</param>
    /// <param name="people">Who to credit.</param>
    /// <returns>A task that completes once they are credited.</returns>
    Task CoAuthor(Guid id, IReadOnlyList<Contributor> people);

    /// <summary>
    /// Credits someone whatever their work changes, as the one who starts a change.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who it is.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task Credit(Guid id, Contributor who);

    /// <summary>
    /// Records who reworded an input, who is credited like whoever wrote it once it is sent.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="inputId">The input.</param>
    /// <param name="who">Who it was.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task RecordQueued(Guid id, Guid inputId, Contributor who);

    /// <summary>
    /// Records those whose queued input is about to be sent.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="inputId">The input.</param>
    /// <param name="sender">The guest who queued it, or <see langword="null" /> for the owner.</param>
    /// <returns>What to take back when it could not be sent.</returns>
    Task<IReadOnlyList<Guid>> Sent(Guid id, Guid inputId, GitPerson? sender);

    /// <summary>
    /// Records who started or changed the loop of a session.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who it was.</param>
    /// <param name="anew">Whether the loop is a new one.</param>
    /// <returns>Who the loop was from before, to put back with <see cref="SetLoop" /> when the request is refused.</returns>
    Task<IReadOnlyList<Contributor>> RecordLoop(Guid id, Contributor who, bool anew);

    /// <summary>
    /// Sets who the loop of a session is from.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="people">Who it is from.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task SetLoop(Guid id, IReadOnlyList<Contributor> people);

    /// <summary>
    /// Tells which guest the loop of a session is from.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <returns>The guest, or <see langword="null" /> for the owner's loop.</returns>
    GitPerson? LoopSender(Guid id);

    /// <summary>
    /// Records those whose loop is about to run, ahead of anyone who joins the run.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <returns>What to take back when the run does not start.</returns>
    Task<IReadOnlyList<Guid>> Run(Guid id);

    /// <summary>
    /// Records who runs a script, the committer of what it commits.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who it is.</param>
    /// <returns>A task that completes once it is recorded.</returns>
    Task Ran(Guid id, Contributor who);

    /// <summary>
    /// Records who asked for the work of a session to be merged or brought in.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="who">Who asked, or <see langword="null" /> for nobody.</param>
    /// <returns>Who had asked before.</returns>
    Task<Contributor?> SetMerger(Guid id, Contributor? who);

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
    public CommitCredits(IWorkspaceManager workspaces, IGitService git, IEventHub events, ICommitScope scope, Func<GitPerson?>? serverOwner = null, IAgentCommits? agents = null, IAccounts? accounts = null)
    {
        this.workspaces = workspaces;
        this.git = git;
        this.scope = scope;
        this.serverOwner = serverOwner;
        this.agents = agents;
        this.accounts = accounts;
        events.Subscribe(Heard);
    }

    private readonly IWorkspaceManager workspaces;

    private readonly IGitService git;

    private readonly ICommitScope scope;

    private readonly Func<GitPerson?>? serverOwner;

    private readonly IAgentCommits? agents;

    private readonly IAccounts? accounts;

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> resolving = new();

    /// <inheritdoc />
    public async Task<Guid> Record(Guid id, Contributor who) => (await Pend(id, [who], false))[0];

    /// <inheritdoc />
    public async Task Withdraw(Guid id, IReadOnlyList<Guid> tickets)
    {
        if (tickets.Count > 0)
        {
            await workspaces.UpdateCredit(id, credit => credit is null ? null : credit with { Pending = [.. credit.Pending.Where(entry => !tickets.Contains(entry.Ticket))] });
            await Publish(id, false);
        }
    }

    /// <inheritdoc />
    public async Task CoAuthor(Guid id, IReadOnlyList<Contributor> people)
    {
        await workspaces.UpdateCredit(id, credit => Add(Open(credit), people));
        await Publish(id, false);
    }

    /// <inheritdoc />
    public async Task Credit(Guid id, Contributor who)
    {
        await workspaces.UpdateCredit(id, credit => Add(Open(credit), [who]) with { Asker = who });
        await Publish(id, false);
    }

    /// <inheritdoc />
    public Task RecordQueued(Guid id, Guid inputId, Contributor who) => workspaces.UpdateCredit(id, credit =>
    {
        StoredCredit record = credit ?? new() { Settled = true };
        Dictionary<Guid, IReadOnlyList<Contributor>> queued = new(record.Queued) { [inputId] = [.. record.Queued.GetValueOrDefault(inputId, []).Append(who).Distinct()] };
        return record with { Queued = queued };
    });

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> Sent(Guid id, Guid inputId, GitPerson? sender)
    {
        IReadOnlyList<Contributor> reworded = workspaces.GetCredit(id)?.Queued.GetValueOrDefault(inputId) ?? [];
        IReadOnlyList<Guid> tickets = await Pend(id, [.. reworded.Prepend(new Contributor { Guest = sender }).Distinct()], false);

        if (reworded.Count > 0)
        {
            await workspaces.UpdateCredit(id, credit => credit is null ? null : credit with { Queued = credit.Queued.Where(pair => pair.Key != inputId).ToDictionary() });
        }

        return tickets;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Contributor>> RecordLoop(Guid id, Contributor who, bool anew)
    {
        IReadOnlyList<Contributor> before = workspaces.GetCredit(id)?.Loop ?? [];
        await SetLoop(id, [.. (anew ? [] : before).Append(who).Distinct()]);
        return before;
    }

    /// <inheritdoc />
    public Task SetLoop(Guid id, IReadOnlyList<Contributor> people) => workspaces.UpdateCredit(id, credit => (credit ?? new() { Settled = true }) with { Loop = people });

    /// <inheritdoc />
    public GitPerson? LoopSender(Guid id) => workspaces.GetCredit(id)?.Loop.FirstOrDefault()?.Guest;

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> Run(Guid id) => workspaces.GetCredit(id)?.Loop is { Count: > 0 } loop ? await Pend(id, loop, true) : await Pend(id, [new Contributor()], true);

    /// <inheritdoc />
    public async Task Ran(Guid id, Contributor who)
    {
        await workspaces.UpdateCredit(id, credit => (credit ?? new() { Settled = true }) with { Asker = who });
        await Publish(id, true);
    }

    /// <inheritdoc />
    public async Task<Contributor?> SetMerger(Guid id, Contributor? who)
    {
        Contributor? before = workspaces.GetCredit(id)?.Merger;
        await workspaces.UpdateCredit(id, credit => (credit ?? new() { Settled = true }) with { Merger = who });
        return before;
    }

    /// <inheritdoc />
    public async Task Bring(Guid mainId, Guid sideId)
    {
        await Resolve(sideId, null);

        if (workspaces.GetCredit(sideId) is { } side)
        {
            await workspaces.UpdateCredit(mainId, credit => Add(Open(credit), side.Contributors) with { Merger = side.Merger });
        }
    }

    /// <inheritdoc />
    public async Task<CommitSignature> Automatic(Guid id, CancellationToken cancellation)
    {
        await Resolve(id, null);
        StoredCredit credit = workspaces.GetCredit(id) ?? new();
        return await Sign(id, credit is { Settled: false, Contributors.Count: > 0 } ? credit.Contributors : credit.Asked, credit.Merger ?? new(), cancellation);
    }

    /// <inheritdoc />
    public async Task<CommitSignature> By(Guid id, Contributor who, CancellationToken cancellation)
    {
        await Resolve(id, null);
        return await Sign(id, workspaces.GetCredit(id) is { Settled: false } credit ? credit.Contributors : [], who, cancellation);
    }

    /// <inheritdoc />
    public async Task Committed(Guid id)
    {
        // The work of a change stays one until the change is merged.
        if (!IsChange(id) && workspaces.GetCredit(id) is not null)
        {
            await workspaces.UpdateCredit(id, credit => credit is null ? null : credit with { Settled = true, Merger = null, Asked = [] });
        }
    }

    /// <inheritdoc />
    public IDisposable Use(CommitSignature signature) => scope.Use(signature);

    private bool IsChange(Guid id) => workspaces.GetSide(id) is { Title: not null };

    private StoredCredit Open(StoredCredit? credit) => credit is null ? new() : credit.Settled ? credit with { Contributors = [], Settled = false } : credit;

    private StoredCredit Add(StoredCredit credit, IEnumerable<Contributor> more) => credit with { Contributors = [.. credit.Contributors.Concat(more).Distinct()] };

    private async Task<IReadOnlyList<Guid>> Pend(Guid id, IReadOnlyList<Contributor> people, bool first)
    {
        string? before = await Content(id);
        List<PendingCredit> entries = [.. people.Select(who => new PendingCredit { Ticket = Guid.NewGuid(), Who = who, Before = before })];
        await workspaces.UpdateCredit(id, credit =>
        {
            StoredCredit record = credit ?? new() { Settled = true };
            return record with { Pending = first ? [.. entries, .. record.Pending] : [.. record.Pending, .. entries], Asker = people[^1] };
        });
        await Publish(id, false);
        return [.. entries.Select(entry => entry.Ticket)];
    }

    // Credits those of the given entries, or of all of them, whose work left the files other than it found them.
    private async Task Resolve(Guid id, IReadOnlyList<Guid>? tickets)
    {
        SemaphoreSlim gate = resolving.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();

        try
        {
            List<PendingCredit> ended = [.. (workspaces.GetCredit(id)?.Pending ?? []).Where(entry => tickets is null || tickets.Contains(entry.Ticket))];

            if (ended.Count == 0)
            {
                return;
            }

            string? now = await Content(id);
            List<Contributor> changed = [.. ended.Where(entry => entry.Before is null || now is null || entry.Before != now).Select(entry => entry.Who)];
            await workspaces.UpdateCredit(id, credit =>
            {
                if (credit is null)
                {
                    return null;
                }

                StoredCredit left = credit with { Pending = [.. credit.Pending.Where(entry => ended.All(done => done.Ticket != entry.Ticket))], Asked = [.. ended.Select(entry => entry.Who).Distinct()] };
                return changed.Count == 0 ? left : Add(Open(left), changed);
            });
        }
        finally
        {
            gate.Release();
        }
    }

    // What the files hold, as git would record it, which committing them does not change.
    private async Task<string?> Content(Guid id)
    {
        try
        {
            WorkspaceInfo workspace = await workspaces.Get(id, CancellationToken.None);

            if (workspace.Tracking == TrackingMode.None)
            {
                return null;
            }

            GitOutput found = await git.Run(workspace.Folder, ["rev-parse", "--path-format=absolute", "--git-path", "index"], CancellationToken.None);

            if (found.ExitCode != 0)
            {
                return null;
            }

            string index = found.Output.Trim();
            string copy = Path.Combine(git.IsIsolated(workspace.Folder) ? Path.GetDirectoryName(index)! : Path.GetTempPath(), $"autoremote-credit-index-{Guid.NewGuid():N}");

            try
            {
                if (File.Exists(index))
                {
                    File.Copy(index, copy);
                }

                Dictionary<string, string> environment = new() { ["GIT_INDEX_FILE"] = copy };
                GitOutput added = await git.Run(workspace.Folder, ["add", "-A"], environment, CancellationToken.None);
                GitOutput tree = await git.Run(workspace.Folder, ["write-tree"], environment, CancellationToken.None);
                return added.ExitCode == 0 && tree.ExitCode == 0 ? tree.Output.Trim() : null;
            }
            finally
            {
                File.Delete(copy);
            }
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The AI and scripts commit with their own git, which is told the names only while they may be at work.
    private async Task Publish(Guid id, bool script)
    {
        if (agents is null)
        {
            return;
        }

        try
        {
            WorkspaceInfo workspace = await workspaces.Get(id, CancellationToken.None);

            if (workspace.Tracking == TrackingMode.None || workspaces.GetCredit(id) is not { } credit)
            {
                return;
            }

            if (credit.Pending.Count == 0 && !script)
            {
                await agents.Clear(workspace.Folder, CancellationToken.None);
                return;
            }

            Contributor committer = credit.Merger ?? credit.Asker ?? new();
            IReadOnlyList<Contributor> authors = [.. (credit.Settled ? [] : credit.Contributors).Concat(credit.Pending.Select(entry => entry.Who)).Distinct()];
            await agents.Write(workspace.Folder, await Sign(id, authors, committer, CancellationToken.None), CancellationToken.None);
        }
        catch (Exception exception) when (exception is RequestException or IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<CommitSignature> Sign(Guid id, IReadOnlyList<Contributor> contributors, Contributor committer, CancellationToken cancellation)
    {
        string folder = (await workspaces.Get(id, cancellation)).Folder;
        List<GitPerson> authors = [];
        contributors = [.. contributors.Where(IsCredited).Select(Current)];
        committer = IsCredited(committer) ? Current(committer) : new();

        foreach (Contributor contributor in contributors.Count > 0 ? contributors : [committer])
        {
            if (await Person(id, folder, contributor, cancellation) is { } person && !authors.Any(other => string.Equals(other.Email, person.Email, StringComparison.OrdinalIgnoreCase)))
            {
                authors.Add(person);
            }
        }

        return new() { Author = authors.FirstOrDefault(), Committer = await Person(id, folder, committer, cancellation), CoAuthors = [.. authors.Skip(1)] };
    }

    // An account is left out of commits until it is verified, which is looked at when the commit is made.
    private bool IsCredited(Contributor contributor) => contributor.Guest?.Account is not { } account || accounts?.Get(account) is { IsVerified: true };

    private Contributor Current(Contributor contributor)
        => contributor.Guest?.Account is { } id && accounts?.Get(id) is { } account ? new() { Guest = new GitPerson(account.Name, account.Email) { Account = id } } : contributor;

    private async Task<GitPerson?> Person(Guid id, string folder, Contributor contributor, CancellationToken cancellation)
    {
        if ((contributor.Guest ?? workspaces.GetOwner(id) ?? serverOwner?.Invoke()) is { } known)
        {
            return known;
        }

        string name = (await git.Run(folder, ["config", "user.name"], cancellation)).Output.Trim();
        string email = (await git.Run(folder, ["config", "user.email"], cancellation)).Output.Trim();
        return name.Length > 0 && email.Length > 0 ? new(name, email) : null;
    }

    private void Heard(RemoteEvent heard)
    {
        // Only what was given before this end of work is looked at, not what is about to start.
        if (heard is { Kind: RemoteEventKind.StateChanged, State: WorkspaceState.Ready } && workspaces.GetCredit(heard.WorkspaceId) is { } credit && (credit.Pending.Count > 0 || !credit.Settled))
        {
            _ = Task.Run(() => Settle(heard.WorkspaceId, [.. credit.Pending.Select(entry => entry.Ticket)]));
        }
    }

    private async Task Settle(Guid id, IReadOnlyList<Guid> tickets)
    {
        try
        {
            await Resolve(id, tickets);
            await Publish(id, false);

            if (IsChange(id) || workspaces.GetCredit(id) is not { Settled: false, Pending.Count: 0 } seen)
            {
                return;
            }

            // Work that ends with nothing to commit, as a question does, leaves nothing to credit later changes to.
            WorkspaceInfo workspace = await workspaces.Get(id, CancellationToken.None);
            GitOutput status = await git.Run(workspace.Folder, ["status", "--porcelain"], CancellationToken.None);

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
