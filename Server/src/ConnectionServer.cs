namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Accepts secure WebSocket connections and admits only those that supply the access key.
/// </summary>
internal interface IConnectionServer
{
    /// <summary>
    /// Raised with the bound port once the server is listening.
    /// </summary>
    event Action<int>? Listening;

    /// <summary>
    /// Raised with the SHA-256 fingerprint of the certificate the server presents, before it starts listening.
    /// </summary>
    event Action<string>? Certified;

    /// <summary>
    /// Listens on the configured port until cancelled.
    /// </summary>
    /// <param name="config">The server settings.</param>
    /// <param name="cancellation">Stops the server.</param>
    /// <exception cref="SocketException">The port could not be bound.</exception>
    Task Run(ServerConfig config, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class ConnectionServer(IHandshake handshake, IMessageChannel.IFactory channels, IWebSocketUpgrade upgrade, ICertificateProvider certificates, IRequestHandler handler, IEventHub events, ILog log, ILocalListener? local = null, IPeerListener? peers = null, IGuestKeys? guests = null, IGuestPermissions? permissions = null, IChangeBoard? board = null) : IConnectionServer
{
    private readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public event Action<int>? Listening;

    /// <inheritdoc />
    public event Action<string>? Certified;

    /// <inheritdoc />
    public async Task Run(ServerConfig config, CancellationToken cancellation)
    {
        X509Certificate2Collection chain = await certificates.Load(config, cancellation);
        using X509Certificate2 certificate = chain[0];
        SslStreamCertificateContext? context = chain.Count > 1 ? SslStreamCertificateContext.Create(certificate, [.. chain.Skip(1)]) : null;
        string fingerprint = Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
        Certified?.Invoke(fingerprint);
        TcpListener listener = new(IPAddress.Any, config.Port);
        using CancellationTokenSource closing = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task channel = Task.CompletedTask;

        try
        {
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            channel = local?.Run(config, port, fingerprint, closing.Token) ?? channel;
            Listening?.Invoke(port);
            SslServerAuthenticationOptions secured = context is null ? new() { ServerCertificate = certificate } : new() { ServerCertificateContext = context };
            await Accept(listener, config.Key, secured, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            listener.Stop();
            await closing.CancelAsync();
            await channel;
        }
    }

    private async Task Accept(TcpListener listener, string accessKey, SslServerAuthenticationOptions secured, CancellationToken cancellation)
    {
        while (true)
        {
            TcpClient client = await listener.AcceptTcpClientAsync(cancellation);
            _ = Serve(client, accessKey, secured, cancellation);
        }
    }

    private async Task Serve(TcpClient client, string accessKey, SslServerAuthenticationOptions secured, CancellationToken cancellation)
    {
        string remote = $"{client.Client.RemoteEndPoint}";
        IPAddress? address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
        log.Write($"Connection from {remote}");

        using (client)
        {
            try
            {
                using SslStream secure = new(client.GetStream(), false);
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    limit.CancelAfter(timeout);
                    await secure.AuthenticateAsServerAsync(secured, limit.Token);
                }

                log.Write($"TLS established with {remote} ({secure.SslProtocol})");

                string? answered = null;

                if (await upgrade.Accept(secure, description => answered = description, cancellation) is not { } stream)
                {
                    log.Write(answered is null ? $"Refused {remote}: it sent no WebSocket upgrade in time or something other than one" : $"Answered {remote}: {answered}");
                    return;
                }

                GuestGrant? grant = null;
                HandshakeOutcome outcome = await handshake.Perform(stream, accessKey, cancellation, found => grant = found, address);
                log.Write(outcome switch
                {
                    HandshakeOutcome.Accepted => $"Accepted {remote}",
                    HandshakeOutcome.Guest => $"Accepted guest {remote}",
                    HandshakeOutcome.Public => $"Accepted {remote} through public access",
                    HandshakeOutcome.NotPublic => $"Refused {remote}: public access not given",
                    HandshakeOutcome.Peer => $"Swarm connection from {remote}",
                    HandshakeOutcome.WrongKey => $"Refused {remote}: wrong key",
                    HandshakeOutcome.Throttled => $"Refused {remote}: too many wrong keys from its address, connection closed without a reply",
                    HandshakeOutcome.TimedOut => $"Refused {remote}: no handshake line within {timeout.TotalSeconds:0} seconds, connection closed without a reply",
                    _ => $"Refused {remote}: the connection closed or sent something that is not a handshake line"
                });

                if (outcome == HandshakeOutcome.Peer && peers is not null)
                {
                    await peers.Serve(channels.Create(stream), length =>
                    {
                        if (stream is WebSocketLineStream lines)
                        {
                            lines.MaxMessageLength = length;
                        }
                    }, remote, cancellation);
                }

                IDisposable? admission = null;

                if (outcome == HandshakeOutcome.Guest)
                {
                    admission = grant is null ? null : guests?.Admit(grant, client.Close);

                    if (admission is null)
                    {
                        log.Write($"Dropped guest {remote}: the key cannot take another connection");
                        return;
                    }

                    handler.Admit(client, grant!);
                }

                if (outcome == HandshakeOutcome.Public)
                {
                    admission = grant is null ? null : board?.Admit(grant.WorkspaceId, address, client.Close);

                    if (admission is null)
                    {
                        log.Write($"Dropped {remote}: the tracker takes no more public connections");
                        return;
                    }

                    handler.Admit(client, grant!);
                }

                using IDisposable? watching = admission;

                if (outcome is HandshakeOutcome.Accepted or HandshakeOutcome.Guest or HandshakeOutcome.Public)
                {
                    DateTime connected = DateTime.UtcNow;
                    IMessageChannel channel = channels.Create(stream);
                    SemaphoreSlim writing = new(1, 1);
                    Channel<RemoteEvent> queue = Channel.CreateUnbounded<RemoteEvent>();
                    IGuestPermissions allowed = permissions ?? new GuestPermissions();
                    // A key whose level changes is dropped, so what it had on connecting holds for the connection.
                    GuestLevel level = grant is null ? GuestLevel.Admin : grant.Visitor is not null ? GuestLevel.Reporter : guests?.Level(grant.KeyId) ?? GuestLevel.Developer;
                    using IDisposable subscription = events.Subscribe(remoteEvent =>
                    {
                        if (grant is null || allowed.Sees(remoteEvent, grant.WorkspaceId, level))
                        {
                            queue.Writer.TryWrite(remoteEvent);
                        }
                    });
                    Task pushing = Push(channel, writing, queue.Reader, cancellation);

                    try
                    {
                        while (await channel.Receive<RemoteRequest>(cancellation) is { } request)
                        {
                            _ = Respond(channel, writing, client, request, cancellation);
                        }
                    }
                    finally
                    {
                        handler.Disconnect(client);
                        queue.Writer.Complete();
                        await pushing;
                        log.Write($"Disconnected {remote} after {(DateTime.UtcNow - connected).TotalSeconds:0} seconds");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or InvalidDataException or AuthenticationException)
            {
                log.Write($"Connection {remote} ended: {exception.GetType().Name}: {exception.Message}");
            }
        }
    }

    private async Task Push(IMessageChannel channel, SemaphoreSlim writing, ChannelReader<RemoteEvent> events, CancellationToken cancellation)
    {
        try
        {
            await foreach (RemoteEvent remoteEvent in events.ReadAllAsync(cancellation))
            {
                await Write(channel, writing, new RemoteResponse { Id = 0, Event = remoteEvent }, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task Respond(IMessageChannel channel, SemaphoreSlim writing, object owner, RemoteRequest request, CancellationToken cancellation)
    {
        RemoteResponse response;

        try
        {
            response = await handler.Handle(request, owner, cancellation);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            log.Write($"Request {request.Command} failed: {exception}");
            response = new RemoteResponse { Id = request.Id, Error = "The server failed to handle the request." };
        }

        await Write(channel, writing, response, cancellation);
    }

    private async Task Write(IMessageChannel channel, SemaphoreSlim writing, RemoteResponse response, CancellationToken cancellation)
    {
        try
        {
            await writing.WaitAsync(cancellation);

            try
            {
                await channel.Send(response, cancellation);
            }
            finally
            {
                writing.Release();
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }
}
