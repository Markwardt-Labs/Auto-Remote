namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Authenticates a newly connected client by its access key, a guest key or an account, or takes it without one.
/// </summary>
internal interface IHandshake
{
    /// <summary>
    /// Reads the client's <see cref="HandshakeRequest" /> line and replies with a <see cref="HandshakeResponse" />.
    /// </summary>
    /// <param name="stream">The connection to the client.</param>
    /// <param name="accessKey">The key the client must supply.</param>
    /// <param name="cancellation">Cancels the handshake.</param>
    /// <param name="granted">Called with what the connection opens when it is not the owner's, before the client is answered.</param>
    /// <param name="from">Where the client connects from, which limits the wrong keys it may present, or <see langword="null" /> for no limit.</param>
    /// <returns>How the handshake ended; the client is answered in every case except <see cref="HandshakeOutcome.TimedOut" /> and <see cref="HandshakeOutcome.Throttled" />.</returns>
    Task<HandshakeOutcome> Perform(Stream stream, string accessKey, CancellationToken cancellation, Action<GuestGrant>? granted = null, IPAddress? from = null);
}

/// <inheritdoc />
internal sealed class Handshake(IAppInfo info, IGuestKeys? guests = null, IWorkspaceManager? workspaces = null, IKeyThrottle? throttle = null, IChangeBoard? board = null, IAccounts? accounts = null) : IHandshake
{
    private readonly int maxLength = 4096;

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public async Task<HandshakeOutcome> Perform(Stream stream, string accessKey, CancellationToken cancellation, Action<GuestGrant>? granted = null, IPAddress? from = null)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);
        Answer answer;

        try
        {
            if (Parse(await ReadLine(stream, limit.Token)) is not { } supplied)
            {
                answer = new(HandshakeOutcome.Invalid);
            }
            else if (supplied.GuestKey is null && supplied.AccessKey.Length == 0 && supplied.Link is { } link)
            {
                answer = await OpenLink(supplied, link, from, limit.Token);
            }
            else if (supplied.GuestKey is { } token)
            {
                answer = await OpenWithKey(supplied, token, from, limit.Token);
            }
            else
            {
                answer = new(Try(from, () => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied.AccessKey), Encoding.UTF8.GetBytes(accessKey))) switch
                {
                    true => HandshakeOutcome.Accepted,
                    false => HandshakeOutcome.WrongKey,
                    null => HandshakeOutcome.Throttled
                });
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return HandshakeOutcome.TimedOut;
        }

        if (answer.Outcome == HandshakeOutcome.Throttled)
        {
            return answer.Outcome;
        }

        if (answer.Grant is not null)
        {
            granted?.Invoke(answer.Grant);
        }

        bool accepted = answer.Outcome is HandshakeOutcome.Accepted or HandshakeOutcome.Guest or HandshakeOutcome.Member or HandshakeOutcome.Anonymous;
        HandshakeResponse response = new() { Accepted = accepted, Version = accepted ? info.Version : null, Guest = answer.Identity, Reason = answer.Reason, Token = answer.Token, IsPending = answer.IsPending ? true : null, Entry = answer.Entry };
        await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response, options) + "\n"), cancellation);
        await stream.FlushAsync(cancellation);
        return answer.Outcome;
    }

    private async Task<Answer> OpenWithKey(HandshakeRequest supplied, string token, IPAddress? from, CancellationToken cancellation)
    {
        GuestGrant? grant = null;
        bool? known = Try(from, () => (grant = guests?.Find(token)) is not null);

        if (known is null)
        {
            return new(HandshakeOutcome.Throttled);
        }

        if (grant is not null && workspaces is not null)
        {
            try
            {
                WorkspaceInfo opened = await workspaces.Get(grant.WorkspaceId, cancellation);

                // A key for another workspace than the link names is refused as a wrong one is, which tells nothing about either.
                if (supplied.Link is null || supplied.Link == opened.LinkName)
                {
                    if (opened.Tracking == TrackingMode.Managed)
                    {
                        return new(HandshakeOutcome.Refused) { Reason = "This workspace takes accounts now instead of guest keys. Open its link in a browser." };
                    }

                    GuestIdentity identity = new() { WorkspaceId = grant.WorkspaceId, WorkspaceName = opened.Name, Label = grant.Label, Level = GuestLevel.Developer };
                    return new(HandshakeOutcome.Guest) { Grant = grant, Identity = identity };
                }
            }
            catch (RequestException)
            {
            }
        }

        return new(HandshakeOutcome.WrongKey);
    }

    private async Task<Answer> OpenLink(HandshakeRequest supplied, string link, IPAddress? from, CancellationToken cancellation)
    {
        // Only a workspace tracked in managed mode is entered this way; any other name is answered as a closed one is.
        WorkspaceInfo? opened = null;

        if (workspaces is not null && accounts is not null && await workspaces.FindLink(link, cancellation) is { } found && await workspaces.Get(found, cancellation) is { Tracking: TrackingMode.Managed } managed)
        {
            opened = managed;
        }

        AccountSettings settings = opened is null ? new() : accounts!.Settings(opened.Id);

        if (supplied.Name is not null || supplied.Email is not null || supplied.Reset is not null || supplied.Token is not null)
        {
            return await OpenAccount(supplied, opened, settings, from, cancellation);
        }

        if (supplied.Visitor is not null)
        {
            try
            {
                if (opened is null || board is null || settings.Anonymous == AnonymousAccess.Disallowed)
                {
                    throw new RequestException("This workspace needs an account.");
                }

                GuestGrant grant = await board.Welcome(opened.Id, supplied.Visitor, from, cancellation) with { Address = from };
                return new(HandshakeOutcome.Anonymous) { Grant = grant, Identity = Anonymous(opened, grant, false) };
            }
            catch (RequestException exception)
            {
                return new(HandshakeOutcome.Refused) { Reason = exception.Message };
            }
        }

        bool invited = opened is not null && supplied.Invite is { } invite && accounts!.IsInvited(opened.Id, invite);
        return new(HandshakeOutcome.Asked) { Entry = new() { Anonymous = settings.Anonymous, SignUp = invited || settings.SignUp, IsInviteSpent = supplied.Invite is not null && !invited } };
    }

    private async Task<Answer> OpenAccount(HandshakeRequest supplied, WorkspaceInfo? opened, AccountSettings settings, IPAddress? from, CancellationToken cancellation)
    {
        string? token = supplied.Token;
        string? created = null;

        try
        {
            if (token is null)
            {
                // Counted before the password is checked, which is slow, and taken back once it proves right.
                if (from is not null && throttle is not null && !throttle.Reserve(from))
                {
                    return new(HandshakeOutcome.Throttled);
                }

                if (supplied.Reset is { } reset)
                {
                    created = opened is null ? null : await accounts!.Reset(opened.Id, reset, supplied.Password ?? string.Empty, cancellation);

                    if (created is null)
                    {
                        throw new RequestException("This password link no longer works.");
                    }
                }
                else if (supplied.Name is { } name)
                {
                    if (opened is null)
                    {
                        throw new RequestException(supplied.Invite is null ? "An account needs an invite link here." : "This invite link no longer works.");
                    }

                    created = await accounts!.Join(opened.Id, name, supplied.Email ?? string.Empty, supplied.Password ?? string.Empty, supplied.Invite, from, cancellation);
                }
                else
                {
                    created = opened is null ? null : await accounts!.SignIn(opened.Id, supplied.Email ?? string.Empty, supplied.Password ?? string.Empty, cancellation);

                    if (created is null)
                    {
                        throw new RequestException("Wrong email or password.");
                    }
                }

                if (from is not null)
                {
                    throttle?.Forgive(from);
                }

                token = created;
            }

            (Account Account, string Session)? resumed = null;

            if (Try(from, () => (resumed = opened is null ? null : accounts!.Resume(opened.Id, token)) is not null) is null)
            {
                return new(HandshakeOutcome.Throttled);
            }

            if (resumed is not (Account account, string session) || account.IsDeactivated)
            {
                return new(HandshakeOutcome.WrongKey);
            }

            if (!account.IsPending)
            {
                GuestGrant grant = new(account.Id, opened!.Id, account.Name, account.Email) { Session = session };
                GuestIdentity identity = new() { WorkspaceId = opened.Id, WorkspaceName = opened.Name, Label = account.Name, Level = account.Level, AccountId = account.Id, Email = account.Email, IsVerified = account.IsVerified };
                return new(HandshakeOutcome.Member) { Grant = grant, Identity = identity, Token = created };
            }

            // While waiting, someone has what anyone without an account has.
            if (settings.Anonymous != AnonymousAccess.Disallowed && supplied.Visitor is not null && board is not null)
            {
                GuestGrant grant = await board.Welcome(opened!.Id, supplied.Visitor, from, cancellation) with { Address = from, KeyId = account.Id, Session = session };
                return new(HandshakeOutcome.Anonymous) { Grant = grant, Identity = Anonymous(opened, grant, true), Token = created, IsPending = true };
            }

            return new(HandshakeOutcome.Pending) { Token = created, IsPending = true };
        }
        catch (RequestException exception)
        {
            return new(HandshakeOutcome.Refused) { Reason = exception.Message };
        }
    }

    private GuestIdentity Anonymous(WorkspaceInfo opened, GuestGrant grant, bool pending)
        => new() { WorkspaceId = opened.Id, WorkspaceName = opened.Name, Label = grant.Label, Level = GuestLevel.Reporter, IsAnonymous = true, IsPending = pending, CanWrite = grant.CanWrite, Look = board!.Look(grant.Visitor!) };

    private bool? Try(IPAddress? from, Func<bool> matches) => throttle is null || from is null ? matches() : throttle.Try(from, matches);

    private HandshakeRequest? Parse(byte[]? line)
    {
        if (line is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HandshakeRequest>(line, options) is { AccessKey: not null } request ? request : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<byte[]?> ReadLine(Stream stream, CancellationToken cancellation)
    {
        List<byte> line = [];
        byte[] buffer = new byte[1];

        while (line.Count <= maxLength)
        {
            if (await stream.ReadAsync(buffer, cancellation) == 0)
            {
                return null;
            }

            if (buffer[0] == (byte)'\n')
            {
                return [.. line.Where(value => value != (byte)'\r')];
            }

            line.Add(buffer[0]);
        }

        return null;
    }

    private sealed record Answer(HandshakeOutcome Outcome)
    {
        public GuestGrant? Grant { get; init; }

        public GuestIdentity? Identity { get; init; }

        public string? Reason { get; init; }

        public string? Token { get; init; }

        public bool IsPending { get; init; }

        public LinkEntry? Entry { get; init; }
    }
}
