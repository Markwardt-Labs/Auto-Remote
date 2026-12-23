namespace Markwardt.AutoRemote.Tests;

/// <summary>
/// A client of the web page's kind, which signs in with whatever the handshake holds and sends requests as they are.
/// </summary>
internal sealed class TrackerClient : IDisposable
{
    private readonly ClientWebSocket socket = new();

    private readonly ConcurrentDictionary<int, TaskCompletionSource<RemoteResponse>> waiting = new();

    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private IMessageChannel channel = null!;

    private int next;

    public GuestIdentity? Identity { get; private set; }

    public string? Token { get; private set; }

    public ConcurrentQueue<RemoteEvent> Events { get; } = new();

    // Makes an account through an invite link and raises it, which drops it so that it signs in again.
    public static async Task<(TrackerClient Client, MemberInfo Member)> Member(int port, TrackerClient owner, WorkspaceInfo workspace, string name, string email, GuestLevel level)
    {
        RemoteResponse made = await owner.Ok(RemoteCommand.CreateInvite, workspace.Id, request => request with { Invite = new InviteSettings { Uses = 1 } });
        TrackerClient client = await Connect(port, new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Name = name, Email = email, Password = "password1", Invite = made.Accounts!.Invites[0].Token });
        MemberInfo member = (await owner.Ok(RemoteCommand.ListMembers, workspace.Id, request => request)).Accounts!.Members.Single(entry => entry.Name == name);

        if (level != GuestLevel.Reporter)
        {
            await owner.Ok(RemoteCommand.SetMemberLevel, workspace.Id, request => request with { MemberId = member.Id, Level = level, Force = true });
            await client.Closed();
            string token = client.Token!;
            client.Dispose();
            client = await Connect(port, new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Token = token });
        }

        return (client, member with { Level = level });
    }

    public static async Task<TrackerClient> Connect(int port, HandshakeRequest handshake)
    {
        TrackerClient client = new();
        client.socket.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        await client.socket.ConnectAsync(new Uri($"wss://127.0.0.1:{port}"), CancellationToken.None);
        client.channel = new IMessageChannel.Factory().Create(new WebSocketLineStream(client.socket));
        await client.channel.Send(handshake, CancellationToken.None);
        HandshakeResponse? reply = await client.channel.Receive<HandshakeResponse>(CancellationToken.None);

        if (reply is not { Accepted: true })
        {
            client.Dispose();
            InvalidOperationException refused = new(reply?.Reason ?? "Refused.");
            refused.Data["token"] = reply?.Token;
            throw refused;
        }

        client.Identity = reply.Guest;
        client.Token = reply.Token ?? handshake.Token;
        _ = client.Read();
        return client;
    }

    public async Task<RemoteResponse> Ask(RemoteCommand command, Guid workspace, Func<RemoteRequest, RemoteRequest> fill)
    {
        int id = Interlocked.Increment(ref next);
        TaskCompletionSource<RemoteResponse> answer = waiting[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await channel.Send(fill(new RemoteRequest { Id = id, Command = command, WorkspaceId = workspace }), CancellationToken.None);
        return await answer.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    public async Task<RemoteResponse> Ok(RemoteCommand command, Guid workspace, Func<RemoteRequest, RemoteRequest> fill)
    {
        RemoteResponse response = await Ask(command, workspace, fill);
        Assert.True(response.Error is null, $"{command}: {response.Error}");
        return response;
    }

    public async Task Refused(RemoteCommand command, Guid workspace, Func<RemoteRequest, RemoteRequest> fill, string reason)
        => Assert.Contains(reason, (await Ask(command, workspace, fill)).Error ?? $"{command} was allowed.");

    public Task Closed() => ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

    public void Dispose() => socket.Dispose();

    private async Task Read()
    {
        try
        {
            while (await channel.Receive<RemoteResponse>(CancellationToken.None) is { } response)
            {
                if (response.Event is { } heard)
                {
                    Events.Enqueue(heard);
                }
                else if (waiting.TryRemove(response.Id, out TaskCompletionSource<RemoteResponse>? answer))
                {
                    answer.SetResult(response);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or WebSocketException or ObjectDisposedException or InvalidOperationException)
        {
        }
        finally
        {
            ended.TrySetResult();
        }
    }
}
