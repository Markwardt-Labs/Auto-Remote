namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class QueuedWorkViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Guid workspaceId = Guid.NewGuid();

    private readonly ChatViewModel chat;

    public QueuedWorkViewModelTests()
    {
        connection.Setup(x => x.GetSavedInputs(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(workspaceId, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        chat = new ChatViewModel(connection.Object, workspaceId);
    }

    private void Queue(QueueStatus? status) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = workspaceId, Queue = status });

    [Fact]
    public async Task Start_ShowsTheWorkAlreadyWaitingAndTheEventsKeepItCurrent()
    {
        connection.Setup(x => x.GetQueuedWork(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new QueueStatus { Position = 2 });

        await chat.Start();

        Assert.Equal((true, true, false), (chat.IsQueued, chat.HasStatusLine, chat.HasStatusButtons));
        Assert.Equal("Waiting for Local AI, position 2", chat.StatusText);

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.AgendaChanged, WorkspaceId = workspaceId, Agenda = new Agenda { Status = "Waiting for Local AI, position 1 · 2 up next" } });

        Assert.Equal("Waiting for Local AI, position 1 · 2 up next", chat.StatusText);

        Queue(null);
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.AgendaChanged, WorkspaceId = workspaceId, Agenda = new Agenda() });

        Assert.Equal((false, false, false), (chat.IsQueued, chat.HasStatusLine, chat.HasStatusButtons));
        Assert.Equal(string.Empty, chat.StatusText);
    }

    [Fact]
    public async Task APromptThatWaits_StaysInTheConversationAndItsPlaceInTheLineIsKeptCurrent()
    {
        await chat.Start();
        chat.Input = "do it";
        chat.SendCommand.Execute(null);
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspaceId, Message = new ChatMessage { Role = MessageRole.User, Text = "do it", Time = DateTimeOffset.UtcNow } });
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspaceId, Working = true });

        Queue(new QueueStatus { Position = 3 });
        Assert.Equal(("Waiting for Local AI, position 3", true), (chat.StatusText, chat.IsAiWorking));

        Queue(new QueueStatus { Position = 1 });
        Assert.Equal("Waiting for Local AI, position 1", chat.StatusText);

        Queue(null);
        Assert.Equal((false, true), (chat.HasStatusLine, chat.IsAiWorking));
        Assert.Equal("do it", Assert.Single(chat.Messages).Text);
    }

    [Fact]
    public async Task TheDrawerNotesWhichWorkspacesWaitForTheLocalAi()
    {
        WorkspaceInfo first = new() { Id = Guid.NewGuid(), Folder = "/work/a" };
        WorkspaceInfo second = new() { Id = Guid.NewGuid(), Folder = "/work/b" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [first, second], Queued = [second.Id] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        HomeViewModel home = new(connection.Object);
        await home.Start();

        Assert.Equal(["/work/a", "Waiting for Local AI - /work/b"], home.Entries.Select(entry => entry.Detail).Order());

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = first.Id, Queue = new QueueStatus { Position = 1 } });
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = second.Id });

        Assert.Equal(["/work/b", "Waiting for Local AI - /work/a"], home.Entries.Select(entry => entry.Detail).Order());
    }

    [Fact]
    public async Task TheSessionsSayThatTheirWorkWaitsAlthoughItCountsAsWorking()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/a" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace], Busy = [workspace.Id], Queued = [workspace.Id] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        HomeViewModel home = new(connection.Object);
        await home.Start();

        Assert.Equal("Waiting for Local AI", Assert.Single(home.Sessions.Entries).Status);
        Assert.True(Assert.Single(home.Running).IsQueued);

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = workspace.Id });

        Assert.Equal("Working", Assert.Single(home.Sessions.Entries).Status);
    }

    [Fact]
    public async Task TheEnvironmentScreenSendsTheMode()
    {
        List<AiEnvironment> saved = [];
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment());
        connection.Setup(x => x.SetAiEnvironment(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>())).ReturnsAsync((AiEnvironment given, CancellationToken _) =>
        {
            saved.Add(given);
            return given;
        });
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });
        EnvironmentViewModel model = new(connection.Object);
        await model.Load();

        Assert.Equal(LocalWorkMode.Yield, model.SelectedWorkMode.Value);

        model.SelectedWorkMode = model.WorkModes[1];
        model.CloseCommand.Execute(null);

        Assert.Equal(LocalWorkMode.Simultaneous, saved.Single().LocalWorkMode);
    }
}
