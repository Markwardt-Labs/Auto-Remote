namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class TrackerEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private readonly List<TrackerClient> clients = [];

    private readonly ManualResetEventSlim release = new(true);

    private TestServer server = null!;

    private IServerConnection Connection => server.Connection;

    public async Task InitializeAsync()
    {
        server = await TestServer.Start(temp.Path, "server", guestsNeedNoMachine: true);
        server.Ai = Work;
    }

    public async Task DisposeAsync()
    {
        release.Set();

        foreach (TrackerClient client in clients)
        {
            client.Dispose();
        }

        await server.DisposeAsync();
        release.Dispose();
        temp.Dispose();
    }

    private IEnumerable<PromptEvent> Work(FakePromptSession session, FakePrompt prompt)
    {
        string text = prompt.Text.Split("\n\n[Auto Remote]\n")[0];

        if (text.StartsWith("Write a title", StringComparison.Ordinal) || text.StartsWith("This session is making a change", StringComparison.Ordinal))
        {
            return [new PromptMessageEvent { Text = "Greet the user" }];
        }

        if (text.StartsWith("Write a git commit message", StringComparison.Ordinal))
        {
            return [new PromptMessageEvent { Text = "Save the work" }];
        }

        if (text.Contains("hold", StringComparison.Ordinal))
        {
            release.Wait(TimeSpan.FromSeconds(20));
        }

        if (text.Contains("greeting", StringComparison.Ordinal))
        {
            File.WriteAllText(Path.Combine(session.WorkspacePath!, "greeting.txt"), "hello\n");
        }

        return [new PromptMessageEvent { Text = $"Done: {text}" }];
    }

    private async Task<(WorkspaceInfo Workspace, string Folder)> Project()
    {
        string folder = temp.Combine("project");
        Directory.CreateDirectory(folder);

        foreach (string[] arguments in (string[][])[["init", "--quiet", "--initial-branch=main"], ["commit", "--quiet", "--allow-empty", "-m", "first"]])
        {
            GitOutput result = await git.Run(folder, ["-c", "user.name=t", "-c", "user.email=t@t", .. arguments], CancellationToken.None);
            Assert.True(result.ExitCode == 0, result.Error);
        }

        WorkspaceInfo workspace = await Connection.CreateWorkspace(folder, AiService.Local, null, null, CancellationToken.None);
        return (await Connection.SetTracking(workspace.Id, TrackingMode.Managed, CancellationToken.None), folder);
    }

    private async Task<TrackerClient> Join(HandshakeRequest handshake)
    {
        TrackerClient client = await TrackerClient.Connect(server.Port, handshake);
        clients.Add(client);
        return client;
    }

    private Task<TrackerClient> Owner() => Join(new HandshakeRequest { AccessKey = "secret" });

    private Task<TrackerClient> Visitor(WorkspaceInfo workspace, string name = "Sam") => Join(new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Name = name, Visitor = $"{name}-0123456789abcdef" });

    private async Task<(TrackerClient Client, GuestKeyInfo Key)> Holder(TrackerClient owner, Guid workspace, string name, GuestLevel level)
    {
        RemoteResponse made = await owner.Ok(RemoteCommand.CreateGuestKey, workspace, request => request with { Name = name, Email = $"{name}@example.com", Level = level, Force = true });
        Assert.NotNull(made.LinkName);
        GuestKeyInfo key = made.GuestKeys!.Single(entry => entry.Label == name);
        return (await Join(new HandshakeRequest { AccessKey = string.Empty, GuestKey = made.GuestKey }), key);
    }

    private async Task<ChangeDetail> Until(TrackerClient client, Guid workspace, Guid change, Func<ChangeDetail, bool> ready)
    {
        ChangeDetail detail = null!;
        await TestServer.Until(
            async () => ready(detail = (await client.Ok(RemoteCommand.GetChange, workspace, request => request with { ChangeId = change })).Change!),
            () => System.Threading.Tasks.Task.FromResult($"{detail.Summary.Status}, {detail.Error}, {detail.Work.Count} entries"));
        return detail;
    }

    private async Task<ChangeDetail> Write(TrackerClient client, Guid workspace, ChangeDetail change, int index, string text)
    {
        PreparedPrompt prompt = change.Prompts[index];
        await client.Ok(RemoteCommand.EditPreparedPrompt, workspace, request => request with { ChangeId = change.Summary.Id, PromptId = prompt.Id, Revision = prompt.Revision, Splice = new TextSplice { Start = 0, Length = prompt.Text.Length, Text = text } });
        return (await client.Ok(RemoteCommand.GetChange, workspace, request => request with { ChangeId = change.Summary.Id })).Change!;
    }

    [Fact]
    public async Task AChangeReportedByAVisitorIsSentWorkedMarkedCompleteAndMerged()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        TrackerClient owner = await Owner();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Visitor(workspace));
        Assert.True((await owner.Ok(RemoteCommand.SetPublicAccess, workspace.Id, request => request with { Enabled = true })).Board!.IsPublic);
        TrackerClient visitor = await Visitor(workspace);
        Assert.True(visitor.Identity!.IsPublic);
        Assert.Equal(GuestLevel.Reporter, visitor.Identity.Level);

        ChangeDetail reported = (await visitor.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Say hello", Text = "add a greeting" })).Change!;

        Assert.Equal(ChangeStatus.Open, reported.Summary.Status);
        Assert.False(reported.Summary.Reporter.IsVerified);
        Assert.Equal(4, reported.Summary.Reporter.Tag!.Length);
        Assert.True(Assert.Single(reported.Prompts).CanEdit);
        Assert.Empty(reported.Collaborators);
        await visitor.Refused(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = reported.Summary.Id, PromptId = reported.Prompts[0].Id, Revision = 0 }, "Reporter");
        await visitor.Refused(RemoteCommand.ListWorkspaces, workspace.Id, request => request, "Reporter");
        await visitor.Refused(RemoteCommand.GetHistory, workspace.Id, request => request, "Reporter");

        (TrackerClient developer, _) = await Holder(owner, workspace.Id, "Dev", GuestLevel.Developer);
        ChangeDetail seen = (await developer.Ok(RemoteCommand.GetChange, workspace.Id, request => request with { ChangeId = reported.Summary.Id })).Change!;
        ChangeDetail changed = await Write(visitor, workspace.Id, reported, 0, "add a greeting file");
        await developer.Refused(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = seen.Summary.Id, PromptId = seen.Prompts[0].Id, Revision = seen.Prompts[0].Revision }, "changed since");

        await developer.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = changed.Summary.Id, PromptId = changed.Prompts[0].Id, Revision = changed.Prompts[0].Revision });
        ChangeDetail ready = await Until(developer, workspace.Id, reported.Summary.Id, change => change.Summary.Status == ChangeStatus.Ready && change.Work.Count >= 2);

        Assert.Empty(ready.Prompts);
        Assert.NotNull(ready.SessionId);
        TrackerBoard listed = (await developer.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!;
        Assert.Equal((workspace.LinkName, ready.SessionId), (listed.LinkName, Assert.Single(listed.Changes).SessionId));
        Assert.Equal("add a greeting file", ready.Work[0].Text);
        Assert.Equal("Dev", ready.Work[0].Sender);
        Assert.Contains(ready.Work, entry => entry.Role == MessageRole.Assistant && entry.Text == "Done: add a greeting file");
        Assert.Single((await visitor.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes);
        Assert.All(visitor.Events, heard => Assert.True(heard.Kind is RemoteEventKind.TrackerChanged or RemoteEventKind.PreparedPromptEdited));

        await developer.Ok(RemoteCommand.SetChangeComplete, ready.SessionId!.Value, request => request with { Enabled = true });
        await Until(developer, workspace.Id, reported.Summary.Id, change => change.Summary.Status == ChangeStatus.Complete);
        await developer.Ok(RemoteCommand.MergeChange, ready.SessionId.Value, request => request);
        ChangeDetail done = await Until(developer, workspace.Id, reported.Summary.Id, change => change.Summary.Status == ChangeStatus.Done);

        Assert.True(File.Exists(Path.Combine(folder, "greeting.txt")));
        Assert.Null(done.SessionId);
        Assert.Null(done.Summary.SessionId);
        Assert.Equal("add a greeting file", done.Work[0].Text);
        Assert.Contains(done.Work, entry => entry.Role == MessageRole.Assistant);
        await developer.Refused(RemoteCommand.AddPreparedPrompt, workspace.Id, request => request with { ChangeId = reported.Summary.Id }, "merged");
    }

    [Fact]
    public async Task ASecondPromptWaitsItsTurnAndAChangeCanBeDeleted()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        release.Reset();
        ChangeDetail change = (await owner.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Two steps", Text = "hold on" })).Change!;
        change = (await owner.Ok(RemoteCommand.AddPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id })).Change!;
        change = await Write(owner, workspace.Id, change, 1, "then more");

        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, Revision = change.Prompts[0].Revision });
        await Until(owner, workspace.Id, change.Summary.Id, found => found.Summary.Status == ChangeStatus.Working && found.SessionId is not null);
        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[1].Id, Revision = change.Prompts[1].Revision });
        ChangeDetail waiting = await Until(owner, workspace.Id, change.Summary.Id, found => found.Work.Any(entry => entry.IsQueued));
        Assert.Equal("then more", waiting.Work.Single(entry => entry.IsQueued).Text);

        release.Set();
        await Until(owner, workspace.Id, change.Summary.Id, found => found.Summary.Status == ChangeStatus.Ready && found.Work.Any(entry => entry.Text == "Done: then more"));

        await owner.Ok(RemoteCommand.DeleteChange, workspace.Id, request => request with { ChangeId = change.Summary.Id });
        Assert.Empty((await owner.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes);
        Assert.Empty((await Connection.ListWorkspaces(CancellationToken.None)).Sessions);
    }

    [Fact]
    public async Task AChangeStartedInTheFullInterfaceShowsInTheTracker()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();

        WorkspaceInfo started = await Connection.StartChange(workspace.Id, "add a greeting", CancellationToken.None);

        ChangeSummary listed = null!;
        await TestServer.Until(async () => (listed = (await owner.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes.SingleOrDefault()!) is { Status: ChangeStatus.Ready });
        ChangeDetail detail = await Until(owner, workspace.Id, listed.Id, change => change.Work.Count >= 2);
        Assert.Equal(started.Id, detail.SessionId);
        Assert.Equal("Owner", listed.Reporter.Name);
        Assert.True(listed.Reporter.IsVerified);
    }

    [Fact]
    public async Task ReportersCommentUntilLockedAndAKeyHolderCanBeLetEditPrompts()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        await owner.Ok(RemoteCommand.SetPublicAccess, workspace.Id, request => request with { Enabled = true });
        TrackerClient visitor = await Visitor(workspace);
        (TrackerClient reporter, GuestKeyInfo key) = await Holder(owner, workspace.Id, "Rae", GuestLevel.Reporter);
        ChangeDetail change = (await owner.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Discuss", Text = "plan" })).Change!;
        Func<RemoteRequest, RemoteRequest> about = request => request with { ChangeId = change.Summary.Id };

        await reporter.Ok(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "from a key" });
        await visitor.Ok(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "from the public" });
        ChangeDetail seen = (await owner.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!;

        Assert.Equal([true, false], seen.Comments.Select(comment => comment.Author.IsVerified));
        ChangeCollaborator collaborator = Assert.Single(seen.Collaborators);
        Assert.Equal("Rae", collaborator.Person.Name);
        Assert.False((await reporter.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!.Prompts[0].CanEdit);
        await reporter.Refused(RemoteCommand.EditPreparedPrompt, workspace.Id, request => about(request) with { PromptId = seen.Prompts[0].Id, Revision = 0, Splice = new TextSplice { Start = 0, Length = 0, Text = "x" } }, "may not edit");

        await owner.Ok(RemoteCommand.SetPromptAccess, workspace.Id, request => about(request) with { CollaboratorId = collaborator.Id, Enabled = true });
        change = (await owner.Ok(RemoteCommand.AddPreparedPrompt, workspace.Id, about)).Change!;
        Assert.All((await reporter.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!.Prompts, prompt => Assert.True(prompt.CanEdit));

        await owner.Ok(RemoteCommand.SetPromptAccess, workspace.Id, request => about(request) with { PromptId = change.Prompts[0].Id, CollaboratorId = collaborator.Id, Enabled = false });
        Assert.Equal([false, true], (await reporter.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!.Prompts.Select(prompt => prompt.CanEdit));

        await owner.Ok(RemoteCommand.SetCommentsLocked, workspace.Id, request => about(request) with { Enabled = true });
        await visitor.Refused(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "more" }, "locked");
        await owner.Ok(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "the last word" });
    }

    [Fact]
    public async Task LevelsBoundWhatKeyHoldersMayGiveAndPublicAccessEndsWithManagedTracking()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        (_, GuestKeyInfo key) = await Holder(owner, workspace.Id, "Lead", GuestLevel.Manager);
        RemoteResponse again = await owner.Ok(RemoteCommand.CreateGuestKey, workspace.Id, request => request with { Name = "Boss", Email = "boss@example.com", Level = GuestLevel.Admin, Force = true });
        GuestKeyInfo admin = again.GuestKeys!.Single(entry => entry.Label == "Boss");
        RemoteResponse led = await owner.Ok(RemoteCommand.CreateGuestKey, workspace.Id, request => request with { Name = "Second", Email = "second@example.com", Level = GuestLevel.Manager, Force = true });
        TrackerClient inviter = await Join(new HandshakeRequest { AccessKey = string.Empty, GuestKey = led.GuestKey });
        Assert.Equal(GuestLevel.Manager, inviter.Identity!.Level);

        RemoteResponse invited = await inviter.Ok(RemoteCommand.CreateGuestKey, workspace.Id, request => request with { Name = "Junior", Email = "junior@example.com", Level = GuestLevel.Developer, Force = true });

        GuestKeyInfo junior = Assert.Single(invited.GuestKeys!);
        Assert.Equal("Junior", junior.Label);
        await inviter.Refused(RemoteCommand.CreateGuestKey, workspace.Id, request => request with { Name = "Peer", Email = "peer@example.com", Level = GuestLevel.Manager, Force = true }, "below your own");
        await inviter.Refused(RemoteCommand.SetGuestKeyLevel, workspace.Id, request => request with { KeyId = junior.Id, Level = GuestLevel.Manager }, "below your own");
        await inviter.Refused(RemoteCommand.RevokeGuestKey, workspace.Id, request => request with { KeyId = admin.Id }, "below your own");
        await inviter.Refused(RemoteCommand.RevokeGuestKey, workspace.Id, request => request with { KeyId = key.Id }, "below your own");
        await inviter.Ok(RemoteCommand.SetGuestKeyLevel, workspace.Id, request => request with { KeyId = junior.Id, Level = GuestLevel.Reporter });
        await inviter.Refused(RemoteCommand.SetPublicAccess, workspace.Id, request => request with { Enabled = true }, "may not");

        RemoteResponse hired = await owner.Ok(RemoteCommand.CreateGuestKey, workspace.Id, request => request with { Name = "Dev", Email = "dev@example.com", Level = GuestLevel.Developer, Force = true });
        TrackerClient plain = await Join(new HandshakeRequest { AccessKey = string.Empty, GuestKey = hired.GuestKey });
        await plain.Refused(RemoteCommand.ListGuestKeys, workspace.Id, request => request, "may not");
        await plain.Refused(RemoteCommand.SetGuestKeyLevel, workspace.Id, request => request with { KeyId = junior.Id, Level = GuestLevel.Developer }, "may not");

        TrackerClient boss = await Join(new HandshakeRequest { AccessKey = string.Empty, GuestKey = again.GuestKey });
        await boss.Ok(RemoteCommand.CreateGuestKey, workspace.Id, request => request with { Name = "Hand", Email = "hand@example.com", Level = GuestLevel.Manager, Force = true });
        await boss.Refused(RemoteCommand.CreateGuestKey, workspace.Id, request => request with { Name = "Twin", Email = "twin@example.com", Level = GuestLevel.Admin, Force = true }, "below your own");
        WorkspaceSettings settings = (await boss.Ok(RemoteCommand.GetWorkspaceSettings, workspace.Id, request => request)).Settings!;
        Assert.Null(settings.GlobalCommitEmail);
        RemoteResponse saved = await boss.Ok(RemoteCommand.SetWorkspaceSettings, workspace.Id, request => request with { Settings = settings with { AutoMerge = AutoMergeMode.On, Tracking = TrackingMode.Full, IsSandboxed = !settings.IsSandboxed } });
        Assert.Equal(AutoMergeMode.On, saved.Settings!.AutoMerge);
        Assert.Equal(TrackingMode.Managed, saved.Settings.Tracking);
        Assert.Equal(settings.IsSandboxed, saved.Settings.IsSandboxed);

        await owner.Ok(RemoteCommand.SetPublicAccess, workspace.Id, request => request with { Enabled = true });
        TrackerClient visitor = await Visitor(workspace);
        await Connection.SetTracking(workspace.Id, TrackingMode.Full, CancellationToken.None);
        await visitor.Closed();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Visitor(workspace, "Kim"));
    }

    private sealed class TrackerClient : IDisposable
    {
        private readonly ClientWebSocket socket = new();

        private readonly ConcurrentDictionary<int, TaskCompletionSource<RemoteResponse>> waiting = new();

        private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private IMessageChannel channel = null!;

        private int next;

        public GuestIdentity? Identity { get; private set; }

        public ConcurrentQueue<RemoteEvent> Events { get; } = new();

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
                throw new InvalidOperationException(reply?.Reason ?? "Refused.");
            }

            client.Identity = reply.Guest;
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
}
