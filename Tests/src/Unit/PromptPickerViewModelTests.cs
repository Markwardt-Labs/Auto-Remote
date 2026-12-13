namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PromptPickerViewModelTests
{
    public PromptPickerViewModelTests()
    {
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(workspace.Id, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => offered);
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetSwarm(It.IsAny<CancellationToken>())).ReturnsAsync(new SwarmStatus { Server = new SwarmServer(), Peers = [] });
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, text, _) => sent.Add(text)).Returns(Task.CompletedTask);
    }

    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly List<string> sent = [];

    private readonly SavedPrompt ship = new() { Id = Guid.NewGuid(), Name = "Ship", Prompt = "ship it" };

    private readonly SavedPrompt docs = new() { Id = Guid.NewGuid(), Name = "Docs", Prompt = "write the docs" };

    private IReadOnlyList<SavedPrompt> offered = [];

    private async Task<WorkspaceViewModel> Started()
    {
        offered = [ship, docs];
        WorkspaceViewModel view = new(connection.Object, workspace);
        await view.Start();
        await Task.Delay(20);
        return view;
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Load_ReadsTheOfferedPromptsAnewEachTimeKeepingThoseReadBeforeMeanwhile()
    {
        WorkspaceViewModel view = await Started();
        PromptPickerViewModel picker = view.PromptPicker;
        TaskCompletionSource<IReadOnlyList<SavedPrompt>> slow = new();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).Returns(slow.Task);

        picker.LoadCommand.Execute(null);

        Assert.Equal((true, 0), (picker.IsLoading, picker.Prompts.Count));
        slow.SetResult([ship, docs]);
        await Until(() => picker.Prompts.Count == 2);
        Assert.False(picker.IsLoading);

        TaskCompletionSource<IReadOnlyList<SavedPrompt>> again = new();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).Returns(again.Task);
        picker.LoadCommand.Execute(null);

        Assert.Equal((false, 2), (picker.IsLoading, picker.Prompts.Count));
        again.SetResult([docs]);
        await Until(() => picker.Prompts.Count == 1);
        Assert.Equal([docs], picker.Prompts);
    }

    [Fact]
    public async Task Load_SaysWhenThereAreNoneAndWhenTheyCannotBeReadWithoutLeavingOldOnesToChoose()
    {
        WorkspaceViewModel view = await Started();
        PromptPickerViewModel picker = view.PromptPicker;
        await picker.Load();

        offered = [];
        await picker.Load();
        Assert.Equal((false, false, 0), (picker.IsLoading, picker.HasError, picker.Prompts.Count));

        offered = [ship];
        await picker.Load();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("down"));
        await picker.Load();

        Assert.Equal(("The saved prompts could not be read: down", 0), (picker.Error, picker.Prompts.Count));
    }

    [Fact]
    public async Task Load_OnlyTheLatestReadCounts()
    {
        WorkspaceViewModel view = await Started();
        PromptPickerViewModel picker = view.PromptPicker;
        TaskCompletionSource<IReadOnlyList<SavedPrompt>> first = new();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).Returns(first.Task);
        Task older = picker.Load();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([docs]);

        await picker.Load();
        first.SetResult([ship]);
        await older;

        Assert.Equal([docs], picker.Prompts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Choose_SendsThePromptAtOnceAlsoIntoWorkUnderWayWithoutTouchingTheMessageBoxOrTurningOnACommit(bool working)
    {
        WorkspaceViewModel view = await Started();
        int picked = 0;
        view.PromptPicker.Picked += () => picked++;

        if (working)
        {
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });
        }

        view.PromptPicker.ChooseCommand.Execute(docs);
        await Until(() => sent.Count == 1);

        Assert.Equal(("write the docs", 1, string.Empty, false), (sent[0], picked, view.Chat.Input, view.SendOptions.IsOpen));
        connection.Verify(x => x.PromptWithCommit(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        connection.Verify(x => x.UploadAttachment(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(WorkspaceState.Managing)]
    [InlineData(WorkspaceState.Canceling)]
    public async Task Choose_OpensSendOptionsForThePromptWhileTheChatTakesNothingAtOnceAsTheSendButtonDoes(WorkspaceState state)
    {
        WorkspaceViewModel view = await Started();
        // The client learns from the git status that the server does git work.
        if (state == WorkspaceState.Managing)
        {
            connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main", Busy = true });
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.GitChanged, WorkspaceId = workspace.Id });
        }
        else
        {
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = workspace.Id, State = state });
        }

        await Until(() => view.State == state);
        view.PromptPicker.ChooseCommand.Execute(docs);
        await Until(() => view.SendOptions.IsOpen);

        Assert.Equal(("Docs", false, true), (string.Join(" + ", view.SendOptions.PromptLabels.Select(label => label.Title)), view.SendOptions.IsSend, view.SendOptions.IsQueue));
        Assert.Empty(sent);
        Assert.True(view.ShowPromptsButton);
    }

    [Fact]
    public async Task Options_OpenSendOptionsForThePromptAndSendNothing()
    {
        WorkspaceViewModel view = await Started();
        int picked = 0;
        view.PromptPicker.Picked += () => picked++;

        view.PromptPicker.OptionsCommand.Execute(ship);
        await Until(() => view.SendOptions.IsOpen);

        Assert.Equal(("Ship", true, 1), (string.Join(" + ", view.SendOptions.PromptLabels.Select(label => label.Title)), view.SendOptions.IsSend, picked));
        Assert.Empty(sent);
    }

    [Fact]
    public async Task Choose_ReportsWhatTheServerRefusesWithoutPuttingThePromptInTheMessageBox()
    {
        WorkspaceViewModel view = await Started();
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("A script is running."));

        view.PromptPicker.ChooseCommand.Execute(docs);
        await Until(() => view.Chat.Error is not null);

        Assert.Equal(("A script is running.", string.Empty), (view.Chat.Error, view.Chat.Input));
    }

    [Fact]
    public async Task InADelegatedWorkspaceNothingIsOfferedOrSent()
    {
        WorkspaceViewModel view = await Started();

        view.Delegation = new WorkspaceDelegation { WorkspaceId = workspace.Id, From = "laptop", Title = "t" };
        view.PromptPicker.ChooseCommand.Execute(docs);
        await Task.Delay(30);

        Assert.False(view.ShowPromptsButton);
        Assert.Empty(sent);
    }
}
