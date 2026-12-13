namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PromptCombinerViewModelTests
{
    public PromptCombinerViewModelTests()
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

    private string[] Chosen(PromptCombinerViewModel combiner) => [.. combiner.Rows.Where(row => row.IsSelected).Select(row => row.Name), .. combiner.IsCustomSelected ? [combiner.CustomPrompt] : Array.Empty<string>()];

    private async Task<PromptCombinerViewModel> Opened(WorkspaceViewModel view)
    {
        await view.PromptCombiner.Open();
        return view.PromptCombiner;
    }

    private async Task Continue(WorkspaceViewModel view)
    {
        view.PromptCombiner.ConfirmCommand.Execute(null);
        await Until(() => view.SendOptions.IsOpen);
    }

    [Fact]
    public async Task Open_ListsTheOfferedPromptsWithNothingChosenAndOffersToContinueOnlyOnceSomethingIs()
    {
        WorkspaceViewModel view = await Started();

        PromptCombinerViewModel combiner = await Opened(view);

        Assert.True(combiner.IsOpen);
        Assert.Equal([("Ship", false), ("Docs", false)], combiner.Rows.Select(row => (row.Name, row.IsSelected)));
        Assert.False(combiner.ConfirmCommand.CanExecute(null));

        combiner.IsCustomSelected = true;
        combiner.CustomPrompt = "   ";
        Assert.False(combiner.ConfirmCommand.CanExecute(null));

        combiner.CustomPrompt = "and test it";
        Assert.True(combiner.ConfirmCommand.CanExecute(null));

        combiner.IsCustomSelected = false;
        Assert.False(combiner.ConfirmCommand.CanExecute(null));

        combiner.Rows[1].IsSelected = true;
        Assert.True(combiner.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task Confirm_CombinesInTheListedOrderWithTheCustomPromptLastAndOpensSendOptionsThoughTheChatCouldTakeItAtOnce()
    {
        WorkspaceViewModel view = await Started();
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.IsCustomSelected = true;
        combiner.CustomPrompt = " and test it \n";
        combiner.Rows[1].IsSelected = true;
        combiner.Rows[0].IsSelected = true;

        await Continue(view);

        Assert.Equal((false, "Ship + Docs + Custom", true), (combiner.IsOpen, string.Join(" + ", view.SendOptions.PromptLabels.Select(label => label.Title)), view.SendOptions.IsSend));
        Assert.Empty(sent);

        view.SendOptions.ConfirmCommand.Execute(null);
        await Until(() => sent.Count == 1);

        Assert.Equal("ship it\n\nwrite the docs\n\nand test it", sent[0]);
        Assert.Equal(string.Empty, view.Chat.Input);
        await Until(() => Chosen(combiner).Length == 0 && combiner.CustomPrompt.Length == 0);
    }

    [Fact]
    public async Task Confirm_OpensSendOptionsAlsoForOnePromptAlone()
    {
        WorkspaceViewModel view = await Started();
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.Rows[1].IsSelected = true;

        await Continue(view);

        Assert.Equal("Docs", string.Join(" + ", view.SendOptions.PromptLabels.Select(label => label.Title)));
        Assert.Empty(sent);
    }

    [Fact]
    public async Task WhatWasChosenAndTypedStaysWhenTheListingOrSendOptionsIsLeft()
    {
        WorkspaceViewModel view = await Started();
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.Rows[0].IsSelected = true;
        combiner.IsCustomSelected = true;
        combiner.CustomPrompt = "and test it";

        combiner.CancelCommand.Execute(null);
        Assert.False(combiner.IsOpen);
        await Opened(view);
        Assert.Equal(["Ship", "and test it"], Chosen(combiner));

        await Continue(view);
        view.SendOptions.CancelCommand.Execute(null);
        await Opened(view);

        Assert.Equal(["Ship", "and test it"], Chosen(combiner));
        Assert.Empty(sent);
    }

    [Fact]
    public async Task Open_ReadsThePromptsAnewKeepingWhatWasChosenAlsoThroughAReadThatFails()
    {
        WorkspaceViewModel view = await Started();
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.Rows[1].IsSelected = true;
        combiner.CancelCommand.Execute(null);

        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("down"));
        await Opened(view);

        Assert.Equal(("The saved prompts could not be read: down", 0, false), (combiner.Picker.Error, combiner.Rows.Count, combiner.ConfirmCommand.CanExecute(null)));

        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([docs with { Prompt = "write better docs" }, ship]);
        await Opened(view);

        Assert.Equal([("Docs", true), ("Ship", false)], combiner.Rows.Select(row => (row.Name, row.IsSelected)));
        await Continue(view);
        view.SendOptions.ConfirmCommand.Execute(null);
        await Until(() => sent.Count == 1);
        Assert.Equal("write better docs", sent[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Next_QueuesTheCombinationWhichIsForgottenOnlyOnceTheServerHasIt(bool refused)
    {
        WorkspaceViewModel view = await Started();
        List<(string Text, bool Commit)> queued = [];
        connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), null, It.IsAny<CancellationToken>()))
            .Returns((Guid _, InputOptions input, Guid? _, CancellationToken _) =>
            {
                queued.Add((input.Text, input.AutoCommit));
                return refused ? Task.FromException<IReadOnlyList<SavedInput>>(new RemoteException("The queue is full.")) : Task.FromResult<IReadOnlyList<SavedInput>>([]);
            });
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.Rows[0].IsSelected = true;
        combiner.Rows[1].IsSelected = true;
        await Continue(view);

        view.SendOptions.IsQueue = true;
        view.SendOptions.ConfirmCommand.Execute(null);
        await Until(() => queued.Count == 1 && (!refused || view.Chat.Error is not null));
        await Task.Delay(20);

        Assert.Equal(("ship it\n\nwrite the docs", true), queued[0]);
        Assert.Equal(refused ? ["Ship", "Docs"] : [], Chosen(combiner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PastAUsageLimit_TheCombinationIsForgottenOnlyOnceItIsSentAnyway(bool anyway)
    {
        WorkspaceViewModel view = await Started();
        LimitPause pause = new() { Window = "5 hours", PercentUsed = 99, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow };
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("Over the limit.", pause));
        List<string> pushed = [];
        connection.Setup(x => x.PromptOverLimit(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, text, _) => pushed.Add(text)).Returns(Task.CompletedTask);
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.Rows[0].IsSelected = true;
        combiner.Rows[1].IsSelected = true;
        await Continue(view);
        view.SendOptions.ConfirmCommand.Execute(null);
        await Until(() => view.Chat.IsAskingOverLimit);
        Assert.Equal(["Ship", "Docs"], Chosen(combiner));

        (anyway ? view.Chat.ConfirmOverLimitCommand : view.Chat.CancelOverLimitCommand).Execute(null);
        await Until(() => !view.Chat.IsAskingOverLimit && (!anyway || pushed.Count == 1));
        await Task.Delay(20);

        Assert.Equal(anyway ? [] : ["Ship", "Docs"], Chosen(combiner));
    }

    [Fact]
    public async Task Repeat_LoopsTheCombinationAndForgetsIt()
    {
        WorkspaceViewModel view = await Started();
        List<string> looped = [];
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Callback<Guid, LoopSettings, CancellationToken>((_, settings, _) => looped.Add(settings.Prompt));
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.Rows[0].IsSelected = true;
        combiner.IsCustomSelected = true;
        combiner.CustomPrompt = "and test it";
        await Continue(view);

        view.SendOptions.IsRepeat = true;
        view.SendOptions.ConfirmCommand.Execute(null);
        await Until(() => looped.Count == 1 && !view.SendOptions.IsOpen);

        Assert.Equal("ship it\n\nand test it", looped[0]);
        await Until(() => Chosen(combiner).Length == 0);
    }

    [Fact]
    public async Task WhatIsChosenWhileTheCombinationIsStillOnItsWayIsKept()
    {
        WorkspaceViewModel view = await Started();
        TaskCompletionSource answer = new();
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(answer.Task);
        PromptCombinerViewModel combiner = await Opened(view);
        combiner.Rows[0].IsSelected = true;
        await Continue(view);
        view.SendOptions.ConfirmCommand.Execute(null);

        await Opened(view);
        combiner.Rows[1].IsSelected = true;
        answer.SetResult();
        await Task.Delay(30);

        Assert.Equal(["Ship", "Docs"], Chosen(combiner));
    }

    [Fact]
    public async Task InADelegatedWorkspaceItCannotBeOpenedAndOneThatIsOpenCloses()
    {
        WorkspaceViewModel view = await Started();
        PromptCombinerViewModel combiner = await Opened(view);
        Assert.True(combiner.OpenCommand.CanExecute(null));

        view.Delegation = new WorkspaceDelegation { WorkspaceId = workspace.Id, From = "laptop", Title = "t" };

        Assert.False(combiner.IsOpen);
        Assert.False(combiner.OpenCommand.CanExecute(null));
    }
}
