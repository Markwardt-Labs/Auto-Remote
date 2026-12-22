namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The guest keys of the workspaces: made by the owner, checked when a guest connects, and revoked.
/// </summary>
internal interface IGuestKeys
{
    /// <summary>
    /// Reads the keys kept in the data folder.
    /// </summary>
    /// <param name="dataFolder">The server's data folder.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>A task that completes once the keys are known.</returns>
    Task Open(string dataFolder, CancellationToken cancellation);

    /// <summary>
    /// Makes a key for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace the key opens.</param>
    /// <param name="label">Who the key is for.</param>
    /// <param name="email">The email that commits of the guest's work are made with.</param>
    /// <param name="expiresAt">When the key stops working, or <see langword="null" /> for never.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <param name="level">What the key allows in a workspace tracked in simple mode.</param>
    /// <param name="createdBy">The key whose holder makes it, or <see langword="null" /> for the owner.</param>
    /// <returns>The key as listed and its secret, which is not kept and cannot be asked for again.</returns>
    /// <exception cref="RequestException">The label is empty or too long, or the expiry has passed.</exception>
    Task<(GuestKeyInfo Info, string Secret)> Create(Guid workspaceId, string label, string email, DateTimeOffset? expiresAt, CancellationToken cancellation, GuestLevel level = GuestLevel.Developer, Guid? createdBy = null);

    /// <summary>
    /// Lists the keys of a workspace, the newest first.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>The keys.</returns>
    IReadOnlyList<GuestKeyInfo> List(Guid workspaceId);

    /// <summary>
    /// Revokes a key and drops the guests connected with it.
    /// </summary>
    /// <param name="workspaceId">The workspace the key must belong to.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <param name="withCreated">Whether the keys its holder made, and those made with them in turn, are revoked too.</param>
    /// <returns><see langword="true" /> if the key exists for that workspace.</returns>
    Task<bool> Revoke(Guid workspaceId, Guid keyId, CancellationToken cancellation, bool withCreated = false);

    /// <summary>
    /// Gives a key merge access to pending changes, or takes it away.
    /// </summary>
    /// <param name="workspaceId">The workspace the key opens.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="canMerge">Whether it may merge.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns><see langword="false" /> when no such key exists.</returns>
    Task<bool> SetMerge(Guid workspaceId, Guid keyId, bool canMerge, CancellationToken cancellation);

    /// <summary>
    /// Changes the name and email of who a key is for.
    /// </summary>
    /// <param name="workspaceId">The workspace of the key.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="label">The name.</param>
    /// <param name="email">The email.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns><see langword="false" /> if the workspace has no such key.</returns>
    /// <exception cref="RequestException">The name or email cannot be used.</exception>
    Task<bool> Update(Guid workspaceId, Guid keyId, string label, string email, CancellationToken cancellation);

    /// <summary>
    /// Tells whether a workspace has a key that was not revoked, so that it is shared.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns><see langword="true" /> if it has.</returns>
    bool IsShared(Guid workspaceId);

    /// <summary>
    /// Tells the name and email of who a key is for, as they are now.
    /// </summary>
    /// <param name="keyId">The key.</param>
    /// <returns>Them, or <see langword="null" /> when there is no such key.</returns>
    GitPerson? Person(Guid keyId);

    /// <summary>
    /// Tells whether a key may merge pending changes.
    /// </summary>
    /// <param name="keyId">The key.</param>
    /// <returns><see langword="true" /> if it has merge access.</returns>
    bool CanMerge(Guid keyId);

    /// <summary>
    /// Gets the level a key has, whether or not it still works.
    /// </summary>
    /// <param name="keyId">The key.</param>
    /// <returns>The level, <see cref="GuestLevel.Reporter" /> for a key that is revoked or unknown.</returns>
    GuestLevel Level(Guid keyId);

    /// <summary>
    /// Gets what is known of a key that still works.
    /// </summary>
    /// <param name="keyId">The key.</param>
    /// <returns>The key, or <see langword="null" /> when it is revoked, expired or unknown.</returns>
    GuestKeyInfo? Get(Guid keyId);

    /// <summary>
    /// Changes the level of a key and drops its connections, which connect again with it.
    /// </summary>
    /// <param name="workspaceId">The workspace the key opens.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="level">The new level.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns><see langword="false" /> when the workspace has no such key.</returns>
    Task<bool> SetLevel(Guid workspaceId, Guid keyId, GuestLevel level, CancellationToken cancellation);

