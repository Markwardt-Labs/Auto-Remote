namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Authenticates a newly connected client by its access key or a guest key.
/// </summary>
internal interface IHandshake
{
    /// <summary>
    /// Reads the client's <see cref="HandshakeRequest" /> line and replies with a <see cref="HandshakeResponse" />.
    /// </summary>
    /// <param name="stream">The connection to the client.</param>
    /// <param name="accessKey">The key the client must supply.</param>
    /// <param name="cancellation">Cancels the handshake.</param>
    /// <param name="granted">Called with what the key opens when a guest key was accepted, before the client is answered.</param>
    /// <param name="from">Where the client connects from, which limits the wrong keys it may present, or <see langword="null" /> for no limit.</param>
    /// <returns>How the handshake ended; the client is answered in every case except <see cref="HandshakeOutcome.TimedOut" /> and <see cref="HandshakeOutcome.Throttled" />.</returns>
    Task<HandshakeOutcome> Perform(Stream stream, string accessKey, CancellationToken cancellation, Action<GuestGrant>? granted = null, IPAddress? from = null);
}

/// <inheritdoc />
internal sealed class Handshake(IAppInfo info, IGuestKeys? guests = null, IWorkspaceManager? workspaces = null, IKeyThrottle? throttle = null) : IHandshake
{
    private readonly int maxLength = 1024;

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public async Task<HandshakeOutcome> Perform(Stream stream, string accessKey, CancellationToken cancellation, Action<GuestGrant>? granted = null, IPAddress? from = null)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);

        HandshakeOutcome outcome;
        GuestGrant? grant = null;
        GuestIdentity? identity = null;

        try
        {
            if (Parse(await ReadLine(stream, limit.Token)) is not { } supplied)
            {
                outcome = HandshakeOutcome.Invalid;
            }
            else if (supplied.Peer == true)
            {
                outcome = HandshakeOutcome.Peer;
            }
            else if (supplied.GuestKey is { } token)
            {
                bool? known = Try(from, () => (grant = guests?.Find(token)) is not null);
                string? name = null;

                if (grant is not null && workspaces is not null)
                {
                    try
                    {
                        name = (await workspaces.Get(grant.WorkspaceId, limit.Token)).Name;
                    }
                    catch (RequestException)
                    {
                    }
                }

                identity = grant is not null && name is not null ? new GuestIdentity { WorkspaceId = grant.WorkspaceId, WorkspaceName = name, Label = grant.Label } : null;
                outcome = known is null ? HandshakeOutcome.Throttled : identity is null ? HandshakeOutcome.WrongKey : HandshakeOutcome.Guest;
            }
            else
            {
                outcome = Try(from, () => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied.AccessKey), Encoding.UTF8.GetBytes(accessKey))) switch
                {
                    true => HandshakeOutcome.Accepted,
                    false => HandshakeOutcome.WrongKey,
                    null => HandshakeOutcome.Throttled
                };
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return HandshakeOutcome.TimedOut;
        }

        if (outcome == HandshakeOutcome.Throttled)
        {
            return outcome;
        }

        if (outcome == HandshakeOutcome.Guest)
        {
            granted?.Invoke(grant!);
        }

        await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new HandshakeResponse { Accepted = outcome is HandshakeOutcome.Accepted or HandshakeOutcome.Peer or HandshakeOutcome.Guest, Version = outcome is HandshakeOutcome.Accepted or HandshakeOutcome.Guest ? info.Version : null, Guest = identity }, options) + "\n"), cancellation);
        await stream.FlushAsync(cancellation);
        return outcome;
    }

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
}
