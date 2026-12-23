namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The accounts of the workspaces tracked in managed mode, their invite links and who else gets in.
/// </summary>
internal interface IAccounts
{
    /// <summary>
    /// Reads what was stored.
    /// </summary>
    /// <param name="dataFolder">The data folder of the server.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>A task that completes once the accounts are known.</returns>
    Task Open(string dataFolder, CancellationToken cancellation);

    /// <summary>
    /// Gets who gets into a workspace without being invited.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>The settings, which let nobody in until they are set.</returns>
    AccountSettings Settings(Guid workspaceId);

    /// <summary>
    /// Changes who gets into a workspace without being invited.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once they are kept.</returns>
    Task SetSettings(Guid workspaceId, AccountSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Lists the accounts, invite links and settings of a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="viewer">The level of who asks, or <see langword="null" /> for the owner.</param>
    /// <returns>The list, which says which accounts the viewer may change.</returns>
    AccountDirectory Directory(Guid workspaceId, GuestLevel? viewer);

    /// <summary>
    /// Adds to the history of who did what to whose access.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="entry">What was done; its time is set here.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it is kept.</returns>
    Task Note(Guid workspaceId, StoredMemberEvent entry, CancellationToken cancellation);

    /// <summary>
    /// Tells whether an invite link of a workspace still works.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="invite">The secret of the link.</param>
    /// <returns><see langword="true" /> while an account can be made with it.</returns>
    bool IsInvited(Guid workspaceId, string invite);

    /// <summary>
    /// Makes a Reporter account and signs in to it.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="name">The name.</param>
    /// <param name="email">The email.</param>
    /// <param name="password">The password.</param>
    /// <param name="invite">The secret of the invite link it is made through, or <see langword="null" /> for the workspace's page.</param>
    /// <param name="from">Where the request comes from, which limits how many accounts it makes.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The secret of the session.</returns>
    /// <exception cref="RequestException">The account cannot be made.</exception>
    Task<string> Join(Guid workspaceId, string name, string email, string password, string? invite, IPAddress? from, CancellationToken cancellation);

    /// <summary>
    /// Signs in with an email and password.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="email">The email.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The secret of the session, or <see langword="null" /> when the two do not fit an account of the workspace.</returns>
    Task<string?> SignIn(Guid workspaceId, string email, string password, CancellationToken cancellation);

    /// <summary>
    /// Sets the password a reset link allows, which ends every other session, and signs in.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="reset">The secret of the link.</param>
    /// <param name="password">The new password.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The secret of the session, or <see langword="null" /> when the link no longer works.</returns>
    /// <exception cref="RequestException">The password cannot be used.</exception>
    Task<string?> Reset(Guid workspaceId, string reset, string password, CancellationToken cancellation);

    /// <summary>
    /// Finds the account a session is signed in to.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="token">The secret of the session.</param>
    /// <returns>The account and what names the session, or <see langword="null" /> when the session ended.</returns>
    (Account Account, string Session)? Resume(Guid workspaceId, string token);

    /// <summary>
    /// Gets an account.
    /// </summary>
    /// <param name="id">The account.</param>
    /// <returns>The account, or <see langword="null" /> when there is none.</returns>
    Account? Get(Guid id);

    /// <summary>
    /// Approves a waiting account.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="id">The account.</param>
    /// <param name="verify">Whether it is verified too.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task Approve(Guid workspaceId, Guid id, bool verify, CancellationToken cancellation);

    /// <summary>
    /// Marks an account verified or not.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="id">The account.</param>
    /// <param name="verified">Whether it is.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task SetVerified(Guid workspaceId, Guid id, bool verified, CancellationToken cancellation);

    /// <summary>
    /// Gives an account another level, which drops its connections so that they connect again with it.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="id">The account.</param>
    /// <param name="level">The level.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task SetLevel(Guid workspaceId, Guid id, GuestLevel level, CancellationToken cancellation);

    /// <summary>
    /// Deactivates an account, which signs it out, or lets it be used again.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="id">The account.</param>
    /// <param name="active">Whether it can be used.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task SetActive(Guid workspaceId, Guid id, bool active, CancellationToken cancellation);

    /// <summary>
    /// Deletes an account, which signs it out and frees its email.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="id">The account.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it is gone.</returns>
    Task Delete(Guid workspaceId, Guid id, CancellationToken cancellation);

    /// <summary>
    /// Makes a link that sets a new password for an account, which replaces any made before.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="id">The account.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The secret of the link.</returns>
    Task<string> CreateReset(Guid workspaceId, Guid id, CancellationToken cancellation);

    /// <summary>
    /// Changes what its holder may change of an account. A new name or email ends its verification, and a new password every other session.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="id">The account.</param>
    /// <param name="name">The name.</param>
    /// <param name="email">The email.</param>
    /// <param name="password">The new password, or <see langword="null" /> to keep it.</param>
    /// <param name="current">The password in use, needed with a new one.</param>
    /// <param name="session">The session that asks, which stays.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task Update(Guid workspaceId, Guid id, string name, string email, string? password, string? current, string? session, CancellationToken cancellation);

    /// <summary>
    /// Ends a session.
    /// </summary>
    /// <param name="id">The account.</param>
    /// <param name="session">What names the session.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it is over.</returns>
    Task SignOut(Guid id, string session, CancellationToken cancellation);

    /// <summary>
    /// Makes an invite link.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="settings">What it allows.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it is made.</returns>
    Task CreateInvite(Guid workspaceId, InviteSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Changes an invite link.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="inviteId">The link.</param>
    /// <param name="settings">What it allows from now.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it holds.</returns>
    Task UpdateInvite(Guid workspaceId, Guid inviteId, InviteSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Ends an invite link.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="inviteId">The link.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it is gone.</returns>
    Task RevokeInvite(Guid workspaceId, Guid inviteId, CancellationToken cancellation);

    /// <summary>
    /// Tells whether a workspace has an account that can be used, so that people are named in it.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns><see langword="true" /> if it has.</returns>
    bool IsShared(Guid workspaceId);

    /// <summary>
    /// Watches a connection of an account, so that what ends its access drops it.
    /// </summary>
    /// <param name="id">The account.</param>
    /// <param name="session">What names the session of the connection.</param>
    /// <param name="drop">Closes the connection.</param>
    /// <returns>What ends the watch when the connection ends, or <see langword="null" /> when the account can no longer connect.</returns>
    IDisposable? Admit(Guid id, string session, Action drop);

    /// <summary>
    /// Drops every connection of the accounts of a workspace, which stay.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    void Disconnect(Guid workspaceId);

    /// <summary>
    /// Removes everything of a workspace that is gone.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once it is removed.</returns>
    Task Forget(Guid workspaceId, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class Accounts(IPasswordHasher hasher, IEventHub events, TimeProvider time) : IAccounts
{
    private readonly Lock gate = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly Dictionary<Guid, StoredDirectory> directories = [];

    private readonly Dictionary<Guid, List<(string Session, Action Drop)>> live = [];

    private readonly Dictionary<IPAddress, Queue<DateTimeOffset>> joins = [];

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly Regex address = new(@"^[^\s<>@]+@[^\s<>@]+$");

    // Characters that could be taken for the checkmark of a verified name.
    private readonly string checkmarks = "\u2713\u2714\u2705\u2611\u221A";

    private readonly string[] reserved = ["Anonymous", "Owner"];

    private readonly int maxName = 40;

    private readonly int maxEmail = 200;

    private readonly int minPassword = 8;

    private readonly int maxPassword = 200;

    private readonly int maxSessions = 20;

    private readonly int joinsPerAddress = 10;

    private readonly TimeSpan joinWindow = TimeSpan.FromHours(1);

    private readonly TimeSpan sessionLife = TimeSpan.FromDays(90);

    private readonly TimeSpan resetLife = TimeSpan.FromHours(24);

    private string path = string.Empty;

    /// <inheritdoc />
    public async Task Open(string dataFolder, CancellationToken cancellation)
    {
        path = Path.Combine(dataFolder, "accounts.json");

        if (!File.Exists(path))
        {
            return;
        }

        List<StoredDirectory>? read;

        try
        {
            read = JsonSerializer.Deserialize<List<StoredDirectory>>(await File.ReadAllTextAsync(path, cancellation), options);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The file '{path}' is not valid JSON: {exception.Message}", exception);
        }

        lock (gate)
        {
            directories.Clear();

            foreach (StoredDirectory directory in read ?? [])
            {
                directories[directory.WorkspaceId] = directory;
            }
        }
    }

    /// <inheritdoc />
    public AccountSettings Settings(Guid workspaceId)
    {
        lock (gate)
        {
            return directories.GetValueOrDefault(workspaceId)?.Settings ?? new();
        }
    }

    /// <inheritdoc />
    public async Task SetSettings(Guid workspaceId, AccountSettings settings, CancellationToken cancellation)
    {
        if (!Enum.IsDefined(settings.Anonymous))
        {
            throw new RequestException("Choose what anonymous visitors may do.");
        }

        lock (gate)
        {
            Of(workspaceId).Settings = settings;
        }

        await Changed(workspaceId, cancellation);
    }

    /// <inheritdoc />
    public async Task Note(Guid workspaceId, StoredMemberEvent entry, CancellationToken cancellation)
    {
        lock (gate)
        {
            Of(workspaceId).History.Add(entry with { Time = time.GetUtcNow() });
        }

        await Changed(workspaceId, cancellation);
    }

    /// <inheritdoc />
    public AccountDirectory Directory(Guid workspaceId, GuestLevel? viewer)
    {
        lock (gate)
        {
            StoredDirectory directory = directories.GetValueOrDefault(workspaceId) ?? new() { WorkspaceId = workspaceId };

            return new()
            {
                Members = [.. directory.Accounts.OrderByDescending(account => account.IsPending).ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase).Select(account => new MemberInfo
                {
                    Id = account.Id,
                    Name = account.Name,
                    Email = account.Email,
                    Level = account.Level,
                    IsPending = account.IsPending,
                    IsDeactivated = account.IsDeactivated,
                    IsVerified = account.IsVerified,
                    CreatedAt = account.CreatedAt,
                    LastUsedAt = account.LastUsedAt,
                    CanManage = viewer is not { } level || account.Level < level
                })],
                Invites = [.. directory.Invites.Where(Works).OrderByDescending(invite => invite.CreatedAt).Select(invite => new InviteInfo { Id = invite.Id, Token = invite.Token, Uses = invite.Uses, Used = invite.Used, Approval = invite.Approval, CreatedAt = invite.CreatedAt, ExpiresAt = invite.ExpiresAt })],
                Settings = directory.Settings,
                History = [.. directory.History.AsEnumerable().Reverse().Select(entry => new MemberEvent
                {
                    Time = entry.Time,
                    // Without an account it was the owner, who is always verified.
                    Actor = entry.ActorId is { } actor ? Named(directory, actor, entry.ActorName) : new ChangePerson { Name = entry.ActorName, IsVerified = true },
                    Action = entry.Action,
                    Target = entry.TargetId is { } target ? Named(directory, target, entry.TargetName) : new ChangePerson { Name = entry.TargetName, Look = entry.TargetLook },
                    Level = entry.Level
                })]
            };
        }
    }

    /// <inheritdoc />
    public bool IsInvited(Guid workspaceId, string invite)
    {
        lock (gate)
        {
            return Invite(workspaceId, invite) is not null;
        }
    }

    /// <inheritdoc />
    public async Task<string> Join(Guid workspaceId, string name, string email, string password, string? invite, IPAddress? from, CancellationToken cancellation)
    {
        (string trimmed, string mail) = Checked(name, email);
        RequireUsable(password);

        lock (gate)
        {
            RequireJoinable(workspaceId, mail, invite);
            Count(from);
        }

        // Made outside the lock, since it is slow on purpose.
        string hashed = hasher.Hash(password);
        (string token, StoredSession session, Guid id) = Session(Guid.NewGuid());

        lock (gate)
        {
            StoredInvite? used = RequireJoinable(workspaceId, mail, invite);
            StoredDirectory directory = Of(workspaceId);
            bool pending = used is null ? directory.Settings.ApproveSignUps : used.Approval == InviteApproval.Required || used.Approval == InviteApproval.Default && directory.Settings.ApproveInvited;

            StoredAccount made = new() { Id = id, Name = trimmed, Email = mail, Password = hashed, IsPending = pending, CreatedAt = time.GetUtcNow() };
            made.Sessions.Add(session);
            directory.Accounts.Add(made);

            if (used is not null)
            {
                used.Used++;
                used.Uses -= used.Uses is null ? null : 1;

                if (used.Uses is <= 0)
                {
                    directory.Invites.Remove(used);
                }
            }
        }

        await Changed(workspaceId, cancellation);
        return token;
    }

    /// <inheritdoc />
    public async Task<string?> SignIn(Guid workspaceId, string email, string password, CancellationToken cancellation)
    {
        StoredAccount? found;

        lock (gate)
        {
            found = directories.GetValueOrDefault(workspaceId)?.Accounts.FirstOrDefault(account => string.Equals(account.Email, email.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (password.Length > maxPassword || !hasher.Verify(password, found?.Password) || found is null)
        {
            return null;
        }

        if (found.IsDeactivated)
        {
            throw new RequestException("This account is deactivated.");
        }

        (string token, StoredSession session, Guid _) = Session(found.Id);

        lock (gate)
        {
            if (Find(workspaceId, found.Id) != found)
            {
                return null;
            }

            Keep(found, session);
        }

        await Save(cancellation);
        return token;
    }

    /// <inheritdoc />
    public async Task<string?> Reset(Guid workspaceId, string reset, string password, CancellationToken cancellation)
    {
        RequireUsable(password);
        StoredAccount? found;

        lock (gate)
        {
            found = Resettable(workspaceId, reset);
        }

        if (found is null)
        {
            return null;
        }

        string hashed = hasher.Hash(password);
        (string token, StoredSession session, Guid _) = Session(found.Id);
        List<Action> drops;

        lock (gate)
        {
            if (Resettable(workspaceId, reset) != found)
            {
                return null;
            }

            found.Password = hashed;
            found.Reset = null;
            found.ResetExpiresAt = null;
            found.Sessions.Clear();
            found.Sessions.Add(session);
            drops = Take(found.Id);
        }

        Drop(drops);
        await Changed(workspaceId, cancellation);
        return token;
    }

    /// <inheritdoc />
    public (Account Account, string Session)? Resume(Guid workspaceId, string token)
    {
        if (Parse(token, "at1") is not (Guid id, string hash))
        {
            return null;
        }

        lock (gate)
        {
            if (Find(workspaceId, id) is not { } account || account.Sessions.FirstOrDefault(session => Same(session.Hash, hash)) is not { } found || time.GetUtcNow() - found.LastUsedAt >= sessionLife)
            {
                return null;
            }

            found.LastUsedAt = time.GetUtcNow();
            account.LastUsedAt = found.LastUsedAt;
            return (Describe(workspaceId, account), found.Hash);
        }
    }

    /// <inheritdoc />
    public Account? Get(Guid id)
    {
        lock (gate)
        {
            foreach (StoredDirectory directory in directories.Values)
            {
                if (directory.Accounts.FirstOrDefault(account => account.Id == id) is { } found)
                {
                    return Describe(directory.WorkspaceId, found);
                }
            }

            return null;
        }
    }

    /// <inheritdoc />
    public Task Approve(Guid workspaceId, Guid id, bool verify, CancellationToken cancellation) => Change(workspaceId, id, account =>
    {
        account.IsPending = false;
        account.IsVerified |= verify;
    }, true, cancellation);

    /// <inheritdoc />
    public Task SetVerified(Guid workspaceId, Guid id, bool verified, CancellationToken cancellation) => Change(workspaceId, id, account => account.IsVerified = verified, false, cancellation);

    /// <inheritdoc />
    public Task SetLevel(Guid workspaceId, Guid id, GuestLevel level, CancellationToken cancellation) => Change(workspaceId, id, account => account.Level = level, true, cancellation);

    /// <inheritdoc />
    public Task SetActive(Guid workspaceId, Guid id, bool active, CancellationToken cancellation) => Change(workspaceId, id, account =>
    {
        account.IsDeactivated = !active;

        if (!active)
        {
            account.Sessions.Clear();
            account.Reset = null;
        }
    }, !active, cancellation);

    /// <inheritdoc />
    public async Task Delete(Guid workspaceId, Guid id, CancellationToken cancellation)
    {
        List<Action> drops;

        lock (gate)
        {
            StoredAccount found = Require(workspaceId, id);
            Of(workspaceId).Accounts.Remove(found);
            drops = Take(id);
        }

        Drop(drops);
        await Changed(workspaceId, cancellation);
    }

    /// <inheritdoc />
    public async Task<string> CreateReset(Guid workspaceId, Guid id, CancellationToken cancellation)
    {
        string secret = Secret();

        lock (gate)
        {
            StoredAccount found = Require(workspaceId, id);
            found.Reset = Hash(secret);
            found.ResetExpiresAt = time.GetUtcNow() + resetLife;
        }

        await Save(cancellation);
        return $"rt1.{id:N}.{secret}";
    }

    /// <inheritdoc />
    public async Task Update(Guid workspaceId, Guid id, string name, string email, string? password, string? current, string? session, CancellationToken cancellation)
    {
        (string trimmed, string mail) = Checked(name, email);
        string? hashed = null;

        if (!string.IsNullOrEmpty(password))
        {
            RequireUsable(password);
            string? stored;

            lock (gate)
            {
                stored = Require(workspaceId, id).Password;
            }

            if (current is null || current.Length > maxPassword || !hasher.Verify(current, stored))
            {
                throw new RequestException("The current password is wrong.");
            }

            hashed = hasher.Hash(password);
        }

        List<Action> drops = [];

        lock (gate)
        {
            StoredAccount found = Require(workspaceId, id);

            if (Of(workspaceId).Accounts.Any(account => account != found && string.Equals(account.Email, mail, StringComparison.OrdinalIgnoreCase)))
            {
                throw new RequestException("An account with this email already exists.");
            }

            // Whoever was verified under one name and email must not pass as another.
            if (found.Name != trimmed || !string.Equals(found.Email, mail, StringComparison.OrdinalIgnoreCase))
            {
                found.IsVerified = false;
            }

            found.Name = trimmed;
            found.Email = mail;

            if (hashed is not null)
            {
                found.Password = hashed;
                found.Reset = null;
                found.Sessions.RemoveAll(entry => entry.Hash != session);
                drops = Take(id, session);
            }
        }

        Drop(drops);
        await Changed(workspaceId, cancellation);
    }

    /// <inheritdoc />
    public async Task SignOut(Guid id, string session, CancellationToken cancellation)
    {
        lock (gate)
        {
            foreach (StoredAccount account in directories.Values.SelectMany(directory => directory.Accounts).Where(account => account.Id == id))
            {
                account.Sessions.RemoveAll(entry => entry.Hash == session);
            }
        }

        await Save(cancellation);
    }

    /// <inheritdoc />
    public async Task CreateInvite(Guid workspaceId, InviteSettings settings, CancellationToken cancellation)
    {
        Require(settings);

        lock (gate)
        {
            StoredDirectory directory = Of(workspaceId);
            directory.Invites.RemoveAll(invite => !Works(invite));

            directory.Invites.Add(new StoredInvite { Id = Guid.NewGuid(), Token = Secret(), Uses = settings.Uses, Approval = settings.Approval, ExpiresAt = settings.ExpiresAt, CreatedAt = time.GetUtcNow() });
        }

        await Changed(workspaceId, cancellation);
    }

    /// <inheritdoc />
    public async Task UpdateInvite(Guid workspaceId, Guid inviteId, InviteSettings settings, CancellationToken cancellation)
    {
        Require(settings);

        lock (gate)
        {
            StoredInvite found = Of(workspaceId).Invites.FirstOrDefault(invite => invite.Id == inviteId && Works(invite)) ?? throw new RequestException("The invite link no longer exists.");
            found.Uses = settings.Uses;
            found.Approval = settings.Approval;
            found.ExpiresAt = settings.ExpiresAt;
        }

        await Changed(workspaceId, cancellation);
    }

    /// <inheritdoc />
    public async Task RevokeInvite(Guid workspaceId, Guid inviteId, CancellationToken cancellation)
    {
        lock (gate)
        {
            if (Of(workspaceId).Invites.RemoveAll(invite => invite.Id == inviteId) == 0)
            {
                throw new RequestException("The invite link no longer exists.");
            }
        }

        await Changed(workspaceId, cancellation);
    }

    /// <inheritdoc />
    public bool IsShared(Guid workspaceId)
    {
        lock (gate)
        {
            return directories.GetValueOrDefault(workspaceId)?.Accounts.Any(account => !account.IsPending) == true;
        }
    }

    /// <inheritdoc />
    public IDisposable? Admit(Guid id, string session, Action drop)
    {
        (string Session, Action Drop) entry = (session, drop);

        lock (gate)
        {
            if (!directories.Values.SelectMany(directory => directory.Accounts).Any(account => account.Id == id && !account.IsDeactivated && account.Sessions.Any(other => other.Hash == session)))
            {
                return null;
            }

            if (!live.TryGetValue(id, out List<(string Session, Action Drop)>? connections))
            {
                live[id] = connections = [];
            }

            connections.Add(entry);
        }

        _ = Save(CancellationToken.None);
        return new Watch(() =>
        {
            lock (gate)
            {
                if (live.TryGetValue(id, out List<(string Session, Action Drop)>? connections))
                {
                    connections.Remove(entry);
                }
            }
        });
    }

    /// <inheritdoc />
    public void Disconnect(Guid workspaceId)
    {
        List<Action> drops;

        lock (gate)
        {
            drops = [.. (directories.GetValueOrDefault(workspaceId)?.Accounts ?? []).SelectMany(account => Take(account.Id))];
        }

        Drop(drops);
    }

    /// <inheritdoc />
    public async Task Forget(Guid workspaceId, CancellationToken cancellation)
    {
        Disconnect(workspaceId);

        lock (gate)
        {
            if (!directories.Remove(workspaceId))
            {
                return;
            }
        }

        await Save(cancellation);
    }

    private StoredDirectory Of(Guid workspaceId)
    {
        if (!directories.TryGetValue(workspaceId, out StoredDirectory? directory))
        {
            directories[workspaceId] = directory = new() { WorkspaceId = workspaceId };
        }

        return directory;
    }

    private StoredAccount? Find(Guid workspaceId, Guid id) => directories.GetValueOrDefault(workspaceId)?.Accounts.FirstOrDefault(account => account.Id == id);

    private StoredAccount Require(Guid workspaceId, Guid id) => Find(workspaceId, id) ?? throw new RequestException("The account no longer exists.");

    private void Require(InviteSettings settings)
    {
        if (settings.Uses < 1)
        {
            throw new RequestException("An invite link is for at least 1 account, or for any number.");
        }

        if (!Enum.IsDefined(settings.Approval))
        {
            throw new RequestException("Choose whether approval is needed.");
        }

        if (settings.ExpiresAt is { } end && end <= time.GetUtcNow())
        {
            throw new RequestException("The expiry must be in the future.");
        }
    }

    // As they are called now, or as they were then once the account is gone.
    private ChangePerson Named(StoredDirectory directory, Guid id, string then)
    {
        StoredAccount? found = directory.Accounts.FirstOrDefault(account => account.Id == id);
        return new ChangePerson { Name = found?.Name ?? then, IsVerified = found?.IsVerified == true };
    }

    private bool Works(StoredInvite invite) => invite.Uses is not <= 0 && (invite.ExpiresAt is not { } end || end > time.GetUtcNow());

    private StoredInvite? Invite(Guid workspaceId, string token) => directories.GetValueOrDefault(workspaceId)?.Invites.FirstOrDefault(invite => Same(invite.Token, token) && Works(invite));

    private StoredInvite? RequireJoinable(Guid workspaceId, string email, string? invite)
    {
        StoredInvite? used = null;

        if (invite is not null)
        {
            used = Invite(workspaceId, invite) ?? throw new RequestException("This invite link no longer works.");
        }
        else if (directories.GetValueOrDefault(workspaceId)?.Settings.SignUp != true)
        {
            throw new RequestException("An account needs an invite link here.");
        }

        if (directories.GetValueOrDefault(workspaceId)?.Accounts.Any(account => string.Equals(account.Email, email, StringComparison.OrdinalIgnoreCase)) == true)
        {
            throw new RequestException("An account with this email already exists.");
        }

        return used;
    }

    private void Count(IPAddress? from)
    {
        if (from is null)
        {
            return;
        }

        DateTimeOffset now = time.GetUtcNow();

        foreach (IPAddress stale in joins.Where(pair => now - pair.Value.Last() >= joinWindow).Select(pair => pair.Key).ToList())
        {
            joins.Remove(stale);
        }

        if (!joins.TryGetValue(from, out Queue<DateTimeOffset>? recent))
        {
            joins[from] = recent = new();
        }

        while (recent.TryPeek(out DateTimeOffset oldest) && now - oldest >= joinWindow)
        {
            recent.Dequeue();
        }

        if (recent.Count >= joinsPerAddress)
        {
            throw new RequestException("Too many accounts were made. Try again later.");
        }

        recent.Enqueue(now);
    }

    private (string Name, string Email) Checked(string name, string email)
    {
        string trimmed = name.Trim();

        if (trimmed.Length == 0 || trimmed.Length > maxName || trimmed.Any(letter => letter is '<' or '>' || char.IsControl(letter) || char.GetUnicodeCategory(letter) == UnicodeCategory.Format || checkmarks.Contains(letter)))
        {
            throw new RequestException($"The name must be 1 to {maxName} characters, without angle brackets or checkmarks.");
        }

        if (reserved.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
        {
            throw new RequestException($"The name \"{trimmed}\" is taken.");
        }

        string mail = email.Trim();

        if (mail.Length > maxEmail || !address.IsMatch(mail))
        {
            throw new RequestException("Enter an email address.");
        }

        return (trimmed, mail);
    }

    private void RequireUsable(string password)
    {
        if (password.Length < minPassword || password.Length > maxPassword)
        {
            throw new RequestException($"The password must be {minPassword} to {maxPassword} characters.");
        }
    }

    private string Secret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private bool Same(string first, string second) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(first), Encoding.UTF8.GetBytes(second));

    private (string Token, StoredSession Session, Guid Id) Session(Guid id)
    {
        string secret = Secret();
        return ($"at1.{id:N}.{secret}", new() { Hash = Hash(secret), LastUsedAt = time.GetUtcNow() }, id);
    }

    private (Guid Id, string Hash)? Parse(string token, string kind)
    {
        string[] parts = token.Split('.');
        return parts.Length == 3 && parts[0] == kind && Guid.TryParseExact(parts[1], "N", out Guid id) ? (id, Hash(parts[2])) : null;
    }

    private StoredAccount? Resettable(Guid workspaceId, string reset)
        => Parse(reset, "rt1") is (Guid id, string hash) && Find(workspaceId, id) is { IsDeactivated: false, Reset: { } stored } account && Same(stored, hash) && account.ResetExpiresAt > time.GetUtcNow() ? account : null;

    private void Keep(StoredAccount account, StoredSession session)
    {
        account.Sessions.RemoveAll(entry => time.GetUtcNow() - entry.LastUsedAt >= sessionLife);
        account.Sessions.Add(session);

        while (account.Sessions.Count > maxSessions)
        {
            account.Sessions.Remove(account.Sessions.MinBy(entry => entry.LastUsedAt)!);
        }
    }

    private Account Describe(Guid workspaceId, StoredAccount account) => new(account.Id, workspaceId, account.Name, account.Email, account.Level, account.IsPending, account.IsDeactivated, account.IsVerified);

    private async Task Change(Guid workspaceId, Guid id, Action<StoredAccount> change, bool drop, CancellationToken cancellation)
    {
        List<Action> drops = [];

        lock (gate)
        {
            change(Require(workspaceId, id));

            if (drop)
            {
                drops = Take(id);
            }
        }

        Drop(drops);
        await Changed(workspaceId, cancellation);
    }

    private List<Action> Take(Guid id, string? kept = null)
    {
        if (!live.TryGetValue(id, out List<(string Session, Action Drop)>? connections))
        {
            return [];
        }

        List<Action> taken = [.. connections.Where(entry => entry.Session != kept).Select(entry => entry.Drop)];
        connections.RemoveAll(entry => entry.Session != kept);
        return taken;
    }

    private void Drop(List<Action> drops)
    {
        foreach (Action drop in drops)
        {
            try
            {
                drop();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or SocketException)
            {
            }
        }
    }

    private async Task Changed(Guid workspaceId, CancellationToken cancellation)
    {
        await Save(cancellation);
        events.Publish(new RemoteEvent { Kind = RemoteEventKind.MembersChanged, WorkspaceId = workspaceId });
    }

    private async Task Save(CancellationToken cancellation)
    {
        if (path.Length == 0)
        {
            return;
        }

        await writing.WaitAsync(cancellation);

        try
        {
            string text;

            lock (gate)
            {
                text = JsonSerializer.Serialize(directories.Values, options);
            }

            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, text, CancellationToken.None);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(temporary, path, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            writing.Release();
        }
    }

    private sealed class Watch(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
