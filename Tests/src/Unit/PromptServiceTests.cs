namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PromptServiceTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IWorkspaceStore> store = new();

    private readonly FakePrompter prompter = new();

    private readonly HostMock host;

    private readonly Mock<IEventHub> hub = new();

    private readonly List<RemoteEvent> events = [];

    private readonly WorkspaceActivity activity;

    private readonly Mock<IWorkspaceSnapshots> snapshots = new();

    private readonly CancellationTokenSource stopping = new();

    private readonly Dictionary<Guid, List<ChatMessage>> chats = [];

    private WorkspaceInfo workspace;

    private PromptService service;

    private RunChoice? lastRun;

    private readonly List<PromptSendOptions> sends = [];

    public PromptServiceTests()
    {
        workspace = new WorkspaceInfo { Id = Guid.NewGuid(), Folder = temp.Path };
        hub.Setup(x => x.Publish(It.IsAny<RemoteEvent>())).Callback<RemoteEvent>(remoteEvent =>
        {
            lock (events)
            {
                events.Add(remoteEvent);
            }
        });
        store.Setup(x => x.LoadMessages(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid id, CancellationToken _) =>
        {
            lock (chats)
            {
                return chats.TryGetValue(id, out List<ChatMessage>? list) ? [.. list] : null;
            }
        });
        store.Setup(x => x.AppendMessage(It.IsAny<Guid>(), It.IsAny<ChatMessage>(), It.IsAny<CancellationToken>())).Returns((Guid id, ChatMessage message, CancellationToken _) =>
        {
            lock (chats)
            {
                chats.TryAdd(id, []);
                chats[id].Add(message);
            }

            return Task.CompletedTask;
        });
        store.Setup(x => x.SaveMessages(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>())).Returns((Guid id, IReadOnlyList<ChatMessage> messages, CancellationToken _) =>
        {
            lock (chats)
            {
                chats[id] = [.. messages];
            }

            return Task.CompletedTask;
        });
        activity = new WorkspaceActivity(hub.Object);
        host = new HostMock(prompter);
        service = new PromptService(workspaces.Object, store.Object, host.Object, hub.Object, activity, snapshots.Object);
        Use(workspace);
        service.Configure(stopping.Token);
    }

    public void Dispose() => temp.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Place_GivesTheAiOfAnIsolatedWorkspaceACopyInsideIt(bool isolated)
    {
        Use(workspace with { IsIsolated = isolated });
        string kept = Path.Combine(temp.Path, "0123abcd-a.txt");
        await File.WriteAllTextAsync(kept, "hello");

        string placed = await service.Place(workspace.Id, kept, CancellationToken.None);

        Assert.Equal(isolated ? Path.Combine(temp.Path, ".auto-remote-attachments", "0123abcd-a.txt") : kept, placed);
        Assert.Equal("hello", await File.ReadAllTextAsync(placed));
    }

    [Fact]
    public async Task Holds_WhatAMessageNamesUntilTheWorkOnItEnds()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(_ => Slow(release.Task, "seen"));

        await service.Prompt(workspace.Id, "look\nAttached file: /data/0123abcd-a.txt", CancellationToken.None);

        Assert.Equal((true, false), (service.Holds(workspace.Id, "0123abcd-a.txt"), service.Holds(workspace.Id, "0123abcd-b.txt")));
        Assert.False(service.Holds(Guid.NewGuid(), "0123abcd-a.txt"));

        release.SetResult();
        await Settled();

        Assert.False(service.Holds(workspace.Id, "0123abcd-a.txt"));
    }

    private PromptFailureEvent Failure(PromptFailureKind kind, string message) => new() { Failure = new PromptFailure { Kind = kind, Message = message } };

    private FakePromptSession Session => prompter.Sessions[^1];

    private void Use(WorkspaceInfo info)
    {
        workspace = info;
        workspaces.Setup(x => x.Get(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => workspace);
        workspaces.Setup(x => x.SetOverrides(workspace.Id, It.IsAny<IReadOnlyList<SavedPrompt>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, IReadOnlyList<SavedPrompt> own, IReadOnlyList<Guid> disabled, int? minutes, CancellationToken _) => workspace = workspace with { SavedPrompts = own, DisabledPrompts = disabled, StatusMinutes = minutes });
        workspaces.Setup(x => x.SetSandbox(workspace.Id, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, bool sandboxed, CancellationToken _) => workspace = workspace with { IsSandboxed = sandboxed });
        workspaces.Setup(x => x.AttachSession(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, session, _) => workspace = workspace with { SessionId = session }).Returns(Task.CompletedTask);
    }

    private PromptService Restart()
    {
        service = new PromptService(workspaces.Object, store.Object, host.Object, hub.Object, activity, snapshots.Object);
        service.Configure(stopping.Token);
        return service;
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private async Task Settled() => await Until(() => !service.IsBusy(workspace.Id) && Events(RemoteEventKind.WorkingChanged).Count(remoteEvent => remoteEvent.Working == true) == Events(RemoteEventKind.WorkingChanged).Count(remoteEvent => remoteEvent.Working == false));

    private List<RemoteEvent> Events(RemoteEventKind kind)
    {
        lock (events)
        {
            return [.. events.Where(remoteEvent => remoteEvent.Kind == kind)];
        }
    }

    private List<string> Messages(MessageRole role) => [.. Events(RemoteEventKind.MessageAdded).Where(remoteEvent => remoteEvent.Message!.Role == role && !remoteEvent.Message.IsWork).Select(remoteEvent => remoteEvent.Message!.Text)];

    // Chat messages are saved behind the work, and reading the history waits for them to be, as it does for a client.
    private async Task<List<ChatMessage>> Saved(PromptService prompting)
    {
        await prompting.History(workspace.Id, null, null, null, CancellationToken.None);

        lock (chats)
        {
            return [.. chats[workspace.Id]];
        }
    }

    [Fact]
    public async Task Attach_StoresTheDecodedFileAndAnswersItsPath()
    {
        byte[] saved = [];
        store.Setup(x => x.SaveAttachment(workspace.Id, "a.txt", It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).Callback<Guid, string, ReadOnlyMemory<byte>, CancellationToken>((_, _, data, _) => saved = data.ToArray()).ReturnsAsync("/srv/a.txt");

        string path = await service.Attach(workspace.Id, "a.txt", Convert.ToBase64String(new byte[] { 1, 2, 3 }), CancellationToken.None);

        Assert.Equal("/srv/a.txt", path);
        Assert.Equal(new byte[] { 1, 2, 3 }, saved);
    }

    [Fact]
    public async Task Prompt_LetsTheAiReadTheWorkspacesAttachmentsAlsoAfterItsSessionWasOpenedAgain()
    {
        string attached = temp.Combine("attachments");
        store.Setup(x => x.AttachmentsFolder(workspace.Id)).Returns(attached);
        prompter.OnCreate = session => session.Reply("ok");
        await service.Prompt(workspace.Id, "nothing attached yet", CancellationToken.None);
        await Settled();
        Assert.Empty(Session.SharedFolders);

        Directory.CreateDirectory(attached);
        await service.Prompt(workspace.Id, "read it", CancellationToken.None);
        await Settled();
        Assert.Equal([attached], Session.SharedFolders);

        await service.Close();
        await service.Prompt(workspace.Id, "read it again", CancellationToken.None);
        await Settled();
        Assert.Equal([attached], Session.SharedFolders);
    }

    [Fact]
    public async Task Attach_LetsAnOpenSessionReadTheFileAtOnce()
    {
        string attached = temp.Combine("attachments");
        store.Setup(x => x.AttachmentsFolder(workspace.Id)).Returns(attached);
        store.Setup(x => x.SaveAttachment(workspace.Id, "a.txt", It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Directory.CreateDirectory(attached).FullName + "/a.txt");
        prompter.OnCreate = session => session.Reply("ok");
        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Settled();

        await service.Attach(workspace.Id, "a.txt", Convert.ToBase64String(new byte[] { 1 }), CancellationToken.None);

        Assert.Equal([attached], Session.SharedFolders);
    }

    [Fact]
    public async Task Prompt_RecordsTheToolCallsAndResultsAsWorkMessagesBesideWhatTheAiSaidAndPublishesThem()
    {
        string longOutput = new('x', 2500);
        prompter.OnCreate = session => session.ReplyWith(_ =>
        [
            new PromptToolCallEvent { Id = "1", Name = "shell", Input = JsonElement.Parse("{\"command\":\"ls -la\"}") },
            new PromptToolResultEvent { Id = "1", Output = "a.txt" },
            new PromptToolCallEvent { Id = "2", Server = "liveai", Name = "fetch_url", Input = JsonElement.Parse("{\"url\":\"https://x.test\",\"max\":5}") },
            new PromptToolResultEvent { Id = "2", Output = "no such host", IsError = true },
            new PromptToolCallEvent { Id = "3", Name = "idle", Input = JsonElement.Parse("\"no object\"") },
            new PromptToolResultEvent { Id = "3", Output = "  " },
            new PromptToolResultEvent { Id = "4", Output = longOutput },
            new PromptMessageEvent { Text = "done" }
        ]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        List<ChatMessage> published = [.. Events(RemoteEventKind.MessageAdded).Select(remoteEvent => remoteEvent.Message!)];
        ChatMessage[] work = [.. published.Where(message => message.IsWork)];

        Assert.Equal(["go", "done"], published.Where(message => !message.IsWork).Select(message => message.Text));
        Assert.Equal(["Run ls -la", "→ a.txt", "Fetch https://x.test", "→ Failed: no such host", "idle", "→ No output", "→ 1 line"], work.Select(message => message.Text));
        Assert.All(work, message => Assert.Equal(MessageRole.Assistant, message.Role));
        Assert.All(work, message => Assert.InRange(message.Time!.Value, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddSeconds(1)));
        List<ChatMessage> saved = await Saved(service);
        Assert.Equal([MessageRole.User, MessageRole.Assistant, MessageRole.Assistant, MessageRole.Assistant, MessageRole.Assistant, MessageRole.Assistant, MessageRole.Assistant, MessageRole.Assistant, MessageRole.Assistant], saved.Select(message => message.Role));
        Assert.Equal([false, true, true, true, true, true, true, true, false], saved.Select(message => message.IsWork));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoteCommit_AddsTheCommitMessageToTheChatForEveryClientWhetherOrNotItShowsTheWork(bool show)
    {
        Use(workspace with { ShowWork = show });
        chats[workspace.Id] = [new ChatMessage { Role = MessageRole.User, Text = "first" }];

        service.NoteCommit(workspace.Id, "Add the thing");

        ChatMessage published = Assert.Single(Events(RemoteEventKind.MessageAdded)).Message!;
        Assert.Equal((MessageRole.Assistant, "Add the thing", true, false), (published.Role, published.Text, published.IsCommit, published.IsWork));
        Assert.InRange(published.Time!.Value, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddSeconds(1));
        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);
        Assert.Equal([("first", false), ("Add the thing", true)], history.Messages.Select(message => (message.Text, message.IsCommit)));
    }

    [Fact]
    public async Task NoteNotice_AddsTheNoteToTheChatAsAServerNoteThatIsStoredWithTheHistory()
    {
        Use(workspace);
        chats[workspace.Id] = [new ChatMessage { Role = MessageRole.User, Text = "first" }];

        service.NoteNotice(workspace.Id, "The loop was automatically stopped");

        ChatMessage published = Assert.Single(Events(RemoteEventKind.MessageAdded)).Message!;
        Assert.Equal((MessageRole.Assistant, "The loop was automatically stopped", true, false, false), (published.Role, published.Text, published.IsNotice, published.IsCommit, published.IsWork));
        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);
        Assert.Equal([("first", false), ("The loop was automatically stopped", true)], history.Messages.Select(message => (message.Text, message.IsNotice)));
    }

    [Fact]
    public async Task NoteResponse_AddsTheAnswerWithItsQuestionToTheChatAndLastReplyReadsTheLastThingTheAiSaidNotTheNotesAroundIt()
    {
        Use(workspace);
        chats[workspace.Id] = [new ChatMessage { Role = MessageRole.User, Text = "first" }, new ChatMessage { Role = MessageRole.Assistant, Text = "work", IsWork = true }, new ChatMessage { Role = MessageRole.Assistant, Text = "the reply" }, new ChatMessage { Role = MessageRole.Assistant, Text = "Add it", IsCommit = true }];

        service.NoteResponse(workspace.Id, "why?", "because");
        service.NoteNotice(workspace.Id, "a note");

        ChatMessage published = Assert.Single(Events(RemoteEventKind.MessageAdded), added => added.Message!.IsResponse).Message!;
        Assert.Equal((MessageRole.Assistant, "because", "why?", false), (published.Role, published.Text, published.Question, published.IsNotice));
        Assert.Equal("the reply", await service.LastReply(workspace.Id, CancellationToken.None));
        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);
        Assert.Equal(("because", "why?"), (history.Messages[^2].Text, history.Messages[^2].Question));
        chats[workspace.Id] = [new ChatMessage { Role = MessageRole.User, Text = "first" }];
        Assert.Null(await service.LastReply(workspace.Id, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteAuto_AddsTheNoteToTheChatAsAnAutomaticPauseOrResume(bool resumed)
    {
        Use(workspace);
        chats[workspace.Id] = [];

        service.NoteAuto(workspace.Id, resumed, "what happened");

        ChatMessage published = Assert.Single(Events(RemoteEventKind.MessageAdded)).Message!;
        Assert.Equal((MessageRole.Assistant, "what happened", true, !resumed, resumed), (published.Role, published.Text, published.IsNotice, published.IsAutoPause, published.IsAutoResume));
        Assert.Equal([published], (await service.History(workspace.Id, null, null, null, CancellationToken.None)).Messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteUser_AddsTheNoteToTheChatAsThePauseOrResumeOfTheUser(bool resumed)
    {
        Use(workspace);
        chats[workspace.Id] = [];

        service.NoteUser(workspace.Id, resumed, "what happened");

        ChatMessage published = Assert.Single(Events(RemoteEventKind.MessageAdded)).Message!;
        Assert.Equal((MessageRole.Assistant, "what happened", true, !resumed, resumed, false, false), (published.Role, published.Text, published.IsNotice, published.IsPause, published.IsResume, published.IsAutoPause, published.IsAutoResume));
        Assert.Equal([published], (await service.History(workspace.Id, null, null, null, CancellationToken.None)).Messages);
    }

    [Fact]
    public async Task ShowAs_ShowsWhatItIsGivenInPlaceOfTheNextPromptWithThatTextOnlyAndTheAiStillGetsIt()
    {
        prompter.OnCreate = session => session.Reply("ok");
        service.ShowAs(workspace.Id, "resume unfinished work", () => service.NoteAuto(workspace.Id, true, "Resumed"));

        await service.Prompt(workspace.Id, "resume unfinished work", CancellationToken.None);
        await Settled();

        Assert.Empty(Messages(MessageRole.User));
        Assert.Contains("Resumed", Messages(MessageRole.Assistant));
        Assert.StartsWith("resume unfinished work", Assert.Single(Session.Prompts).Text);

        await service.Prompt(workspace.Id, "resume unfinished work", CancellationToken.None);
        await Settled();

        Assert.Equal(["resume unfinished work"], Messages(MessageRole.User));
    }

    [Fact]
    public async Task Forget_LeavesAPromptThatWasNotSentAfterAllToShowAsInput()
    {
        prompter.OnCreate = session => session.Reply("ok");
        bool shown = false;
        service.ShowAs(workspace.Id, "pause current work", () => shown = true);
        service.Forget(workspace.Id, "pause current work");

        await service.Prompt(workspace.Id, "pause current work", CancellationToken.None);
        await Settled();

        Assert.False(shown);
        Assert.Equal(["pause current work"], Messages(MessageRole.User));
    }

    [Theory]
    [InlineData(false, new[] { "first", "answer one", "second", "answer two" })]
    [InlineData(true, new[] { "first", "ls", "answer one", "second", "cat", "answer two" })]
    public async Task History_LeavesTheWorkOutUnlessTheWorkspaceShowsItAndCountsOnlyWhatItReturns(bool show, string[] expected)
    {
        Use(workspace with { ShowWork = show });
        DateTimeOffset now = DateTimeOffset.UtcNow;
        chats[workspace.Id] =
        [
            new ChatMessage { Role = MessageRole.User, Text = "first", Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = "ls", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.Assistant, Text = "answer one", Time = now },
            new ChatMessage { Role = MessageRole.User, Text = "second", Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = "cat", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.Assistant, Text = "answer two", Time = now }
        ];

        ChatHistory all = await service.History(workspace.Id, null, null, null, CancellationToken.None);
        ChatHistory newest = await service.History(workspace.Id, null, 2, null, CancellationToken.None);
        ChatHistory older = await service.History(workspace.Id, newest.Older, 2, null, CancellationToken.None);

        Assert.Equal(expected, all.Messages.Select(message => message.Text));
        Assert.Equal(show, all.ShowWork);
        Assert.Equal(expected.TakeLast(2), newest.Messages.Select(message => message.Text));
        Assert.Equal((expected.Length - 2).ToString(), newest.Older);
        Assert.Equal(expected.Skip(expected.Length - 4).Take(2), older.Messages.Select(message => message.Text));
        Assert.Equal(show, older.ShowWork);
    }

    private IEnumerable<PromptEvent> Writing(bool shown = false, ManualResetEventSlim? gate = null)
    {
        yield return new PromptDeltaEvent { Text = "Hel" };
        Streamed(shown, "Hel");

        if (gate is not null)
        {
            // The server takes the events in order, so once it tells of this one it is past the first piece.
            yield return new PromptNoticeEvent { Text = "paused" };
            gate.Wait(TimeSpan.FromSeconds(10));
        }

        bool showing = shown || gate is not null;
        yield return new PromptDeltaEvent { Text = "lo " };
        Streamed(showing, "lo ");
        yield return new PromptDeltaEvent { Text = "world" };
        Streamed(showing, "world");
        yield return new PromptMessageEvent { Text = "Hello world" };
    }

    private IEnumerable<PromptEvent> Reasoning()
    {
        yield return new PromptThinkingEvent { Text = "let me " };
        Streamed(true, "let me ");
        yield return new PromptThinkingEvent { Text = "think" };
        Streamed(true, "think");
        yield return new PromptDeltaEvent { Text = "The " };
        Streamed(true, "The ");
        yield return new PromptDeltaEvent { Text = "answer" };
        Streamed(true, "answer");
        yield return new PromptMessageEvent { Text = "The answer" };
    }

    // A piece still waiting when the finished message arrives is dropped, so the AI goes on only once its piece was sent, however late a busy machine is with it. With nothing to be sent, it leaves the time in which a piece would have been.
    private void Streamed(bool shown, string ending)
    {
        if (!shown)
        {
            Thread.Sleep(80);
            return;
        }

        for (int attempt = 0; attempt < 1000 && !string.Concat(Events(RemoteEventKind.MessageDelta).Select(remoteEvent => remoteEvent.Text)).EndsWith(ending, StringComparison.Ordinal); attempt++)
        {
            Thread.Sleep(10);
        }
    }

    private PromptService Streaming(out Action<RemoteEvent> deliver)
    {
        Action<RemoteEvent>? handler = null;
        hub.Setup(x => x.Subscribe(It.IsAny<Action<RemoteEvent>>())).Callback<Action<RemoteEvent>>(registered => handler = registered).Returns(Mock.Of<IDisposable>());
        PromptService streaming = new(workspaces.Object, store.Object, host.Object, hub.Object, activity, snapshots.Object) { StreamInterval = TimeSpan.FromMilliseconds(20) };
        streaming.Configure(stopping.Token);
        deliver = remoteEvent => handler!(remoteEvent);
        return streaming;
    }

    [Fact]
    public async Task Prompt_StreamsTheMessageTheAiIsWritingInOrderBeforeItsFinishedFormOnlyWhileTheWorkspaceShowsTheWork()
    {
        Use(workspace with { ShowWork = true });
        PromptService streaming = Streaming(out _);
        prompter.OnCreate = session => session.ReplyWith(_ => Writing(true));

        await streaming.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !streaming.IsBusy(workspace.Id));

        List<RemoteEvent> published = [.. Events(RemoteEventKind.MessageAdded).Concat(Events(RemoteEventKind.MessageDelta))];
        List<RemoteEvent> told;

        lock (events)
        {
            told = [.. events];
        }

        int final = told.FindIndex(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageAdded && remoteEvent.Message!.Role == MessageRole.Assistant);
        string[] pieces = [.. Events(RemoteEventKind.MessageDelta).Select(remoteEvent => remoteEvent.Text!)];

        Assert.NotEmpty(pieces);
        Assert.Equal("Hello world", string.Concat(pieces));
        Assert.All(published.Where(remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageDelta), remoteEvent => Assert.Equal(workspace.Id, remoteEvent.WorkspaceId));
        Assert.DoesNotContain(told.Skip(final + 1), remoteEvent => remoteEvent.Kind == RemoteEventKind.MessageDelta);
        Assert.Equal(["Hello world"], Messages(MessageRole.Assistant));
        List<ChatMessage> saved = await Saved(streaming);
        Assert.Equal(["Hello world"], saved.Where(message => message.Role == MessageRole.Assistant).Select(message => message.Text));
    }

    [Fact]
    public async Task Prompt_SendsNoPiecesWhileTheWorkspaceDoesNotShowTheWork()
    {
        PromptService streaming = Streaming(out _);
        prompter.OnCreate = session => session.ReplyWith(_ => Writing());

        await streaming.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !streaming.IsBusy(workspace.Id));

        Assert.Empty(Events(RemoteEventKind.MessageDelta));
        Assert.Equal(["Hello world"], Messages(MessageRole.Assistant));
    }

    [Fact]
    public async Task ShowWorkChanged_StartsAndStopsTheStreamingOfAPromptThatIsAlreadyRunning()
    {
        PromptService streaming = Streaming(out Action<RemoteEvent> deliver);
        using ManualResetEventSlim gate = new();
        prompter.OnCreate = session => session.ReplyWith(_ => Writing(gate: gate));

        await streaming.Prompt(workspace.Id, "go", CancellationToken.None);
        // The first piece is past, so showing the work from here on cannot take it along.
        await Until(() => Events(RemoteEventKind.MessageAdded).Any(remoteEvent => remoteEvent.Message!.Text == "paused"));
        Assert.Empty(Events(RemoteEventKind.MessageDelta));

        deliver(new RemoteEvent { Kind = RemoteEventKind.ShowWorkChanged, WorkspaceId = workspace.Id, ShowWork = true });
        gate.Set();
        await Until(() => !streaming.IsBusy(workspace.Id));

        Assert.Equal("lo world", string.Concat(Events(RemoteEventKind.MessageDelta).Select(remoteEvent => remoteEvent.Text)));
        Assert.Equal(["Hello world"], Messages(MessageRole.Assistant));
    }

    [Fact]
    public async Task Prompt_DropsThePiecesThatWereNotSentYetWhenTheMessageIsFinished()
    {
        Use(workspace with { ShowWork = true });
        PromptService streaming = Streaming(out _);
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptDeltaEvent { Text = "never sent" }, new PromptMessageEvent { Text = "done" }]);

        await streaming.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !streaming.IsBusy(workspace.Id));
        await Task.Delay(120);

        Assert.Empty(Events(RemoteEventKind.MessageDelta));
        Assert.Equal(["done"], Messages(MessageRole.Assistant));
    }

    [Fact]
    public async Task History_OfAWorkspaceWithoutAConversationStillSaysWhetherItShowsTheWork()
    {
        Use(workspace with { ShowWork = true, SessionId = null });

        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);

        Assert.Empty(history.Messages);
        Assert.True(history.ShowWork);
    }

    [Fact]
    public async Task Attach_RefusesInvalidAndOversizedData()
    {
        await Assert.ThrowsAsync<RequestException>(() => service.Attach(workspace.Id, "a.txt", "not base64!", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => service.Attach(workspace.Id, "a.txt", Convert.ToBase64String(new byte[20 * 1024 * 1024 + 1]), CancellationToken.None));
    }

    [Fact]
    public async Task Prompt_TakesTheWorkspaceIntoWorkingPublishesTheConversationAndGivesItBackWhenTheAiFinishes()
    {
        prompter.OnCreate = session => session.Reply("hi there");

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Settled();

        Assert.Equal(["hello"], Messages(MessageRole.User));
        Assert.Equal(["hi there"], Messages(MessageRole.Assistant));
        Assert.All(Events(RemoteEventKind.MessageAdded), remoteEvent => Assert.InRange(remoteEvent.Message!.Time!.Value, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddSeconds(1)));
        Assert.Equal([true, false], Events(RemoteEventKind.WorkingChanged).Select(remoteEvent => remoteEvent.Working == true).ToList());
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
        Assert.Equal(["hello"], Session.Prompts.Select(prompt => prompt.Text).ToList());
        snapshots.Verify(x => x.Capture(It.IsAny<WorkspaceInfo>(), It.IsAny<CancellationToken>()), Times.Once);
        snapshots.Verify(x => x.Discard(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Prompt_PublishesTheReplyBeforeTheWorkspaceStopsCountingAsWorkingEvenWhenPublishingIsSlow()
    {
        prompter.OnCreate = session => session.ReplyWith(prompt => [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        hub.Setup(x => x.Publish(It.Is<RemoteEvent>(remoteEvent => remoteEvent.Message != null && remoteEvent.Message.Role == MessageRole.Assistant))).Callback<RemoteEvent>(remoteEvent =>
        {
            Thread.Sleep(80);

            lock (events)
            {
                events.Add(remoteEvent);
            }
        });

        for (int number = 0; number < 3; number++)
        {
            int idle = number + 1;
            await service.Prompt(workspace.Id, $"q{number}", CancellationToken.None);
            await Until(() => Events(RemoteEventKind.WorkingChanged).Count(remoteEvent => remoteEvent.Working == false) == idle);
        }

        List<string> sequence;

        lock (events)
        {
            sequence = [.. events.Select(remoteEvent => remoteEvent.Kind == RemoteEventKind.WorkingChanged ? remoteEvent.Working == true ? "working" : "idle" : remoteEvent.Kind == RemoteEventKind.MessageAdded ? remoteEvent.Message!.Text : string.Empty).Where(item => item.Length > 0)];
        }

        string[] expected = [.. Enumerable.Range(0, 3).SelectMany(number => new[] { $"q{number}", "working", $"reply to q{number}", "idle" })];
        Assert.Equal(expected, sequence);
    }

    [Fact]
    public async Task Prompt_SentWhileTheAiWorksJoinsTheWorkAndIsNotSentAgain()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "one" ? Slow(release.Task, "first reply") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);

        await service.Prompt(workspace.Id, "one", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);
        await service.Prompt(workspace.Id, "two", CancellationToken.None);
        await Until(() => Session.Prompts[0].Steered.Count == 1);

        Assert.Equal(["two"], Session.Prompts[0].Steered);
        Assert.Equal(WorkspaceState.Working, activity.Get(workspace.Id));

        release.SetResult();
        await Settled();

        FakePrompt ran = Assert.Single(Session.Prompts);
        Assert.Empty(ran.SteeredNotes);
        Assert.Equal(["one", "two"], Messages(MessageRole.User));
        Assert.Equal(["first reply"], Messages(MessageRole.Assistant));
        Assert.Equal([true, false], Events(RemoteEventKind.WorkingChanged).Select(remoteEvent => remoteEvent.Working == true).ToList());
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
        snapshots.Verify(x => x.Capture(It.IsAny<WorkspaceInfo>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Prompt_ThatTheAiDidNotTakeIntoItsWorkRunsRightAfterItAndTheWorkspaceStaysWorkingUntilThen()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session =>
        {
            session.ReadsSteeredInput = false;
            session.ReplyWith(prompt => prompt.Text == "one" ? Slow(release.Task, "first reply") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        };
        await service.Prompt(workspace.Id, "one", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);
        await service.Prompt(workspace.Id, "two", CancellationToken.None);

        release.SetResult();
        await Settled();

        List<string> order;

        lock (events)
        {
            order = [.. events.Select(remoteEvent => remoteEvent.Kind == RemoteEventKind.WorkingChanged ? remoteEvent.Working == true ? "working" : "idle" : remoteEvent.Kind == RemoteEventKind.MessageAdded ? remoteEvent.Message!.Text : string.Empty).Where(item => item.Length > 0)];
        }

        Assert.Equal(["one", "working", "two", "first reply", "reply to two", "idle"], order);
    }

    [Fact]
    public async Task Prompt_ThatIsOnlyForAnIdleAiIsRefusedWhileTheAiWorksAndSentOtherwise()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "one" ? Slow(release.Task, "first reply") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        await service.Prompt(workspace.Id, "one", true, CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "two", true, CancellationToken.None));

        Assert.Equal("The AI is working.", exception.Message);
        Assert.Empty(Session.Prompts[0].Steered);
        Assert.Equal(["one"], Messages(MessageRole.User));

        release.SetResult();
        await Until(() => !service.IsBusy(workspace.Id));
        await service.Prompt(workspace.Id, "three", true, CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal(["one", "three"], Session.Prompts.Select(prompt => prompt.Text).ToList());
    }

    [Fact]
    public async Task Prompt_ThatIsOnlyForAnIdleAiLeavesNothingInTheChatWhenRefused()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "one" ? Slow(release.Task, "first reply") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        await service.Prompt(workspace.Id, "one", true, CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);

        await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "two", true, CancellationToken.None));
        release.SetResult();
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal(["one", "first reply"], (await service.History(workspace.Id, null, null, null, CancellationToken.None)).Messages.Select(message => message.Text).ToList());
    }

    [Fact]
    public async Task Prompt_SentRightAsTheWorkFinishesIsNeverLostWhateverTheTiming()
    {
        prompter.OnCreate = session => session.ReplyWith(prompt => [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        Random random = new(7);
        int count = 60;

        for (int number = 0; number < count; number++)
        {
            await service.Prompt(workspace.Id, $"p{number}", CancellationToken.None);

            if (random.Next(3) == 0)
            {
                await Task.Delay(random.Next(0, 4));
            }
        }

        await Until(() => !service.IsBusy(workspace.Id) && Events(RemoteEventKind.WorkingChanged).Count(remoteEvent => remoteEvent.Working == true) == Events(RemoteEventKind.WorkingChanged).Count(remoteEvent => remoteEvent.Working == false));

        List<string> expected = [.. Enumerable.Range(0, count).Select(number => $"p{number}")];
        Assert.Equal(expected, Messages(MessageRole.User));
        HashSet<string> worked = [.. Session.Prompts.SelectMany(prompt => prompt.Steered.Prepend(prompt.Text)).SelectMany(text => text.Split("\n\n"))];
        Assert.Equal(expected.Count, expected.Count(worked.Contains));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
        Assert.False(Events(RemoteEventKind.WorkingChanged).Last().Working);
    }

    [Fact]
    public async Task History_ReadsAChunkByItsTextAsWellAsByItsMessageCountAndAlwaysAtLeastOneMessage()
    {
        Use(workspace with { ShowWork = true });
        DateTimeOffset now = DateTimeOffset.UtcNow;
        chats[workspace.Id] =
        [
            new ChatMessage { Role = MessageRole.User, Text = new string('a', 100), Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = "Read a.txt", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.Assistant, Text = "→ 3 lines", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.Assistant, Text = new string('b', 15_000), Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = new string('c', 15_000), Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = new string('d', 50_000), Time = now }
        ];

        ChatHistory huge = await service.History(workspace.Id, null, null, 20_000, CancellationToken.None);
        ChatHistory next = await service.History(workspace.Id, huge.Older, null, 20_000, CancellationToken.None);
        ChatHistory last = await service.History(workspace.Id, next.Older, null, 20_000, CancellationToken.None);
        ChatHistory capped = await service.History(workspace.Id, null, 2, 1_000_000, CancellationToken.None);

        Assert.Equal([50_000], huge.Messages.Select(message => message.Text.Length));
        Assert.Equal("5", huge.Older);
        Assert.Equal([15_000], next.Messages.Select(message => message.Text.Length));
        Assert.Equal("4", next.Older);
        Assert.Equal([100, "Read a.txt".Length, "→ 3 lines".Length, 15_000], last.Messages.Select(message => message.Text.Length));
        Assert.Null(last.Older);
        Assert.Equal(2, capped.Messages.Count);
    }

    [Fact]
    public async Task Prompt_ReportsAWorkThatEndsWithoutAReplyOrAToolCallAndStillLeavesTheWorkspaceReady()
    {
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptThinkingEvent { Text = "hmm" }]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        string error = Assert.Single(Events(RemoteEventKind.Failed)).Error!;
        Assert.Contains("finished without writing a reply or using a tool", error);
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    private PromptService Completing(IWorkCompletion completion)
    {
        PromptService completing = new(workspaces.Object, store.Object, host.Object, hub.Object, activity, snapshots.Object, null, null, null, () => completion);
        completing.Configure(stopping.Token);
        return completing;
    }

    [Theory]
    [InlineData("answer", true)]
    [InlineData("empty", false)]
    [InlineData("fail", false)]
    public async Task Prompt_TellsHowTheWorkEndedWhileTheWorkspaceIsStillTaken(string text, bool succeeded)
    {
        Mock<IWorkCompletion> completion = new();
        WorkspaceState during = WorkspaceState.Ready;
        completion.Setup(x => x.Complete(workspace.Id, It.IsAny<WorkResult>())).Returns(() =>
        {
            during = activity.Get(workspace.Id);
            return false;
        });
        service = Completing(completion.Object);
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "empty" ? [] : prompt.Text == "fail" ? [Failure(PromptFailureKind.Unknown, "boom")] : [new PromptMessageEvent { Text = "fine" }]);

        await service.Prompt(workspace.Id, text, CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id) && activity.Get(workspace.Id) == WorkspaceState.Ready);

        completion.Verify(x => x.Complete(workspace.Id, It.Is<WorkResult>(result => (result.Answered && !result.Failed && !result.Stopped) == succeeded)), Times.Once);
        Assert.Equal(WorkspaceState.Working, during);
    }

    [Fact]
    public async Task Prompt_LeavesTheWorkspaceTakenForWhatCommitsItsChanges()
    {
        Mock<IWorkCompletion> completion = new();
        completion.Setup(x => x.Complete(workspace.Id, It.IsAny<WorkResult>())).Returns(() => activity.Pass(workspace.Id, WorkspaceState.Working, WorkspaceState.Managing));
        service = Completing(completion.Object);
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptMessageEvent { Text = "fine" }]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id) && completion.Invocations.Any(call => call.Method.Name == nameof(IWorkCompletion.Complete)) && activity.Get(workspace.Id) == WorkspaceState.Managing);
        await Task.Delay(50);

        Assert.Equal(WorkspaceState.Managing, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Prompt_StartsNothingWhileTheChangesAreBeingCommitted()
    {
        Mock<IWorkCompletion> completion = new();
        completion.Setup(x => x.IsCommitting(workspace.Id)).Returns(true);
        service = Completing(completion.Object);
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "go", CancellationToken.None));

        Assert.StartsWith("The changes of the workspace are being committed.", refused.Message);
        Assert.Empty(prompter.Sessions);
    }

    [Fact]
    public async Task Prompt_NotesTheShellCommandsOfASessionSoItsProcessesCanBeToldApart()
    {
        Mock<IShellCommandLog> commands = new();
        service = new PromptService(workspaces.Object, store.Object, host.Object, hub.Object, activity, snapshots.Object, null, null, commands.Object);
        service.Configure(stopping.Token);
        prompter.OnCreate = session => session.ReplyWith(_ =>
        [
            new PromptToolCallEvent { Id = "1", Name = "shell", Input = JsonElement.Parse("{\"command\":\"make all\",\"background\":true}") },
            new PromptToolCallEvent { Id = "2", Name = "shell", Input = JsonElement.Parse("\"no object\"") },
            new PromptToolCallEvent { Id = "3", Name = "read_file", Input = JsonElement.Parse("{\"command\":\"not one\"}") },
            new PromptMessageEvent { Text = "done" }
        ]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        commands.Verify(x => x.Note(workspace.Id, "make all"), Times.Once);
        commands.Verify(x => x.Note(It.IsAny<Guid>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task Prompt_ReportsNothingForAWorkWhoseAnswerIsOnlyAToolCallAndItsResult()
    {
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptToolCallEvent { Id = "1", Name = "read_file", Input = JsonElement.Parse("{}") }, new PromptToolResultEvent { Id = "1", Output = "text", IsError = false }]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Empty(Events(RemoteEventKind.Failed));
    }

    [Fact]
    public async Task Prompt_ReportsAnEndWithoutAReplyOnlyForTheWorkThatHadNoneAndNotForTheNext()
    {
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "empty" ? [] : [new PromptMessageEvent { Text = "fine" }]);

        await service.Prompt(workspace.Id, "empty", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));
        await service.Prompt(workspace.Id, "answered", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Single(Events(RemoteEventKind.Failed));
    }

    [Fact]
    public async Task Interrupt_EndsTheWorkWithoutReportingThatTheAiGaveNoReply()
    {
        prompter.OnCreate = session => session.Hang();
        await service.Prompt(workspace.Id, "long", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);

        await service.Interrupt(workspace.Id);
        await Task.Delay(200);

        Assert.False(service.IsBusy(workspace.Id));
        Assert.Empty(Events(RemoteEventKind.Failed));
    }

    [Fact]
    public async Task Prompt_StreamsTheReasoningAsItsOwnPassageAndKeepsItAsATimestampedWorkMessageBeforeTheAnswer()
    {
        Use(workspace with { ShowWork = true });
        PromptService streaming = Streaming(out _);
        prompter.OnCreate = session => session.ReplyWith(_ => Reasoning());
        DateTimeOffset before = DateTimeOffset.UtcNow;

        await streaming.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !streaming.IsBusy(workspace.Id));

        RemoteEvent[] pieces = [.. Events(RemoteEventKind.MessageDelta)];
        Assert.Equal("let me think", string.Concat(pieces.Where(piece => piece.Thought == true).Select(piece => piece.Text)));
        Assert.Equal("The answer", string.Concat(pieces.Where(piece => piece.Thought != true).Select(piece => piece.Text)));
        List<ChatMessage> saved = await Saved(streaming);
        ChatMessage thought = Assert.Single(saved, message => message.IsThought);
        Assert.Equal(("let me think", true, MessageRole.Assistant), (thought.Text, thought.IsWork, thought.Role));
        Assert.InRange(thought.Time!.Value, before, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(["go", "let me think", "The answer"], saved.Select(message => message.Text));
        Assert.Equal(["The answer"], Messages(MessageRole.Assistant));
    }

    [Fact]
    public async Task Prompt_KeepsTheReasoningEvenWhileTheWorkspaceDoesNotShowTheWorkSoShowingItLaterBringsItBack()
    {
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptThinkingEvent { Text = "step one. " }, new PromptThinkingEvent { Text = "step two." }, new PromptToolCallEvent { Id = "1", Name = "read_file", Input = JsonElement.Parse("{\"path\":\"a.txt\"}") }, new PromptMessageEvent { Text = "done" }]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Empty(Events(RemoteEventKind.MessageDelta));
        List<ChatMessage> saved = await Saved(service);
        Assert.Equal(["go", "step one. step two.", "Read a.txt", "done"], saved.Select(message => message.Text));
        Assert.Equal([false, true, true, false], saved.Select(message => message.IsWork));
        Assert.Equal([false, true, false, false], saved.Select(message => message.IsThought));
        Assert.Equal(["go", "done"], (await service.History(workspace.Id, null, null, null, CancellationToken.None)).Messages.Select(message => message.Text));
    }

    [Fact]
    public async Task Prompt_EndsTheReasoningWhenTheWorkEndsWithoutAnythingElse()
    {
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptThinkingEvent { Text = "hmm" }]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        await Until(() => chats.TryGetValue(workspace.Id, out List<ChatMessage>? written) && written.Any(message => message.IsThought));

        Assert.Equal("hmm", Assert.Single(chats[workspace.Id], message => message.IsThought).Text);
    }

    [Fact]
    public async Task Prompt_SendsNoReasoningWhileTheWorkspaceDoesNotShowTheWork()
    {
        PromptService streaming = Streaming(out _);
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptThinkingEvent { Text = "let me think" }, new PromptMessageEvent { Text = "done" }]);

        await streaming.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !streaming.IsBusy(workspace.Id));

        Assert.Empty(Events(RemoteEventKind.MessageDelta));
        Assert.Empty(Events(RemoteEventKind.Failed));
    }

    [Fact]
    public async Task Prompt_ShowsWhatTheToolDoesOnItsOwnAsAWorkMessage()
    {
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptNoticeEvent { Text = "The context window is full." }, new PromptMessageEvent { Text = "done" }]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        ChatMessage notice = Assert.Single(Events(RemoteEventKind.MessageAdded).Select(remoteEvent => remoteEvent.Message!), message => message.IsWork);
        Assert.Equal("The context window is full.", notice.Text);
        Assert.Equal(MessageRole.Assistant, notice.Role);
    }

    [Fact]
    public async Task Interrupt_ForgetsTheInputSteeredIntoTheWorkButNotTheOnesSentAfterwards()
    {
        prompter.OnCreate = session => session.Hang().Reply("fine");
        await service.Prompt(workspace.Id, "long", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);
        await service.Prompt(workspace.Id, "waiting", CancellationToken.None);

        await service.Interrupt(workspace.Id);
        await Task.Delay(300);

        Assert.Single(Session.Prompts);
        Assert.False(service.IsBusy(workspace.Id));
        await service.Prompt(workspace.Id, "again", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));
        Assert.Equal(["long", "again"], Session.Prompts.Select(prompt => prompt.Text).ToList());
    }

    [Fact]
    public async Task Prompt_IsRefusedWhileTheWorkIsBeingStopped()
    {
        activity.TryEnter(workspace.Id, WorkspaceState.Working);
        activity.Halt(workspace.Id, WorkspaceState.Stopping);

        await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "again", CancellationToken.None));

        Assert.Empty(prompter.Sessions);
        Assert.Equal(WorkspaceState.Stopping, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Prompt_DuringAGitActionWorksWithoutChangingTheState()
    {
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);
        prompter.OnCreate = session => session.Reply("resolved");

        await service.Prompt(workspace.Id, "resolve the conflicts", CancellationToken.None);
        Assert.Equal(WorkspaceState.Managing, activity.Get(workspace.Id));
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal(WorkspaceState.Managing, activity.Get(workspace.Id));
        snapshots.Verify(x => x.Capture(It.IsAny<WorkspaceInfo>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Prompt_RejectsEmptyText() => await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "  ", CancellationToken.None));

    private IPromptSession Existing()
    {
        ClaudeSetup setup = new() { WorkspacePath = workspace.Folder };
        return prompter.Create(setup).GetAwaiter().GetResult();
    }

    [Fact]
    public async Task Prompt_ThatTookTheWorkspaceButNeverStartedSaysSoToWhatFollowsTheWork()
    {
        Mock<IWorkCompletion> completion = new();
        PromptService followed = new(workspaces.Object, store.Object, host.Object, hub.Object, activity, snapshots.Object, null, null, null, () => completion.Object);
        followed.Configure(stopping.Token);
        Broken("The tool is missing.");
        int taken = 0;

        await Assert.ThrowsAsync<RequestException>(() => followed.PromptWhenIdle(workspace.Id, "hello", () => taken++, CancellationToken.None));

        Assert.Equal(1, taken);
        completion.Verify(x => x.Abort(workspace.Id), Times.Once);
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));

        // One that never had the workspace turns nothing off and takes nothing.
        activity.TryEnter(workspace.Id, WorkspaceState.Managing);
        await Assert.ThrowsAsync<RequestException>(() => followed.PromptWhenIdle(workspace.Id, "hello", () => taken++, CancellationToken.None));

        Assert.Equal(1, taken);
        completion.Verify(x => x.Abort(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Prompt_AddsWhatTheAiHasToKnowToWhatItIsSentButNotToTheChat()
    {
        Mock<IWorkCompletion> completion = new();
        completion.Setup(x => x.Brief(workspace.Id, "go")).Returns("[Auto Remote]\nThis work runs unattended.");
        service = Completing(completion.Object);
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptMessageEvent { Text = "fine" }]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id) && Messages(MessageRole.Assistant).Count == 1);

        Assert.Equal("go\n\n[Auto Remote]\nThis work runs unattended.", Assert.Single(Session.Prompts).Text);
        Assert.Equal(["go"], Messages(MessageRole.User));
        completion.Verify(x => x.Began(workspace.Id, "go"), Times.Once);
        completion.Verify(x => x.Complete(workspace.Id, It.Is<WorkResult>(result => result.Reply == "fine")), Times.Once);
    }

    [Fact]
    public async Task SetSettings_PutsTheSandboxOnTheSessionAndKeepsItWithTheWorkspace()
    {
        WorkspaceSettings current = await service.GetSettings(workspace.Id, CancellationToken.None);
        Assert.False(current.IsSandboxed);
        Assert.True(Session.Configuration.IsShellAllowed);
        Assert.True(Session.Configuration.IsSystemAccessAllowed);

        WorkspaceSettings saved = await service.SetSettings(workspace.Id, current with { IsSandboxed = true }, CancellationToken.None);

        Assert.True(saved.IsSandboxed);
        Assert.False(Session.Configuration.IsShellAllowed);
        Assert.False(Session.Configuration.IsSystemAccessAllowed);
    }

    [Fact]
    public async Task SetSettings_LeavesAnIsolatedWorkspaceItsShellAsItHasNoSandbox()
    {
        Use(workspace with { IsIsolated = true });
        WorkspaceSettings current = await service.GetSettings(workspace.Id, CancellationToken.None);

        WorkspaceSettings saved = await service.SetSettings(workspace.Id, current with { IsSandboxed = true }, CancellationToken.None);

        Assert.False(saved.IsSandboxed);
        Assert.True(Session.Configuration.IsShellAllowed);
        Assert.False(Session.Configuration.IsSystemAccessAllowed);
        workspaces.Verify(x => x.SetSandbox(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private void Broken(string message) => host.Mock.Setup(x => x.OpenSession(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<AiService>(), It.IsAny<PromptSessionOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException(message));

    [Fact]
    public async Task Prompt_MakesASessionOnTheWorkspacesProviderInItsFolderAndAttachesItsIdentifierWhenTheWorkspaceHasNone()
    {
        prompter.OnCreate = session => session.Reply("ok");
        Use(workspace with { Service = AiService.Codex });

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        host.Mock.Verify(x => x.OpenSession(null, workspace.Folder, AiService.Codex, It.IsAny<PromptSessionOptions>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.IsType<CodexSetup>(Assert.Single(prompter.Created));
        workspaces.Verify(x => x.AttachSession(workspace.Id, Session.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Prompt_RefusesASessionThatCannotBeMadeWithItsMessageAndLeavesTheWorkspaceReady()
    {
        Broken("Local needs a model for every capability.");

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "hello", CancellationToken.None));

        Assert.Contains("Local needs a model", exception.Message);
        Assert.False(service.IsBusy(workspace.Id));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task GetSettings_ReadsHowTheSessionRunsAndMakesTheSessionWhenThereIsNone()
    {
        WorkspaceSettings settings = await service.GetSettings(workspace.Id, CancellationToken.None);

        Assert.Equal((AiService.ClaudeCode, "sonnet", "high"), (settings.Service, settings.Model, settings.Effort));
        Assert.Equal(AiService.ClaudeCode.Label(), settings.Descriptors["Provider"]);
        Assert.Equal(Session.Id, workspace.SessionId);
        workspaces.Verify(x => x.AttachSession(workspace.Id, Session.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SetSettings_GivesTheSessionEveryValueAndAnswersHowItNowRuns()
    {
        WorkspaceSettings wanted = new() { Service = AiService.Codex, Model = "opus", ModelVersion = "5.5", Effort = "low", IsSandboxed = true, IsWebAllowed = false, IsImageGenerationAllowed = true, Instructions = "  be brief  " };

        WorkspaceSettings saved = await service.SetSettings(workspace.Id, wanted, CancellationToken.None);

        IPromptSessionConfiguration configuration = Session.Configuration;
        Assert.Equal(new RunChoice { Model = "opus", Version = "5.5", Effort = "low" }, configuration.Choice);
        Assert.Equal((false, false, false, true), (configuration.IsShellAllowed, configuration.IsSystemAccessAllowed, configuration.IsWebAllowed, configuration.IsImageGenerationAllowed));
        Assert.Equal(("be brief", TimeSpan.FromMinutes(5)), (configuration.Instructions, configuration.StatusInterval));
        Assert.Equal(host.BuiltIn.Compose(), Session.Transient.ApplicationInstructions);
        Assert.Equal("be brief", saved.Instructions);
        Assert.Equal((AiService.ClaudeCode, "opus", "5.5", "low"), (saved.Service, saved.Model, saved.ModelVersion, saved.Effort));
    }

    private SavedPrompt Kept(string name, string prompt) => new() { Id = Guid.NewGuid(), Name = name, Prompt = prompt };

    [Fact]
    public async Task SettingsCarryTheSavedPromptsOfTheWorkspaceAndTheGlobalOnesWithThoseTurnedOff()
    {
        SavedPrompt review = Kept("Review", "global review");
        SavedPrompt ship = Kept("Ship", "ship it");
        host.Mock.Setup(x => x.Get()).Returns(new AiEnvironment { SavedPrompts = [review, ship] });
        WorkspaceSettings none = await service.GetSettings(workspace.Id, CancellationToken.None);

        // An identifier the environment does not have is forgotten, and a row nothing was typed in is not kept.
        WorkspaceSettings own = await service.SetSettings(workspace.Id, none with { SavedPrompts = [new SavedPrompt { Id = Guid.Empty, Name = "  Mine ", Prompt = " my prompt " }, new SavedPrompt { Id = Guid.Empty, Name = " ", Prompt = string.Empty }], DisabledPrompts = [Guid.NewGuid(), ship.Id, ship.Id] }, CancellationToken.None);

        Assert.Equal((0, 0), (none.SavedPrompts.Count, none.DisabledPrompts.Count));
        Assert.Equal([review, ship], none.GlobalSavedPrompts);
        SavedPrompt mine = Assert.Single(own.SavedPrompts);
        Assert.Equal(("Mine", "my prompt", true), (mine.Name, mine.Prompt, mine.Id != Guid.Empty));
        Assert.Equal([ship.Id], own.DisabledPrompts);
        Assert.Equal([review, ship], own.GlobalSavedPrompts);

        // One deleted from the environment since is no longer said to be turned off, which a client could not show.
        host.Mock.Setup(x => x.Get()).Returns(new AiEnvironment { SavedPrompts = [review] });

        Assert.Empty((await service.GetSettings(workspace.Id, CancellationToken.None)).DisabledPrompts);
    }

    [Theory]
    [InlineData("name", "", "The saved prompt \"name\" needs a prompt.")]
    [InlineData(" ", "text", "Every saved prompt needs a name.")]
    public async Task SetSettings_RefusesASavedPromptThatLacksItsNameOrTextAndChangesNothing(string name, string prompt, string reason)
    {
        WorkspaceSettings settings = await service.GetSettings(workspace.Id, CancellationToken.None);

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => service.SetSettings(workspace.Id, settings with { Model = "fable", SavedPrompts = [Kept(name, prompt)] }, CancellationToken.None));

        Assert.Equal(reason, refused.Message);
        Assert.NotEqual("fable", Session.Configuration.Choice.Model);
        workspaces.Verify(x => x.SetOverrides(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<SavedPrompt>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OfferedPrompts_AreTheGlobalOnesNotTurnedOffAndThenTheWorkspacesOwnWithoutOpeningASession()
    {
        SavedPrompt review = Kept("Review", "global review");
        SavedPrompt ship = Kept("Ship", "ship it");
        SavedPrompt mine = Kept("Mine", "my prompt");
        host.Mock.Setup(x => x.Get()).Returns(new AiEnvironment { SavedPrompts = [review, ship] });
        Use(workspace with { SavedPrompts = [mine], DisabledPrompts = [review.Id] });
        int sessions = prompter.Sessions.Count;

        IReadOnlyList<SavedPrompt> offered = await service.OfferedPrompts(workspace.Id, CancellationToken.None);

        Assert.Equal([ship, mine], offered);
        Assert.Equal([review, ship, mine], await service.KeptPrompts(workspace.Id, CancellationToken.None));
        Assert.Equal(sessions, prompter.Sessions.Count);
    }

    [Fact]
    public async Task OpeningASession_GivesTheAiTheInstructionsForTheInterval()
    {
        await service.GetSettings(workspace.Id, CancellationToken.None);

        Assert.Empty(Session.Transient.Tools);
        Assert.Equal((host.BuiltIn.Compose(), null, TimeSpan.FromMinutes(5)), (Session.Transient.ApplicationInstructions, Session.Configuration.Instructions, Session.Configuration.StatusInterval));
    }

    [Fact]
    public async Task TheStatusIntervalIsTheWorkspacesOrTheEnvironmentsAndTheWorkspaceCanClearItsOwn()
    {
        host.Mock.Setup(x => x.Get()).Returns(new AiEnvironment { StatusMinutes = 12 });
        WorkspaceSettings first = await service.GetSettings(workspace.Id, CancellationToken.None);

        WorkspaceSettings own = await service.SetSettings(workspace.Id, first with { StatusMinutes = 3 }, CancellationToken.None);
        TimeSpan? withOwn = Session.Configuration.StatusInterval;
        WorkspaceSettings cleared = await service.SetSettings(workspace.Id, own with { StatusMinutes = null }, CancellationToken.None);

        Assert.Equal((null, 12), (first.StatusMinutes, first.GlobalStatusMinutes));
        Assert.Equal((3, 12), (own.StatusMinutes, own.GlobalStatusMinutes));
        Assert.Equal((TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(12)), (withOwn, Session.Configuration.StatusInterval));
        Assert.Null(cleared.StatusMinutes);
        workspaces.Verify(x => x.SetOverrides(workspace.Id, It.IsAny<IReadOnlyList<SavedPrompt>>(), It.IsAny<IReadOnlyList<Guid>>(), 3, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1441)]
    public async Task SetSettings_RefusesAStatusIntervalOutOfRange(int minutes)
    {
        WorkspaceSettings current = await service.GetSettings(workspace.Id, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => service.SetSettings(workspace.Id, current with { StatusMinutes = minutes }, CancellationToken.None));
    }

    [Fact]
    public async Task SetSettings_TurnsBlankInstructionsIntoNone()
    {
        WorkspaceSettings current = await service.GetSettings(workspace.Id, CancellationToken.None);

        WorkspaceSettings saved = await service.SetSettings(workspace.Id, current with { Instructions = "   " }, CancellationToken.None);

        Assert.Null(saved.Instructions);
        Assert.Null(Session.Configuration.Instructions);
    }

    [Theory]
    [InlineData("my own", "my own")]
    [InlineData("<auto-remote-instructions>\nwhat an earlier release said\n</auto-remote-instructions>\n\nmy own", "my own")]
    [InlineData("<auto-remote-instructions>\nwhat an earlier release said\n</auto-remote-instructions>", null)]
    public async Task ASessionKeepsOnlyTheUsersOwnInstructionsAndGetsTheServersBesideThem(string stored, string? own)
    {
        IPromptSession existing = Existing();
        existing.Configuration.Instructions = stored;
        await existing.DisposeAsync();
        Use(workspace with { SessionId = existing.Id });

        WorkspaceSettings settings = await service.GetSettings(workspace.Id, CancellationToken.None);

        Assert.Equal(own, settings.Instructions);
        Assert.Equal((own, host.BuiltIn.Compose()), (Session.Configuration.Instructions, Session.Transient.ApplicationInstructions));
    }

    [Fact]
    public async Task ASideSessionIsToldWhereItWorksWithTheServersInstructions()
    {
        WorkspaceInfo main = new() { Id = Guid.NewGuid(), Folder = "/work/main" };
        workspaces.Setup(x => x.Get(main.Id, It.IsAny<CancellationToken>())).ReturnsAsync(main);
        Use(workspace with { Side = new SideSession { ParentId = main.Id, Name = "try it", StartedFrom = SideSessionStart.Commit } });

        await service.GetSettings(workspace.Id, CancellationToken.None);

        string told = Session.Transient.ApplicationInstructions!;
        Assert.StartsWith(host.BuiltIn.Compose() + "\n\nThis is a side session named \"try it\".", told);
        Assert.Contains("change nothing in /work/main", told);
        Assert.Null(Session.Configuration.Instructions);
    }

    // What the environment says now is another one, as it is once its settings were saved.
    private void Change(int minutes)
    {
        host.Mock.Setup(x => x.Get()).Returns(new AiEnvironment { StatusMinutes = minutes });
        prompter.Reconfigure(new PromptEnvironment());
    }

    [Fact]
    public async Task AnIdleSessionIsOpenedAgainOnceTheEnvironmentChangedAndNotBefore()
    {
        prompter.OnCreate = session => session.Reply("ok");
        await service.Prompt(workspace.Id, "one", CancellationToken.None);
        await Settled();
        FakePromptSession first = Session;
        await service.GetSettings(workspace.Id, CancellationToken.None);
        Assert.Same(first, Session);

        Change(9);
        await service.Prompt(workspace.Id, "two", CancellationToken.None);
        await Settled();

        Assert.True(first.IsDisposed);
        Assert.NotSame(first, Session);
        Assert.Equal((first.Id, TimeSpan.FromMinutes(9)), (Session.Id, Session.Configuration.StatusInterval));
        Assert.Equal(["one", "two"], Session.Prompts.Select(prompt => prompt.Text));
        Assert.Equal(host.BuiltIn.Compose(), Session.Transient.ApplicationInstructions);
    }

    [Fact]
    public async Task AWorkingSessionStaysOpenWhenTheEnvironmentChangesAndIsOpenedAgainForTheNextWork()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "one" ? Slow(release.Task, "first reply") : [new PromptMessageEvent { Text = "reply" }]);
        await service.Prompt(workspace.Id, "one", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);
        FakePromptSession first = Session;

        Change(9);
        await service.Prompt(workspace.Id, "two", CancellationToken.None);

        Assert.Same(first, Session);
        Assert.False(first.IsDisposed);
        Assert.Equal(["two"], first.Prompts[0].Steered);

        release.SetResult();
        await Settled();
        await service.Prompt(workspace.Id, "three", CancellationToken.None);
        await Settled();

        Assert.True(first.IsDisposed);
        Assert.NotSame(first, Session);
        Assert.Equal(["first reply", "reply"], Messages(MessageRole.Assistant));
    }

    [Fact]
    public async Task SetSettings_RefusesAValueTheAiDoesNotKnow()
    {
        await service.GetSettings(workspace.Id, CancellationToken.None);

        await Assert.ThrowsAsync<RequestException>(() => service.SetSettings(workspace.Id, new WorkspaceSettings { Model = "the best" }, CancellationToken.None));

        Assert.Equal("sonnet", Session.Configuration.Choice.Model);
    }

    [Fact]
    public async Task SetSettings_ReachesTheSessionAgainWhenTheIdleSessionIsClosedAndOpenedAgain()
    {
        await service.SetSettings(workspace.Id, new WorkspaceSettings { Model = "opus", Effort = "max" }, CancellationToken.None);

        WorkspaceSettings again = await service.GetSettings(workspace.Id, CancellationToken.None);

        Assert.Equal(("opus", "max"), (again.Model, again.Effort));
        Assert.Single(prompter.Sessions);
    }

    [Fact]
    public async Task SetSettings_AppliesToTheNextPromptOfTheSession()
    {
        prompter.OnCreate = session => session.Reply("ok");
        await service.SetSettings(workspace.Id, new WorkspaceSettings { Model = "haiku", Effort = "medium" }, CancellationToken.None);

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal((PromptModelTarget.Named("haiku"), PromptEffortTarget.Named("medium")), (Session.Prompts.Single().Model, Session.Prompts.Single().Effort));
    }

    [Fact]
    public async Task Prompt_ResumesTheAttachedLiveSessionAndKeepsItForTheNextPrompt()
    {
        IPromptSession existing = Existing();
        ((FakePromptSession)existing).ReplyWith(_ => [new PromptMessageEvent { Text = "again" }]);
        await existing.DisposeAsync();
        Use(workspace with { SessionId = existing.Id });

        await service.Prompt(workspace.Id, "one", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));
        await service.Prompt(workspace.Id, "two", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Single(prompter.Sessions);
        Assert.Equal(["one", "two"], Session.Prompts.Select(prompt => prompt.Text).ToList());
        workspaces.Verify(x => x.AttachSession(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Prompt_StartsANewSessionWhenTheStoredIdentifierIsOneAnOlderServerWrote()
    {
        string legacy = Guid.NewGuid().ToString();
        prompter.OnCreate = session => session.Reply("ok");
        Use(workspace with { SessionId = legacy });

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Single(prompter.Sessions);
        Assert.Equal(Session.Id, workspace.SessionId);
    }

    [Fact]
    public async Task Prompt_StartsANewSessionWhenTheStoredOneIsGone()
    {
        prompter.OnCreate = session => session.Reply("ok");
        Use(workspace with { SessionId = Guid.NewGuid().ToString("N") });

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Single(prompter.Sessions);
        Assert.Equal(Session.Id, workspace.SessionId);
    }

    [Fact]
    public async Task Prompt_MovesTheLoadedSessionToTheCurrentFolderWhenTheWorkspaceWasRenamed()
    {
        string renamed = Path.Combine(temp.Path, "renamed");
        Directory.CreateDirectory(renamed);
        IPromptSession existing = Existing();
        ((FakePromptSession)existing).ReplyWith(_ => [new PromptMessageEvent { Text = "ok" }]);
        await existing.DisposeAsync();
        Use(workspace with { SessionId = existing.Id, Folder = renamed });

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Single(prompter.Sessions);
        Assert.Equal(Path.GetFullPath(renamed), Path.GetFullPath(Session.WorkspacePath));
        Assert.Equal(existing.Id, workspace.SessionId);
        Assert.Empty(Events(RemoteEventKind.Failed));
    }

    [Fact]
    public async Task Prompt_SendsImagesAttachedToTheMessageToTheAi()
    {
        string folder = Path.Combine(Path.GetTempPath(), "prompt-service-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            string image = Path.Combine(folder, "pic.png");
            string text = Path.Combine(folder, "notes.txt");
            await File.WriteAllBytesAsync(image, [1, 2, 3]);
            await File.WriteAllTextAsync(text, "notes");
            prompter.OnCreate = session => session.Reply("seen");

            await service.Prompt(workspace.Id, $"look\nAttached file: {image}\nAttached file: {text}", CancellationToken.None);
            await Until(() => !service.IsBusy(workspace.Id));

            Assert.Equal(["pic.png"], Session.Prompts.Single().Attachments.Select(attachment => attachment.Name).ToList());
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task Prompt_KeepsFollowingTheAiWhenPublishingOneOfItsMessagesFails()
    {
        prompter.OnCreate = session => session.Reply(new PromptMessageEvent { Text = "boom" }, new PromptMessageEvent { Text = "after" });
        hub.Setup(x => x.Publish(It.Is<RemoteEvent>(remoteEvent => remoteEvent.Message != null && remoteEvent.Message.Text == "boom"))).Throws(new InvalidOperationException("subscriber failed"));

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal(["after"], Messages(MessageRole.Assistant));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Prompt_StampsTheFailuresItPublishesWithTheTimeTheyHappened()
    {
        DateTimeOffset before = DateTimeOffset.UtcNow;
        prompter.OnCreate = session => session.Fail("boom");

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        RemoteEvent failure = Events(RemoteEventKind.Failed).Single();
        Assert.Equal("boom", failure.Error);
        Assert.InRange(failure.Time!.Value, before, DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task Prompt_ClosesTheSessionItMadeWhenItCannotBeAttachedToTheWorkspace()
    {
        workspaces.Setup(x => x.AttachSession(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("disk full"));

        await Assert.ThrowsAsync<IOException>(() => service.Prompt(workspace.Id, "hello", CancellationToken.None));

        Assert.True(Session.IsDisposed);
        Assert.False(service.IsBusy(workspace.Id));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Failure_IsReportedEndsTheWorkDropsThePromptsWaitingAndTheNextPromptStartsAgain()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "one" ? Failing(release.Task) : [new PromptMessageEvent { Text = "fine" }]);

        await service.Prompt(workspace.Id, "one", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);
        await service.Prompt(workspace.Id, "waiting", CancellationToken.None);
        release.SetResult();
        await Until(() => !service.IsBusy(workspace.Id));
        await Task.Delay(200);
        Assert.Single(Session.Prompts);

        Assert.Equal(["boom"], Events(RemoteEventKind.Failed).Select(remoteEvent => remoteEvent.Error).ToList());
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));

        await service.Prompt(workspace.Id, "two", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal(["fine"], Messages(MessageRole.Assistant));
    }

    [Fact]
    public async Task Failure_OfAToolThatCannotBeStartedIsToldAsItIs()
    {
        prompter.OnCreate = session => session.Fail(new PromptException(PromptFailureKind.ToolMissing, "Claude Code could not be started ('claude')."));

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal("Claude Code could not be started ('claude').", Events(RemoteEventKind.Failed).Single().Error);
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Prompt_WhenTheSessionCannotBeOpenedFailsAndLeavesTheWorkspaceReady()
    {
        Broken("The workspace folder does not exist.");

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "hello", CancellationToken.None));

        Assert.Contains("does not exist", exception.Message);
        Assert.False(service.IsBusy(workspace.Id));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
        snapshots.Verify(x => x.Discard(workspace.Id), Times.Once);
    }

    [Theory]
    [InlineData(SideSessionState.Integrating)]
    [InlineData(SideSessionState.Deleting)]
    public async Task Prompt_OfASideSessionThatIsNotReadyIsRefusedWhereverItComesFrom(SideSessionState state)
    {
        workspaces.Setup(x => x.GetSide(workspace.Id)).Returns(new StoredSideSession { ParentId = Guid.NewGuid(), Name = "s", Service = AiService.ClaudeCode, State = state, StartedFrom = SideSessionStart.Commit, Root = "/r", Folder = "/r/f" });

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "resume unfinished work", true, CancellationToken.None));

        Assert.Contains("not ready", exception.Message);
        Assert.Empty(prompter.Sessions.SelectMany(session => session.Prompts));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Interrupt_StopsTheWorkKeepsTheSessionAndReportsNoFailure()
    {
        prompter.OnCreate = session => session.Hang().Reply("after");
        await service.Prompt(workspace.Id, "long job", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);
        Assert.True(service.IsBusy(workspace.Id));

        await service.Interrupt(workspace.Id);

        Assert.False(service.IsBusy(workspace.Id));
        Assert.Empty(Events(RemoteEventKind.Failed));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
        Assert.Single(Session.Prompts);
        Assert.False(Session.IsDisposed);

        await service.Prompt(workspace.Id, "next", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        Assert.Equal(["long job", "next"], Session.Prompts.Select(prompt => prompt.Text).ToList());
        Assert.Equal(["after"], Messages(MessageRole.Assistant));
    }

    private PromptToolCallEvent Command() => new() { Id = "1", Name = "shell", Input = JsonElement.Parse("{\"command\":\"sleep 100\"}") };

    private (ManualResetEventSlim Release, ManualResetEventSlim Reached) RunCommand(bool ending)
    {
        ManualResetEventSlim release = new();
        ManualResetEventSlim reached = new();
        IPromptSession existing = Existing();
        ((FakePromptSession)existing).ReplyWith(prompt => prompt.Text == "long job" ? Running(release, reached, ending) : [new PromptMessageEvent { Text = "after" }]);
        existing.Dispose();
        Use(workspace with { SessionId = existing.Id });
        return (release, reached);
    }

    private IEnumerable<PromptEvent> Running(ManualResetEventSlim release, ManualResetEventSlim reached, bool ending)
    {
        yield return Command();

        if (ending)
        {
            yield return new PromptToolResultEvent { Id = "1", Output = "done" };
        }

        reached.Set();
        release.Wait(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Interrupt_KeepsTheSessionWhetherOrNotAShellCommandStillRuns(bool ended)
    {
        (ManualResetEventSlim release, ManualResetEventSlim reached) = RunCommand(ended);
        await service.Prompt(workspace.Id, "long job", CancellationToken.None);
        await Until(() => reached.IsSet);

        await service.Interrupt(workspace.Id);
        release.Set();

        Assert.False(Session.IsDisposed);
        Assert.False(service.IsBusy(workspace.Id));
    }

    [Fact]
    public async Task Close_EndsTheWorkAndClosesEverySessionWithoutReportingAFailure()
    {
        prompter.OnCreate = session => session.Hang();
        await service.Prompt(workspace.Id, "long job", CancellationToken.None);
        await Until(() => prompter.Sessions.Count == 1 && Session.Prompts.Count == 1);

        await service.Close();

        Assert.True(Session.IsDisposed);
        Assert.Empty(Events(RemoteEventKind.Failed));
    }

    [Fact]
    public async Task Close_WaitsForTheMessagesThatAreStillBeingWrittenToTheChat()
    {
        TaskCompletionSource written = new();
        store.Setup(x => x.AppendMessage(It.IsAny<Guid>(), It.IsAny<ChatMessage>(), It.IsAny<CancellationToken>())).Returns(written.Task);
        prompter.OnCreate = session => session.Reply("ok");
        await service.Prompt(workspace.Id, "hello", CancellationToken.None);

        Task closing = service.Close();
        await Task.Delay(300);

        Assert.False(closing.IsCompleted);
        written.SetResult();
        await closing.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Interrupt_WithoutASessionDoesNothing()
    {
        await service.Interrupt(workspace.Id);
        await service.Interrupt(Guid.NewGuid());

        Assert.Empty(Events(RemoteEventKind.WorkingChanged));
    }

    [Fact]
    public async Task Reopen_ClosesOnlyAnIdleSession()
    {
        prompter.OnCreate = session => session.Hang().Reply("fine");
        await service.Prompt(workspace.Id, "long job", CancellationToken.None);
        await Until(() => prompter.Sessions.Count == 1 && Session.Prompts.Count == 1);
        FakePromptSession first = Session;

        await service.Reopen(workspace.Id);
        Assert.False(first.IsDisposed);

        await service.Interrupt(workspace.Id);
        await service.Reopen(workspace.Id);
        await service.Reopen(Guid.NewGuid());

        Assert.True(first.IsDisposed);
        await service.Prompt(workspace.Id, "next", CancellationToken.None);
        await Settled();
        Assert.Equal((first.Id, "fine"), (Session.Id, Messages(MessageRole.Assistant).Single()));
    }

    [Fact]
    public async Task Forget_EndsTheSessionAndDeletesTheConversation()
    {
        prompter.OnCreate = session => session.Reply("ok");
        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));
        FakePromptSession session = Session;
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Workspaces = [], Groups = [] });
        workspaces.Setup(x => x.Sides()).Returns([]);

        await service.Forget(workspace with { SessionId = session.Id });

        Assert.True(session.IsDisposed);
        Assert.Empty(prompter.Sessions);
    }

    [Fact]
    public async Task History_ReturnsTheNewestChunkThenEarlierOnesByCursor()
    {
        prompter.OnCreate = session => session.ReplyWith(prompt => [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);

        for (int number = 1; number <= 3; number++)
        {
            await service.Prompt(workspace.Id, $"q{number}", CancellationToken.None);
            await Until(() => !service.IsBusy(workspace.Id));
        }

        ChatHistory newest = await service.History(workspace.Id, null, 4, null, CancellationToken.None);
        Assert.Equal(["q2", "reply to q2", "q3", "reply to q3"], newest.Messages.Select(message => message.Text).ToList());
        Assert.NotNull(newest.Older);

        ChatHistory earlier = await service.History(workspace.Id, newest.Older, 4, null, CancellationToken.None);
        Assert.Equal(["q1", "reply to q1"], earlier.Messages.Select(message => message.Text).ToList());
        Assert.Null(earlier.Older);
        Assert.Equal([MessageRole.User, MessageRole.Assistant], earlier.Messages.Select(message => message.Role).ToList());
        Assert.All(newest.Messages.Concat(earlier.Messages), message => Assert.NotNull(message.Time));
    }

    [Fact]
    public async Task History_HoldsOnlyWhatWasSaidSoNothingTheToolsDidAppearsAndTheAiStaysIdle()
    {
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text.StartsWith("tools", StringComparison.Ordinal)
            ? [new PromptToolCallEvent { Id = "1", Name = "shell", Input = JsonElement.Parse("{}") }, new PromptToolResultEvent { Id = "1", Output = "done" }, new PromptMessageEvent { Text = "used tools" }]
            : [new PromptMessageEvent { Text = "ok" }]);
        await service.Prompt(workspace.Id, "tools please", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));
        await service.Prompt(workspace.Id, "[Request interrupted by user]", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));

        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);

        Assert.Equal(["tools please", "used tools", "[Request interrupted by user]", "ok"], history.Messages.Select(message => message.Text).ToList());
        Assert.False(history.Working);
        Assert.Null(history.Older);
    }

    [Fact]
    public async Task History_OfAStoredChatDoesNotWaitForTheAiServiceToStart()
    {
        await service.Prompt(workspace.Id, "q1", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));
        await Saved(service);
        await service.Close();
        PromptService restarted = Restart();
        TaskCompletionSource starting = new();
        host.Mock.Setup(x => x.OpenSession(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<AiService>(), It.IsAny<PromptSessionOptions>(), It.IsAny<CancellationToken>())).Returns(async (string? id, string _, AiService _, PromptSessionOptions options, CancellationToken cancellation) =>
        {
            await starting.Task;
            return await prompter.LoadOrCreate(id, new ClaudeSetup { WorkspacePath = workspace.Folder }, options, cancellation);
        });
        Task<WorkspaceSettings> settings = restarted.GetSettings(workspace.Id, CancellationToken.None);

        ChatHistory history = await restarted.History(workspace.Id, null, null, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(settings.IsCompleted);
        Assert.Equal("q1", history.Messages[0].Text);
        starting.SetResult();
        await settings;
    }

    [Fact]
    public async Task History_IsKeptByTheServerAcrossARestartWithoutReadingTheAiServiceAgain()
    {
        prompter.OnCreate = session => session.ReplyWith(prompt => [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        await service.Prompt(workspace.Id, "q1", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id));
        int sessions = prompter.Sessions.Count;
        await Saved(service);

        ChatHistory history = await Restart().History(workspace.Id, null, null, null, CancellationToken.None);

        Assert.Equal(["q1", "reply to q1"], history.Messages.Select(message => message.Text).ToList());
        Assert.Equal(sessions, prompter.Sessions.Count);
        store.Verify(x => x.SaveMessages(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task History_TakesOverTheAiServicesConversationOnceWithOnlyWhatWasSaid()
    {
        FakePromptSession seeded = (FakePromptSession)Existing();
        seeded.ReplyWith(prompt => [new PromptThinkingEvent { Text = "hmm" }, new PromptToolCallEvent { Id = "1", Name = "shell", Input = JsonElement.Parse("{}") }, new PromptToolResultEvent { Id = "1", Output = "done" }, new PromptMessageEvent { Text = "reply to " + prompt.Text }]);

        foreach (string text in new[] { "first question", "last question" })
        {
            await seeded.Send(text, new PromptSendOptions { Notes = ["a note"] });
            await Until(() => seeded.State == PromptSessionState.Waiting);
        }

        await seeded.DisposeAsync();
        Use(workspace with { SessionId = seeded.Id });

        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);

        Assert.Equal(["first question", "reply to first question", "last question", "reply to last question"], history.Messages.Select(message => message.Text).ToList());
        await service.History(workspace.Id, null, null, null, CancellationToken.None);
        store.Verify(x => x.SaveMessages(workspace.Id, It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task History_DoesNotKeepWhatTheServerAsksTheAiInAFork()
    {
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text == "one" ? Slow(release.Task, "first reply") : [new PromptMessageEvent { Text = "reply to " + prompt.Text }]);
        await service.Prompt(workspace.Id, "one", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);
        await service.Prompt(workspace.Id, "two", CancellationToken.None);
        release.SetResult();
        await Until(() => !service.IsBusy(workspace.Id));
        await service.Ask(workspace.Id, "write a message", CancellationToken.None);

        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);

        Assert.Equal(["one", "two", "first reply"], history.Messages.Select(message => message.Text).ToList());
    }

    [Fact]
    public async Task History_WithoutAConversationIsEmptyAndANonsenseCursorIsRefused()
    {
        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);

        Assert.Empty(history.Messages);
        Assert.Null(history.Older);
        Assert.Empty(prompter.Sessions);
        await Assert.ThrowsAsync<RequestException>(() => service.History(workspace.Id, "nonsense", null, null, CancellationToken.None));
    }

    private IEnumerable<PromptEvent> Failing(Task gate)
    {
        gate.GetAwaiter().GetResult();
        return [Failure(PromptFailureKind.Unknown, "boom")];
    }

    private IEnumerable<PromptEvent> Slow(Task gate, string text)
    {
        gate.GetAwaiter().GetResult();
        return [new PromptMessageEvent { Text = text }];
    }

    [Fact]
    public async Task Ask_AnswersInAForkWithoutTouchingTheConversationOrTheWorkingState()
    {
        prompter.OnCreate = session => session.Reply("Fix the timeout");

        string answer = await service.Ask(workspace.Id, "write a message", CancellationToken.None);

        Assert.Equal("Fix the timeout", answer);
        Assert.False(service.IsBusy(workspace.Id));
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
        Assert.Empty(Session.Prompts);
        Assert.Empty(Events(RemoteEventKind.MessageAdded));
    }

    [Fact]
    public async Task Ask_RefusesAnEmptyQuestionAndReportsAFailingAi()
    {
        prompter.OnCreate = session => session.Fail(new PromptException(PromptFailureKind.Authentication, "no key"));

        await Assert.ThrowsAsync<RequestException>(() => service.Ask(workspace.Id, " ", CancellationToken.None));

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Ask(workspace.Id, "write a message", CancellationToken.None));
        Assert.Contains("no key", exception.Message);
    }

    // The workspace manager keeps what the last work was chosen to run with.
    private void KeepLastRuns()
    {
        workspaces.Setup(x => x.GetLastRun(workspace.Id)).Returns(() => lastRun);
        workspaces.Setup(x => x.SetLastRun(workspace.Id, It.IsAny<RunChoice?>(), It.IsAny<CancellationToken>())).Callback<Guid, RunChoice?, CancellationToken>((_, run, _) => lastRun = run).Returns(Task.CompletedTask);
    }

    private (string?, string?, string?) Ran(int prompt) => (Session.Prompts[prompt].Model.Name, Session.Prompts[prompt].Model.Version, Session.Prompts[prompt].Effort.Level);

    [Fact]
    public async Task Prompt_RunsWithWhatWasChosenForItAndTheNextWithWhatTheWorkspaceIsSetToWhichStaysAsItIs()
    {
        KeepLastRuns();
        await service.SetSettings(workspace.Id, new WorkspaceSettings { Model = "opus", ModelVersion = "5.5", Effort = "high" }, CancellationToken.None);
        RunChoice set = new() { Model = "opus", Version = "5.5", Effort = "high" };

        await service.Prompt(workspace.Id, "one\nRun with capability: Max\nRun with effort: Low", CancellationToken.None);
        Assert.Equal(set, Session.Configuration.Choice);
        await Settled();

        Assert.Equal(new RunChoice { Model = "fable", Effort = "low" }, lastRun);
        WorkspaceSettings after = await service.GetSettings(workspace.Id, CancellationToken.None);
        Assert.Equal(set, new RunChoice { Model = after.Model, Version = after.ModelVersion, Effort = after.Effort });

        await service.Prompt(workspace.Id, "two", CancellationToken.None);
        await Settled();

        Assert.Equal([("fable", null, "low"), ("opus", "5.5", "high")], [Ran(0), Ran(1)]);
        Assert.Null(lastRun);
        workspaces.Verify(x => x.ForgetOwnRun(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Prompt_ThatJoinsWorkLeavesWhatItRunsWith()
    {
        KeepLastRuns();
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(prompt => prompt.Text.StartsWith("one", StringComparison.Ordinal) ? Slow(release.Task, "first reply") : [new PromptMessageEvent { Text = "reply" }]);
        await service.Prompt(workspace.Id, "one\nRun with effort: low", CancellationToken.None);
        await Until(() => Session.Prompts.Count == 1);

        await service.Prompt(workspace.Id, "two\nRun with model: fable", CancellationToken.None);
        await Until(() => Session.Prompts[0].Steered.Count == 1);

        Assert.Equal(("sonnet", null, "low"), Ran(0));
        Assert.Equal(new RunChoice { Effort = "low" }, lastRun);
        release.SetResult();
        await Settled();
        Assert.Single(Session.Prompts);
    }

    [Fact]
    public async Task KeepRun_LetsAServerPromptGoOnWithWhatTheWorkItContinuesRanWithAlsoAfterARestart()
    {
        KeepLastRuns();
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptMessageEvent { Text = "ok" }]);
        await service.Prompt(workspace.Id, "one\nRun with model: haiku\nRun with effort: max", CancellationToken.None);
        await Settled();

        service.KeepRun(workspace.Id, "pause");
        await service.Prompt(workspace.Id, "pause", CancellationToken.None);
        await Settled();
        await service.Close();
        Restart().KeepRun(workspace.Id, "go on");
        await service.Prompt(workspace.Id, "go on", CancellationToken.None);
        await Settled();
        // Said for one prompt only.
        await service.Prompt(workspace.Id, "go on", CancellationToken.None);
        await Settled();

        Assert.Equal([("haiku", null, "max"), ("haiku", null, "max"), ("haiku", null, "max"), ("sonnet", null, "high")], Enumerable.Range(0, 4).Select(Ran));
    }

    [Fact]
    public async Task KeepRun_GivesWayToAChoiceOfThePromptItself()
    {
        KeepLastRuns();
        await service.Prompt(workspace.Id, "one\nRun with model: haiku", CancellationToken.None);
        await Settled();
        string text = "go on\nRun with effort: max";

        service.KeepRun(workspace.Id, text);
        await service.Prompt(workspace.Id, text, CancellationToken.None);
        await Settled();

        Assert.Equal(("sonnet", null, "max"), Ran(1));
        Assert.Equal(new RunChoice { Effort = "max" }, lastRun);
    }

    [Fact]
    public async Task SetSettings_ForgetsWhatTheLastWorkRanWithSoWhatGoesOnWithItRunsWithTheSettings()
    {
        KeepLastRuns();
        await service.Prompt(workspace.Id, "one\nRun with model: haiku", CancellationToken.None);
        await Settled();
        await service.SetSettings(workspace.Id, new WorkspaceSettings { Model = "opus", Effort = "low" }, CancellationToken.None);

        service.KeepRun(workspace.Id, "go on");
        await service.Prompt(workspace.Id, "go on", CancellationToken.None);
        await Settled();

        Assert.Equal(("opus", null, "low"), Ran(1));
    }

    [Fact]
    public async Task WhatAnEarlierReleaseKeptAsTheSessionsOwnRunIsPutBackAndWhatTheSessionWasSetToIsTheLastRun()
    {
        KeepLastRuns();
        IPromptSession existing = Existing();
        existing.Configuration.Run(new() { Model = "haiku", Effort = "low" });
        await existing.DisposeAsync();
        Use(workspace with { SessionId = existing.Id });
        RunChoice? own = new() { Capability = "Max", Effort = "max" };
        workspaces.Setup(x => x.GetOwnRun(workspace.Id)).Returns(() => own);
        workspaces.Setup(x => x.ForgetOwnRun(workspace.Id, It.IsAny<CancellationToken>())).Callback(() => own = null).Returns(Task.CompletedTask);

        WorkspaceSettings settings = await service.GetSettings(workspace.Id, CancellationToken.None);

        Assert.Equal(("fable", "max"), (settings.Model, settings.Effort));
        Assert.Equal(new RunChoice { Model = "haiku", Effort = "low" }, lastRun);
        Assert.Null(own);

        service.KeepRun(workspace.Id, "resume unfinished work");
        await service.Prompt(workspace.Id, "resume unfinished work", CancellationToken.None);
        await Settled();
        await service.Prompt(workspace.Id, "next", CancellationToken.None);
        await Settled();

        Assert.Equal([("haiku", null, "low"), ("fable", null, "max")], [Ran(0), Ran(1)]);
    }

    // A session that began work by itself in the meantime, which cannot run on another model any more.
    private void Busy(PromptFailureKind kind)
    {
        FakePromptSession kept = new();
        Mock<IPromptSession> session = new();
        session.Setup(x => x.Id).Returns("busy");
        session.Setup(x => x.State).Returns(PromptSessionState.Waiting);
        session.Setup(x => x.Configuration).Returns(kept.Configuration);
        session.Setup(x => x.Transient).Returns(kept.Transient);
        session.Setup(x => x.Watch(It.IsAny<Action<PromptEvent>>())).Returns(Mock.Of<IDisposable>());
        session.Setup(x => x.Send(It.IsAny<string>(), It.IsAny<PromptSendOptions?>(), It.IsAny<CancellationToken>())).Returns((string _, PromptSendOptions? options, CancellationToken _) =>
        {
            sends.Add(options!);
            return options!.Model is null && options.Effort is null ? Task.CompletedTask : Task.FromException(new PromptException(kind, "The session works."));
        });
        host.Mock.Setup(x => x.OpenSession(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<AiService>(), It.IsAny<PromptSessionOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(new PromptOpened { Session = session.Object, IsNew = false });
    }

    [Theory]
    [InlineData("Run with model: haiku")]
    [InlineData("Run with effort: low")]
    public async Task Prompt_WhoseChoiceComesTooLateForTheWorkUnderWayIsSentWithoutIt(string choice)
    {
        Busy(PromptFailureKind.WrongState);

        await service.Prompt(workspace.Id, $"go\n{choice}", CancellationToken.None);

        Assert.Equal(2, sends.Count);
        Assert.Equal((null, null), (sends[1].Model, sends[1].Effort));
        Assert.Equal([$"go\n{choice}"], Messages(MessageRole.User));
    }

    [Fact]
    public async Task Prompt_RefusedForAnythingElseIsNotSentAgain()
    {
        Busy(PromptFailureKind.Unsupported);

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => service.Prompt(workspace.Id, "go\nRun with model: haiku", CancellationToken.None));

        Assert.Equal(PromptFailureKind.Unsupported, refused.Kind);
        Assert.Single(sends);
        Assert.Equal(WorkspaceState.Ready, activity.Get(workspace.Id));
    }

    [Fact]
    public async Task Model_SaysWhatRunsNowAndWhatTheNextWorkWillRun()
    {
        KeepLastRuns();
        TaskCompletionSource release = new();
        prompter.OnCreate = session => session.ReplyWith(_ => Slow(release.Task, "done"));
        await service.SetSettings(workspace.Id, new WorkspaceSettings { Model = "opus" }, CancellationToken.None);
        Assert.Equal("opus", await service.Model(workspace.Id, false, CancellationToken.None));

        await service.Prompt(workspace.Id, "go\nRun with model: haiku", CancellationToken.None);

        Assert.Equal("haiku", await service.Model(workspace.Id, false, CancellationToken.None));
        Assert.Equal("opus", await service.Model(workspace.Id, true, CancellationToken.None));
        release.SetResult();
        await Settled();
    }

    private IEnumerable<PromptEvent> InLine(ManualResetEventSlim moved, ManualResetEventSlim begun)
    {
        yield return new PromptWaitingEvent { Ahead = 2 };
        yield return new PromptWaitingEvent { Ahead = 2 };
        Assert.True(moved.Wait(TimeSpan.FromSeconds(10)));
        yield return new PromptWaitingEvent { Ahead = 0 };
        Assert.True(begun.Wait(TimeSpan.FromSeconds(10)));
        yield return new PromptMessageEvent { Text = "done" };
    }

    private List<int?> Line() => [.. Events(RemoteEventKind.QueueChanged).Select(remoteEvent => remoteEvent.Queue?.Position)];

    [Fact]
    public async Task WorkThatWaitsForTheLocalAiCountsAsWorkingAndTellsItsPlaceUntilItBegins()
    {
        using ManualResetEventSlim moved = new();
        using ManualResetEventSlim begun = new();
        prompter.OnCreate = session => session.ReplyWith(_ => InLine(moved, begun));
        Assert.Null(service.Waiting(workspace.Id));

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => service.Waiting(workspace.Id) is not null);

        Assert.Equal(3, service.Waiting(workspace.Id)?.Position);
        Assert.Equal((true, WorkspaceState.Working), (service.IsBusy(workspace.Id), activity.Get(workspace.Id)));
        moved.Set();
        await Until(() => service.Waiting(workspace.Id)?.Position == 1);
        begun.Set();
        await Settled();

        Assert.Null(service.Waiting(workspace.Id));
        Assert.Equal([3, 1, null], Line());
        Assert.All(Events(RemoteEventKind.QueueChanged), remoteEvent => Assert.Equal(workspace.Id, remoteEvent.WorkspaceId));
        Assert.Equal(["done"], Messages(MessageRole.Assistant));
    }

    [Fact]
    public async Task Interrupt_TakesWaitingWorkOutOfTheLine()
    {
        using ManualResetEventSlim held = new();
        prompter.OnCreate = session => session.ReplyWith(_ => InLine(held, held));
        await service.Prompt(workspace.Id, "wait", CancellationToken.None);
        await Until(() => service.Waiting(workspace.Id) is not null);

        Task stopping = service.Interrupt(workspace.Id);
        held.Set();
        await stopping;

        Assert.Null(service.Waiting(workspace.Id));
        Assert.Null(Line()[^1]);
        Assert.Equal((false, WorkspaceState.Ready), (service.IsBusy(workspace.Id), activity.Get(workspace.Id)));
        Assert.Empty(Events(RemoteEventKind.Failed));
    }

    [Theory]
    [InlineData(PromptFailureKind.UsageLimit)]
    [InlineData(PromptFailureKind.ContextFull)]
    public async Task Prompt_TellsWhatKindOfFailureEndedTheWork(PromptFailureKind kind)
    {
        Mock<IWorkCompletion> completion = new();
        service = Completing(completion.Object);
        prompter.OnCreate = session => session.ReplyWith(_ => [Failure(kind, "boom")]);

        await service.Prompt(workspace.Id, "go", CancellationToken.None);
        await Until(() => !service.IsBusy(workspace.Id) && activity.Get(workspace.Id) == WorkspaceState.Ready);

        completion.Verify(x => x.Complete(workspace.Id, It.Is<WorkResult>(result => result.Failed && result.Kind == kind && result.Error == "boom")), Times.Once);
    }

    [Fact]
    public async Task Prompt_WithAModelRunsItsLatestVersionAndWithOnlyAVersionKeepsTheModel()
    {
        KeepLastRuns();
        await service.SetSettings(workspace.Id, new WorkspaceSettings { Model = "opus", ModelVersion = "5.5", Effort = "high" }, CancellationToken.None);

        await service.Prompt(workspace.Id, "one\nRun with model: sonnet", CancellationToken.None);
        await Settled();
        await service.Prompt(workspace.Id, "two\nRun with version: 5.1", CancellationToken.None);
        await Settled();
        await service.Prompt(workspace.Id, "three", CancellationToken.None);
        await Settled();

        Assert.Equal([("sonnet", null, "high"), ("opus", "5.1", "high"), ("opus", "5.5", "high")], Session.Prompts.Select(prompt => (prompt.Model.Name, prompt.Model.Version, prompt.Effort.Level)));
    }

    [Theory]
    [InlineData("Max", "fable")]
    [InlineData("Fast", "haiku")]
    public async Task ASessionOfAnEarlierReleaseKeepsRunningWhatItsCapabilityStoodFor(string capability, string model)
    {
        prompter.OnCreate = session =>
        {
            session.Configuration.Model = Enum.Parse<PromptCapability>(capability);
            session.Configuration.Effort = PromptEffort.Low;
        };

        WorkspaceSettings settings = await service.GetSettings(workspace.Id, CancellationToken.None);

        Assert.Equal((model, "low"), (settings.Model, settings.Effort));
    }

    [Fact]
    public async Task ThatAModelMovedToANewerVersionIsSaidInTheChat()
    {
        prompter.OnCreate = session => session.ReplyWith(_ => [new PromptNoticeEvent { Text = "Opus now runs version 5.7, up from 5.6.", IsModelChange = true }, new PromptMessageEvent { Text = "done" }]);

        await service.Prompt(workspace.Id, "hello", CancellationToken.None);
        await Settled();

        ChatHistory history = await service.History(workspace.Id, null, null, null, CancellationToken.None);
        ChatMessage notice = Assert.Single(history.Messages, message => message.IsNotice);
        Assert.Equal(("Opus now runs version 5.7, up from 5.6.", false), (notice.Text, notice.IsWork));
    }
}
