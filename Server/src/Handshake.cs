namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Authenticates a newly connected client by the access key.
/// </summary>
internal interface IHandshake
{
    /// <summary>
    /// Reads the client's <see cref="HandshakeRequest" /> line and replies with a <see cref="HandshakeResponse" />.
    /// </summary>
    /// <param name="stream">The connection to the client.</param>
    /// <param name="accessKey">The key the client must supply.</param>
    /// <param name="cancellation">Cancels the handshake.</param>
    /// <param name="from">Where the client connects from, which limits the wrong keys it may present, or <see langword="null" /> for no limit.</param>
    /// <returns>How the handshake ended; the client is answered in every case except <see cref="HandshakeOutcome.TimedOut" /> and <see cref="HandshakeOutcome.Throttled" />.</returns>
    Task<HandshakeOutcome> Perform(Stream stream, string accessKey, CancellationToken cancellation, IPAddress? from = null);
}

/// <inheritdoc />
internal sealed class Handshake(IAppInfo info, IKeyThrottle? throttle = null) : IHandshake
{
    private readonly int maxLength = 4096;

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public async Task<HandshakeOutcome> Perform(Stream stream, string accessKey, CancellationToken cancellation, IPAddress? from = null)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);
        HandshakeOutcome outcome;

        try
        {
            outcome = Parse(await ReadLine(stream, limit.Token)) is not { } supplied
                ? HandshakeOutcome.Invalid
                : Try(from, () => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied.AccessKey), Encoding.UTF8.GetBytes(accessKey))) switch
                {
                    true => HandshakeOutcome.Accepted,
                    false => HandshakeOutcome.WrongKey,
                    null => HandshakeOutcome.Throttled
                };
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return HandshakeOutcome.TimedOut;
        }

        if (outcome == HandshakeOutcome.Throttled)
        {
            return outcome;
        }

        bool accepted = outcome == HandshakeOutcome.Accepted;
        HandshakeResponse response = new() { Accepted = accepted, Version = accepted ? info.Version : null };
        await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response, options) + "\n"), cancellation);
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