    /// <summary>
    /// Lets the holder of a key make keys below its level, or no longer, and drops its connections, which connect again knowing it.
    /// </summary>
    /// <param name="workspaceId">The workspace the key opens.</param>
    /// <param name="keyId">The key.</param>
    /// <param name="canInvite">Whether it may.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns><see langword="false" /> when the workspace has no such key.</returns>
    Task<bool> SetInvite(Guid workspaceId, Guid keyId, bool canInvite, CancellationToken cancellation);

    /// <summary>
    /// Revokes every key of a workspace that is gone.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes once the keys are revoked.</returns>
    Task Forget(Guid workspaceId, CancellationToken cancellation);

    /// <summary>
    /// Checks the secret a guest presents without using the key up.
    /// </summary>
    /// <param name="secret">The key a guest sent.</param>
    /// <returns>What the key opens, or <see langword="null" /> when it is not a key, was revoked or expired.</returns>
    GuestGrant? Find(string secret);

    /// <summary>
    /// Counts a connection against a key and watches it, so that revoking the key drops it.
    /// </summary>
    /// <param name="grant">What <see cref="Find" /> returned.</param>
    /// <param name="drop">Closes the connection.</param>
    /// <returns>What ends the watch when the connection ends, or <see langword="null" /> when the key no longer works.</returns>
    IDisposable? Admit(GuestGrant grant, Action drop);
}

/// <inheritdoc />
internal sealed class GuestKeys(TimeProvider time) : IGuestKeys
{
    private readonly object gate = new();

    private readonly SemaphoreSlim writing = new(1, 1);

    private readonly List<StoredGuestKey> keys = [];

    private readonly Dictionary<Guid, List<Action>> live = [];

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly int maxLabel = 80;

    private readonly int maxEmail = 200;

    private readonly Regex address = new(@"^[^\s<>@]+@[^\s<>@]+$");

    private string path = string.Empty;

    /// <inheritdoc />
    public async Task Open(string dataFolder, CancellationToken cancellation)
    {
        path = Path.Combine(dataFolder, "guestkeys.json");

        if (!File.Exists(path))
        {
            return;
        }

        List<StoredGuestKey>? read;

        try
        {
            read = JsonSerializer.Deserialize<List<StoredGuestKey>>(await File.ReadAllTextAsync(path, cancellation), options);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The file '{path}' is not valid JSON: {exception.Message}", exception);
        }

        lock (gate)
        {
            keys.Clear();
            keys.AddRange(read ?? []);
        }
    }

    /// <inheritdoc />
    public async Task<(GuestKeyInfo Info, string Secret)> Create(Guid workspaceId, string label, string email, DateTimeOffset? expiresAt, CancellationToken cancellation, GuestLevel level = GuestLevel.Developer, Guid? createdBy = null)
    {
        (string trimmed, string mail) = Checked(label, email);

        if (expiresAt is { } end && end <= time.GetUtcNow())
        {
            throw new RequestException("The expiry must be in the future.");
        }

        Guid id = Guid.NewGuid();
        string secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        StoredGuestKey stored = new() { Id = id, WorkspaceId = workspaceId, Label = trimmed, Email = mail, CreatedAt = time.GetUtcNow(), ExpiresAt = expiresAt, Hash = Hash(secret), Level = level, CreatedBy = createdBy };

        lock (gate)
        {
            keys.Add(stored);
        }

        await Save(cancellation);
        return (Describe(stored), $"ar1.{id:N}.{secret}");
    }

    /// <inheritdoc />
    public IReadOnlyList<GuestKeyInfo> List(Guid workspaceId)
    {
        lock (gate)
        {
            return [.. keys.Where(key => key.WorkspaceId == workspaceId).OrderByDescending(key => key.CreatedAt).Select(Describe)];
        }
    }

