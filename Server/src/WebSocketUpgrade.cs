namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Completes the WebSocket handshake for clients and exposes the connection as lines.
/// </summary>
internal interface IWebSocketUpgrade
{
    /// <summary>
    /// Reads the client's HTTP request and completes the WebSocket handshake, or answers a plain request with the web client.
    /// </summary>
    /// <param name="stream">The secured connection to the client.</param>
    /// <param name="answered">Told what a plain request was answered with.</param>
    /// <param name="cancellation">Cancels the negotiation.</param>
    /// <returns>The stream the access key handshake continues on, or <see langword="null" /> if the client sent nothing in time or something other than an upgrade request.</returns>
    Task<Stream?> Accept(Stream stream, Action<string> answered, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class WebSocketUpgrade(IWebPage page) : IWebSocketUpgrade
{
    private readonly int maxRequestLength = 32768;

    private readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    private readonly TimeSpan sending = TimeSpan.FromSeconds(60);

    private readonly string magic = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    /// <inheritdoc />
    public async Task<Stream?> Accept(Stream stream, Action<string> answered, CancellationToken cancellation)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);

        try
        {
            if (await ReadRequest(stream, limit.Token) is not { } text)
            {
                return null;
            }

            HttpRequestHead? request = Parse(text);

            if (request is null || Key(request) is not { } key)
            {
                await Answer(stream, request, answered, cancellation);
                return null;
            }

            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + magic)));
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), limit.Token);
            return new WebSocketLineStream(WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(30) }), 4096);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return null;
        }
    }

    // A whole page takes longer than a request over a slow link, so it has a limit of its own.
    private async Task Answer(Stream stream, HttpRequestHead? request, Action<string> answered, CancellationToken cancellation)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(sending);
        (ReadOnlyMemory<byte> response, string description) = page.Respond(request);
        await stream.WriteAsync(response, limit.Token);
        await stream.FlushAsync(limit.Token);

        if (stream is SslStream secure)
        {
            await secure.ShutdownAsync().WaitAsync(limit.Token);
        }

        answered(description);
    }

    private HttpRequestHead? Parse(string request)
    {
        string[] lines = request.Split("\r\n");

        if (lines[0].Split(' ') is not [string method, string target, string version] || !version.StartsWith("HTTP/", StringComparison.Ordinal))
        {
            return null;
        }

        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);

        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');

            if (colon > 0)
            {
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        return new HttpRequestHead { Method = method, Path = target.Split('?')[0], Headers = headers };
    }

    private string? Key(HttpRequestHead request)
    {
        bool upgrade = request.Method == "GET" && request.Headers.TryGetValue("Upgrade", out string? protocol) && protocol.Equals("websocket", StringComparison.OrdinalIgnoreCase);
        return upgrade && request.Headers.TryGetValue("Sec-WebSocket-Key", out string? key) && key.Length > 0 ? key : null;
    }

    private async Task<string?> ReadRequest(Stream stream, CancellationToken cancellation)
    {
        List<byte> request = [];
        byte[] buffer = new byte[1];

        while (request.Count < maxRequestLength)
        {
            if (await stream.ReadAsync(buffer, cancellation) == 0)
            {
                return null;
            }

            request.Add(buffer[0]);

            if (request.Count >= 4 && request[^4] == '\r' && request[^3] == '\n' && request[^2] == '\r' && request[^1] == '\n')
            {
                return Encoding.ASCII.GetString([.. request]);
            }
        }

        return null;
    }
}