    /// <inheritdoc />
    public async Task<bool> Revoke(Guid workspaceId, Guid keyId, CancellationToken cancellation, bool withCreated = false)
    {
        List<Action> drops;

        lock (gate)
        {
            if (keys.FirstOrDefault(key => key.Id == keyId && key.WorkspaceId == workspaceId) is not { } found)
            {
                return false;
            }

            found.IsRevoked = true;
            drops = Take(keyId);

            // A key made by a key made by this one goes too, however long the chain.
            Queue<Guid> makers = new(withCreated ? [keyId] : []);

            while (makers.TryDequeue(out Guid maker))
            {
                foreach (StoredGuestKey made in keys.Where(key => key.CreatedBy == maker && key.WorkspaceId == workspaceId))
                {
                    made.IsRevoked = true;
                    drops.AddRange(Take(made.Id));
                    makers.Enqueue(made.Id);
                }
            }
        }

        Drop(drops);
        await Save(cancellation);
        return true;
    }

    /// <inheritdoc />
    public async Task Forget(Guid workspaceId, CancellationToken cancellation)
    {
        List<Action> drops = [];

        lock (gate)
        {
            foreach (StoredGuestKey key in keys.Where(key => key.WorkspaceId == workspaceId))
            {
                key.IsRevoked = true;
                drops.AddRange(Take(key.Id));
            }
        }

        Drop(drops);
        await Save(cancellation);
    }

    /// <inheritdoc />
    public async Task<bool> SetMerge(Guid workspaceId, Guid keyId, bool canMerge, CancellationToken cancellation)
    {
        lock (gate)
        {
            if (keys.FirstOrDefault(key => key.Id == keyId && key.WorkspaceId == workspaceId) is not { } found)
            {
                return false;
            }

            if (LevelOf(found) is GuestLevel.Reporter or GuestLevel.Admin)
            {
                throw new RequestException($"This key is {(LevelOf(found) == GuestLevel.Admin ? "an Admin" : "a Reporter")}. Change its level in the tracker.");
            }

            found.Level = canMerge ? GuestLevel.Publisher : GuestLevel.Developer;
        }

        await Save(cancellation);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> SetLevel(Guid workspaceId, Guid keyId, GuestLevel level, CancellationToken cancellation) => await Change(workspaceId, keyId, key => key.Level = level, cancellation);

    /// <inheritdoc />
    public async Task<bool> SetInvite(Guid workspaceId, Guid keyId, bool canInvite, CancellationToken cancellation) => await Change(workspaceId, keyId, key => key.CanInvite = canInvite, cancellation);

    /// <inheritdoc />
    public async Task<bool> Update(Guid workspaceId, Guid keyId, string label, string email, CancellationToken cancellation)
    {
        (string trimmed, string mail) = Checked(label, email);

        lock (gate)
        {
            if (keys.FirstOrDefault(key => key.Id == keyId && key.WorkspaceId == workspaceId) is not { } found)
            {
                return false;
            }

            found.Label = trimmed;
            found.Email = mail;
        }

        await Save(cancellation);
        return true;
    }

    /// <inheritdoc />
    public bool IsShared(Guid workspaceId)
    {
        lock (gate)
        {
            return keys.Any(key => key.WorkspaceId == workspaceId && !key.IsRevoked);
        }
    }

    /// <inheritdoc />
    public GitPerson? Person(Guid keyId)
    {
        lock (gate)
        {
            return keys.FirstOrDefault(key => key.Id == keyId) is { } found ? new GitPerson(found.Label, Address(found.Id, found.Email)) : null;
        }
    }

    /// <inheritdoc />
    public bool CanMerge(Guid keyId)
    {
        lock (gate)
        {
            return keys.FirstOrDefault(key => key.Id == keyId) is { IsRevoked: false } found && LevelOf(found) >= GuestLevel.Publisher;
        }
    }

    /// <inheritdoc />
    public GuestLevel Level(Guid keyId)
    {
        lock (gate)
        {
            return keys.FirstOrDefault(key => key.Id == keyId) is { IsRevoked: false } found ? LevelOf(found) : GuestLevel.Reporter;
        }
    }

    /// <inheritdoc />
    public GuestKeyInfo? Get(Guid keyId)
    {
        lock (gate)
        {
            return keys.FirstOrDefault(key => key.Id == keyId) is { } found && IsUsable(found) ? Describe(found) : null;
        }
    }

    /// <inheritdoc />
    public GuestGrant? Find(string secret)
    {
        string[] parts = secret.Split('.');

        if (parts.Length != 3 || parts[0] != "ar1" || !Guid.TryParseExact(parts[1], "N", out Guid id))
        {
            return null;
        }

        lock (gate)
        {
            if (keys.FirstOrDefault(key => key.Id == id) is not { } found || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(parts[2])), Encoding.UTF8.GetBytes(found.Hash)) || !IsUsable(found))
            {
                return null;
            }

            return new GuestGrant(found.Id, found.WorkspaceId, found.Label, Address(found.Id, found.Email));
        }
    }

    /// <inheritdoc />
    public IDisposable? Admit(GuestGrant grant, Action drop)
    {
        lock (gate)
        {
            if (keys.FirstOrDefault(key => key.Id == grant.KeyId) is not { } found || !IsUsable(found))
            {
                return null;
            }

            found.Uses++;
            found.LastUsedAt = time.GetUtcNow();

            if (!live.TryGetValue(found.Id, out List<Action>? connections))
            {
                live[found.Id] = connections = [];
            }

            connections.Add(drop);
        }

        _ = Save(CancellationToken.None);
        return new Watch(() =>
        {
            lock (gate)
            {
                if (live.TryGetValue(grant.KeyId, out List<Action>? connections))
                {
                    connections.Remove(drop);
                }
            }
        });
    }

    // A key made before keys had an email still tells its holder apart from others.
    private (string Name, string Email) Checked(string label, string email)
    {
        string trimmed = label.Trim();

        if (trimmed.Length == 0 || trimmed.Length > maxLabel || trimmed.IndexOfAny(['<', '>', '\n', '\r']) >= 0)
        {
            throw new RequestException($"The name must be 1 to {maxLabel} characters without angle brackets.");
        }

        string mail = email.Trim();

        if (mail.Length > maxEmail || !address.IsMatch(mail))
        {
            throw new RequestException("Enter an email address for the key.");
        }

        return (trimmed, mail);
    }

    private string Address(Guid id, string email) => email.Length > 0 ? email : $"{id:N}@guest.auto-remote";

    private string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private bool IsUsable(StoredGuestKey key) => !key.IsRevoked && (key.ExpiresAt is not { } end || end > time.GetUtcNow());

    private List<Action> Take(Guid keyId)
    {
        if (!live.Remove(keyId, out List<Action>? connections))
        {
            return [];
        }

        return connections;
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

    private GuestKeyInfo Describe(StoredGuestKey key) => new()
    {
        Id = key.Id,
        WorkspaceId = key.WorkspaceId,
        Label = key.Label,
        Email = Address(key.Id, key.Email),
        CreatedAt = key.CreatedAt,
        ExpiresAt = key.ExpiresAt,
        Uses = key.Uses,
        LastUsedAt = key.LastUsedAt,
        IsRevoked = key.IsRevoked,
        Connections = live.TryGetValue(key.Id, out List<Action>? connections) ? connections.Count : 0,
        CanMerge = LevelOf(key) >= GuestLevel.Publisher,
        Level = LevelOf(key),
        CanInvite = key.CanInvite,
        CreatedBy = key.CreatedBy
    };

    // A key stored before keys had levels has the one its merge access stands for.
    private GuestLevel LevelOf(StoredGuestKey key) => key.Level ?? (key.CanMerge ? GuestLevel.Publisher : GuestLevel.Developer);

    private async Task<bool> Change(Guid workspaceId, Guid keyId, Action<StoredGuestKey> change, CancellationToken cancellation)
    {
        List<Action> drops;

        lock (gate)
        {
            if (keys.FirstOrDefault(key => key.Id == keyId && key.WorkspaceId == workspaceId) is not { } found)
            {
                return false;
            }

            change(found);
            drops = Take(keyId);
        }

        Drop(drops);
        await Save(cancellation);
        return true;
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
                text = JsonSerializer.Serialize(keys, options);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, text, cancellation);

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

    private sealed class StoredGuestKey
    {
        public Guid Id { get; init; }

        public Guid WorkspaceId { get; init; }

        public string Label { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public DateTimeOffset CreatedAt { get; init; }

        public DateTimeOffset? ExpiresAt { get; init; }

        public int Uses { get; set; }

        public DateTimeOffset? LastUsedAt { get; set; }

        public bool IsRevoked { get; set; }

        public bool CanMerge { get; init; }

        public GuestLevel? Level { get; set; }

        public bool CanInvite { get; set; }

        public Guid? CreatedBy { get; init; }

        public string Hash { get; init; } = string.Empty;
    }
}
