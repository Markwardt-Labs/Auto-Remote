namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SendOptionsViewModelTests
{
    public SendOptionsViewModelTests()
    {
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(workspace.Id, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main" });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetSwarm(It.IsAny<CancellationToken>())).ReturnsAsync(() => swarm);
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private SwarmStatus swarm = new() { Server = new SwarmServer(), Peers = [Peer("a", "box", true), Peer("b", "listener", false)] };

    private static SwarmPeer Peer(string id, string name, bool sends) => new() { Id = id, Name = name, Fingerprint = "f", Mode = SwarmMode.Direct, SendWork = sends };

    private async Task<WorkspaceViewModel> Started()
    {
        WorkspaceViewModel view = new(connection.Object, workspace);
        await view.Start();
        await Task.Delay(20);
        return view;
    }

    private async Task<(WorkspaceViewModel View, SendOptionsViewModel Options)> Opened(string typed = "do it")
    {
        WorkspaceViewModel view = await Started();
        view.Chat.Input = typed;
        await view.SendOptions.Open();
        return (view, view.SendOptions);
    }

    private void Confirm(SendOptionsViewModel options) => options.ConfirmCommand.Execute(null);

    private void Server(WorkspaceState state) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = workspace.Id, State = state });

    // What is stored from here on, in the queue or as a draft, in place of the given entry.
    private List<InputOptions> Stored(bool queue, Guid? replaced)
    {
        List<InputOptions> stored = [];

        if (queue)
        {
            connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), replaced, It.IsAny<CancellationToken>())).Callback((Guid _, InputOptions input, Guid? _, CancellationToken _) => stored.Add(input)).ReturnsAsync([]);
        }
        else
        {
            connection.Setup(x => x.SaveInput(workspace.Id, It.IsAny<InputOptions>(), replaced, It.IsAny<CancellationToken>())).Callback((Guid _, InputOptions input, Guid? _, CancellationToken _) => stored.Add(input)).ReturnsAsync([]);
        }

        return stored;
    }

    private void Tell(params SavedInput[] inputs) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.SavedInputsChanged, WorkspaceId = workspace.Id, SavedInputs = inputs });

    private SavedInput Input(string text, bool queued = false) => new() { Id = Guid.NewGuid(), Text = text, Time = DateTimeOffset.UtcNow, IsQueued = queued };

    private async Task<(WorkspaceViewModel View, SendOptionsViewModel Options)> OpenedStored(SavedInput input)
    {
        WorkspaceViewModel view = await Started();
        Tell(input);
        view.OpenStoredCommand.Execute(input);
        await Task.Delay(20);
        return (view, view.SendOptions);
    }

    private void VerifyDiscarded(SavedInput input, Times times) => connection.Verify(x => x.DiscardSavedInput(workspace.Id, input.Id, It.IsAny<CancellationToken>()), times);

    // The client learns from the git status that the server does git work.
    private async Task GitWorks(WorkspaceViewModel view)
    {
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main", Busy = true });
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.GitChanged, WorkspaceId = workspace.Id });

        for (int attempt = 0; attempt < 500 && view.State != WorkspaceState.Managing; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(WorkspaceState.Managing, view.State);
    }

    [Fact]
    public async Task ItOpensOnSendingOnceKeepingTheChangesAndNamesWhatItSubmits()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened(" do it ");

        Assert.Equal((true, true, true, true, "Send"), (options.IsOpen, options.IsSend, options.IsOnce, options.KeepsChanges, options.ConfirmText));
        Assert.Equal("Custom", string.Join(" + ", options.PromptLabels.Select(label => label.Title)));
        Assert.Equal((true, false, false, false), (options.ShowCommitChoice, options.ShowLoop, options.ShowSession, options.HasUnavailableNote));

        Confirm(options);

        Assert.False(options.IsOpen);
        connection.Verify(x => x.Prompt(workspace.Id, "do it", It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.PromptWithCommit(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(string.Empty, view.Chat.Input);
    }

    [Fact]
    public async Task WhilePausedAtTheUsageLimit_ItOpensOnQueueAndARepeatCanBeChosen()
    {
        WorkspaceViewModel view = await Started();
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = workspace.Id, LimitPause = new LimitPause { Window = "5 hours", PercentUsed = 99, MaxPercent = 95, PausedAt = DateTimeOffset.UnixEpoch, NextCheckAt = DateTimeOffset.UnixEpoch } });
        await Task.Delay(20);
        view.Chat.Input = "do it";

        await view.SendOptions.Open();

        Assert.Equal((true, true), (view.SendOptions.IsQueue, view.SendOptions.CanRepeat));
    }

    [Fact]
    public async Task Send_AskedToCommitSendsThePromptSoThatItIs()
    {
        (_, SendOptionsViewModel options) = await Opened();
        options.CommitsAfter = true;

        Confirm(options);

        connection.Verify(x => x.PromptWithCommit(workspace.Id, "do it", false, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Send_AskedToCommitStillIsOnceTheUserConfirmsStartingOverTheUsageLimit()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened();
        connection.Setup(x => x.PromptWithCommit(workspace.Id, "do it", false, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("over", new LimitPause { Window = "5 hours", PercentUsed = 99, MaxPercent = 95, PausedAt = DateTimeOffset.UnixEpoch, NextCheckAt = DateTimeOffset.UnixEpoch }));
        options.CommitsAfter = true;
        Confirm(options);
        await Task.Delay(20);

        view.Chat.ConfirmOverLimitCommand.Execute(null);
        await Task.Delay(20);

        connection.Verify(x => x.PromptWithCommit(workspace.Id, "do it", true, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.PromptOverLimit(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task WhenDone_IsKeptApartForSendingForQueuingOrKeepingAndForTheRunsOfALoop()
    {
        (_, SendOptionsViewModel options) = await Opened();
        List<bool> commits = [options.CommitsAfter];
        options.IsQueue = true;
        commits.Add(options.CommitsAfter);
        options.IsRepeat = true;
        commits.Add(options.CommitsAfter);
        options.CommitsAfter = true;
        options.IsSend = true;
        commits.Add(options.CommitsAfter);
        options.IsOnce = true;
        commits.Add(options.CommitsAfter);
        options.IsQueue = true;
        options.KeepsChanges = true;
        options.IsDraft = true;
        commits.Add(options.CommitsAfter);
        options.IsRepeat = true;
        commits.Add(options.CommitsAfter);

        Assert.Equal([false, true, false, true, false, false, true], commits);
    }

    [Fact]
    public async Task WhenDone_IsOnlyOfferedInARepositoryAndForThisChat()
    {
        (_, SendOptionsViewModel options) = await Opened();
        options.IsFork = true;
        bool forSession = options.ShowCommitChoice;

        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        (_, SendOptionsViewModel plain) = await Opened();

        Assert.Equal((false, false), (forSession, plain.ShowCommitChoice));
    }

    [Fact]
    public async Task Send_SaysThatItJoinsWorkThatIsCommittedAnyway()
    {
        (_, SendOptionsViewModel options) = await Opened();
        bool before = options.ShowJoinsCommit;

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.AutoCommitChanged, WorkspaceId = workspace.Id, AutoCommit = AutoCommitState.On });

        Assert.Equal((false, true), (before, options.ShowJoinsCommit));
        options.IsQueue = true;
        Assert.False(options.ShowJoinsCommit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Queue_QueuesWithTheChosenCommitSettingWhichStartsAsCommit(bool commit)
    {
        (_, SendOptionsViewModel options) = await Opened("later");
        options.IsQueue = true;
        Assert.Equal((true, true, "Queue"), (options.ShowCommitChoice, options.CommitsAfter, options.ConfirmText));
        options.CommitsAfter = commit;
        options.KeepsChanges = !commit;

        Confirm(options);

        connection.Verify(x => x.QueueInput(workspace.Id, new InputOptions { Text = "later", AutoCommit = commit }, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Draft_KeepsWhatIsTypedWithItsAttachedFilesAndEmptiesTheBox(bool commit)
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened(" later ");
        connection.Setup(x => x.UploadAttachment(workspace.Id, "a.txt", It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync("/data/a.txt");
        connection.Setup(x => x.SaveInput(workspace.Id, It.IsAny<InputOptions>(), null, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        view.Chat.Attach("a.txt", new byte[] { 1 });
        options.IsDraft = true;
        options.CommitsAfter = commit;
        options.KeepsChanges = !commit;
        Assert.Equal("Save Draft", options.ConfirmText);

        Confirm(options);
        await Task.Delay(20);

        connection.Verify(x => x.SaveInput(workspace.Id, new InputOptions { Text = "later\nAttached file: /data/a.txt", AutoCommit = commit }, null, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal((false, string.Empty, 0), (options.IsOpen, view.Chat.Input, view.Chat.Attachments.Count));
    }

    private void Uploads(string name, string path)
        => connection.Setup(x => x.UploadAttachment(workspace.Id, name, It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync(path);

    [Fact]
    public async Task AStoredInput_TakesMoreFilesAndGivesUpThoseItHad()
    {
        SavedInput input = Input("look\nAttached file: /data/0123abcd-old.png\nAttached file: /data/0123abcd-kept.txt", true);
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        List<InputOptions> stored = Stored(true, input.Id);
        Uploads("new.png", "/data/new.png");

        options.RemoveFileCommand.Execute(options.Files[0]);
        options.Attach("new.png", new byte[] { 1 });
        Confirm(options);
        await Task.Delay(20);

        Assert.Equal("look\nAttached file: /data/0123abcd-kept.txt\nAttached file: /data/new.png", Assert.Single(stored).Text);
    }

    [Fact]
    public async Task AStoredInput_CanBeRepeatedWithItsFiles()
    {
        SavedInput input = Input("check\nAttached file: /data/a.txt", true);
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        List<InputOptions> stored = Stored(true, input.Id);

        options.IsRepeat = true;
        Confirm(options);
        await Task.Delay(20);

        Assert.Equal("check\nAttached file: /data/a.txt", Assert.Single(stored).Repeat!.Prompt);
    }

    [Fact]
    public async Task ALoopStartedFromTheMessageBox_SendsItsFilesWhichLeaveTheBox()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("check");
        Uploads("a.txt", "/data/a.txt");
        view.Chat.Attach("a.txt", new byte[] { 1 });

        options.IsRepeat = true;
        Confirm(options);
        await Task.Delay(20);

        connection.Verify(x => x.StartLoop(workspace.Id, It.Is<LoopSettings>(loop => loop.Prompt == "check\nAttached file: /data/a.txt"), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal((false, string.Empty, 0), (options.IsOpen, view.Chat.Input, view.Chat.Attachments.Count));
    }

    [Fact]
    public async Task AFileThatCannotBeUploaded_LeavesThePanelOpenAndStoresNothing()
    {
        SavedInput input = Input("look", true);
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        List<InputOptions> stored = Stored(true, input.Id);
        connection.Setup(x => x.UploadAttachment(workspace.Id, "a.txt", It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("No room."));

        options.Attach("a.txt", new byte[] { 1 });
        Confirm(options);
        await Task.Delay(20);

        Assert.Equal((true, "No room.", 0), (options.IsOpen, options.Error, stored.Count));
    }

    [Fact]
    public async Task AnEmptyFile_IsNotAttached()
    {
        (_, SendOptionsViewModel options) = await Opened();

        options.Attach("a.txt", ReadOnlyMemory<byte>.Empty);

        Assert.Equal((true, 0), (options.HasError, options.Files.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueueAndDraft_CanBeRepeatedWithWhatIsTyped(bool queue)
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened(" check the logs ");
        List<InputOptions> stored = Stored(queue, null);
        options.IsQueue = queue;
        options.IsDraft = !queue;
        options.IsRepeat = true;
        options.CommitsAfter = true;
        options.Loop.SelectedCondition = options.Loop.Conditions.Single(choice => choice.Condition == LoopCondition.Runs);
        options.Loop.Runs = 3;

        Confirm(options);
        await Task.Delay(20);

        InputOptions given = Assert.Single(stored);
        Assert.Equal(("check the logs", true, "check the logs", true, LoopCondition.Runs, (int?)3), (given.Text, given.AutoCommit, given.Repeat!.Prompt, given.Repeat.AutoCommit, given.Repeat.Condition, given.Repeat.Runs));
        Assert.Equal((null, null), (given.Parts, given.Repeat.Parts));
        Assert.Equal(string.Empty, view.Chat.Input);
        connection.Verify(x => x.StartLoop(It.IsAny<Guid>(), It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueueAndDraft_CanBeRepeatedWithASavedPromptWhoseNameStaysKnown(bool queue)
    {
        SavedPrompt saved = new() { Id = Guid.NewGuid(), Name = "Review", Prompt = "review it" };
        WorkspaceViewModel view = await Started();
        SendOptionsViewModel options = view.SendOptions;
        List<InputOptions> stored = Stored(queue, null);
        List<IReadOnlyList<PromptPart>> taken = [];
        await options.Open([PromptPart.From(saved)], taken.Add);
        options.IsQueue = queue;
        options.IsDraft = !queue;
        options.IsRepeat = true;

        Confirm(options);
        await Task.Delay(20);

        InputOptions given = Assert.Single(stored);
        Assert.Equal(("review it", false, "review it"), (given.Text, given.AutoCommit, given.Repeat!.Prompt));
        Assert.Equal([PromptPart.From(saved)], given.Parts!);
        Assert.Equal([PromptPart.From(saved)], given.Repeat.Parts!);
        Assert.Single(taken);
    }

    [Fact]
    public async Task Repeat_ThatIsNotEnoughForALoopKeepsThePanelWithWhatIsMissingAndStoresNothing()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("go");
        options.IsQueue = true;
        options.IsRepeat = true;
        options.Loop.IntervalMinutes = 2000;

        Confirm(options);

        Assert.Equal((true, "go", true), (options.IsOpen, view.Chat.Input, options.HasError));
        connection.Verify(x => x.QueueInput(It.IsAny<Guid>(), It.IsAny<InputOptions>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Fork_IsChosenFromAnyOtherAndHidesRepeatWhichStaysAsItWas()
    {
        (_, SendOptionsViewModel options) = await Opened();
        options.IsQueue = true;
        options.IsRepeat = true;

        options.IsFork = true;

        Assert.Equal((true, false, false, false, true, "Start Session"), (options.IsFork, options.ShowRepeat, options.ShowLoop, options.ShowCommitChoice, options.ShowSession, options.ConfirmText));
        options.IsDraft = true;
        Assert.Equal((true, true, true, false, "Save Draft"), (options.ShowRepeat, options.IsRepeat, options.ShowLoop, options.ShowSession, options.ConfirmText));
    }

    [Fact]
    public async Task Speculate_ShowsOnlyWhatTheRunAndTheStartingFilesNeedAndAsksTheQuestionWithBoth()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened(" why is it slow ");
        options.IsQueue = true;
        options.IsRepeat = true;

        options.IsSpeculate = true;

        Assert.Equal((true, false, false, false, false, true, "Speculate"), (options.IsSpeculate, options.ShowRepeat, options.ShowLoop, options.ShowCommitChoice, options.ShowSession, options.ShowStartingFiles, options.ConfirmText));
        Assert.True(options.ShowSessionPanel);
        Assert.True(options.UseCurrentFiles);
        options.SelectedCapability = options.Capabilities.First(choice => choice.Value == AiCapability.Strong);
        options.UseCurrentCommit = true;
        Confirm(options);
        await Task.Delay(20);

        connection.Verify(x => x.Speculate(workspace.Id, SideSessionStart.Commit, "why is it slow\nRun with capability: Strong", It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.CreateSideSession(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<SideSessionStart>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal((false, string.Empty), (options.IsOpen, view.Chat.Input));
    }

    [Fact]
    public async Task Speculate_TakesTheAttachedFilesAndKeepsThePanelWithTheReasonWhenItFails()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("what is in it");
        Uploads("a.txt", "/data/a.txt");
        view.Chat.Attach("a.txt", new byte[] { 1 });
        options.IsSpeculate = true;
        connection.Setup(x => x.Speculate(workspace.Id, SideSessionStart.Files, "what is in it\nAttached file: /data/a.txt", It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("Side sessions need the repository."));

        Confirm(options);
        await Task.Delay(20);

        Assert.Equal((true, "Side sessions need the repository.", "what is in it"), (options.IsOpen, options.Error, view.Chat.Input));
        Assert.Single(view.Chat.Attachments);
    }

    [Fact]
    public async Task Speculate_IsOnlyOfferedInTheMainSession()
    {
        (_, SendOptionsViewModel options) = await Opened();
        Assert.True(options.ShowSpeculate);

        WorkspaceViewModel side = new(connection.Object, new WorkspaceInfo { Id = Guid.NewGuid(), Folder = "/work/side", Side = new SideSession { ParentId = workspace.Id, Name = "second" } });

        side.SendOptions.IsSpeculate = true;
        Assert.Equal((false, false), (side.SendOptions.ShowSpeculate, side.SendOptions.IsSpeculate));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Repeat_StartsALoopThatCommitsAsChosen(bool commits, bool atEnd)
    {
        (_, SendOptionsViewModel options) = await Opened("check the logs");
        options.IsRepeat = true;
        options.CommitsAfter = commits && atEnd;
        options.CommitsEachRound = commits && !atEnd;
        LoopSettings? sent = null;
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Callback((Guid _, LoopSettings settings, CancellationToken _) => sent = settings).Returns(Task.CompletedTask);
        Assert.Equal((commits && atEnd, commits && !atEnd, !commits), (options.CommitsAfter, options.CommitsEachRound, options.KeepsChanges));

        Confirm(options);

        Assert.Equal((commits, atEnd), (sent!.AutoCommit, sent.CommitAtEnd));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AStoredRepeat_KeepsWhenItCommits(bool commits, bool atEnd)
    {
        SavedInput input = Input("check", true) with { AutoCommit = commits, Repeat = new LoopSettings { Prompt = "check", AutoCommit = commits, CommitAtEnd = atEnd, Condition = LoopCondition.Runs, Runs = 2 } };
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        List<InputOptions> stored = Stored(true, input.Id);
        Assert.Equal((commits && atEnd, commits && !atEnd, !commits), (options.CommitsAfter, options.CommitsEachRound, options.KeepsChanges));

        Confirm(options);
        await Task.Delay(20);

        InputOptions given = Assert.Single(stored);
        Assert.Equal((commits, commits, atEnd), (given.AutoCommit, given.Repeat!.AutoCommit, given.Repeat.CommitAtEnd));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Repeat_StartsALoopWithWhatIsTypedAndEmptiesTheBoxCommittingOnlyWhenAsked(bool commit)
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("check the logs");
        options.IsRepeat = true;
        Assert.True(options.KeepsChanges);

        if (commit)
        {
            options.CommitsAfter = true;
        }

        LoopSettings? sent = null;
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Callback((Guid _, LoopSettings settings, CancellationToken _) => sent = settings).Returns(Task.CompletedTask);
        Assert.Equal("Start Loop", options.ConfirmText);

        Confirm(options);

        Assert.Equal(("check the logs", commit), (sent!.Prompt, sent.AutoCommit));
        Assert.Equal((false, string.Empty), (options.IsOpen, view.Chat.Input));
    }

    [Fact]
    public async Task Repeat_KeepsThePanelWithTheReasonWhenItCannotStart()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("go");
        options.IsRepeat = true;
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("A loop already runs in this workspace."));

        Confirm(options);

        Assert.Equal((true, "A loop already runs in this workspace.", "go"), (options.IsOpen, options.Error, view.Chat.Input));
    }

    [Fact]
    public async Task ANewSessionOnThisServerTakesTheAttachedFilesWhichAnotherServerCannot()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("go");
        Uploads("a.txt", "/data/a.txt");
        view.Chat.Attach("a.txt", new byte[] { 1 });
        options.IsFork = true;
        options.Name = "second";

        options.Target = options.Targets[1];
        Assert.Equal(("Attached files cannot be sent to another server.", false), (options.UnavailableNote, options.ConfirmCommand.CanExecute(null)));

        options.Target = options.Targets[0];
        Confirm(options);
        await Task.Delay(20);

        connection.Verify(x => x.CreateSideSession(workspace.Id, "second", It.IsAny<SideSessionStart>(), "go\nAttached file: /data/a.txt", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(view.Chat.Attachments);
    }

    [Fact]
    public async Task SendingARepeat_IsNotOfferedWhileALoopRunsThoughQueuingAndKeepingOneAre()
    {
        (_, SendOptionsViewModel options) = await Opened("go");
        options.IsRepeat = true;

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "x" }, StartedAt = DateTimeOffset.UtcNow } });

        Assert.Equal((false, false, false), (options.CanRepeat, options.CanSend, options.ConfirmCommand.CanExecute(null)));
        Assert.Equal("A loop already runs, so a new one can only be queued.", options.UnavailableNote);
        options.IsOnce = true;
        Assert.Equal((false, true), (options.CanRepeat, options.ConfirmCommand.CanExecute(null)));
        options.IsRepeat = true;
        Assert.True(options.IsOnce);

        options.IsQueue = true;
        options.IsRepeat = true;
        options.IsSend = true;

        Assert.Equal((true, true, true, true), (options.IsQueue, options.IsRepeat, options.CanRepeat, options.ConfirmCommand.CanExecute(null)));
        options.IsDraft = true;
        Assert.True(options.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task RunOn_OffersThisServerEachPeerThatReceivesWorkAndAnyOfThem()
    {
        (_, SendOptionsViewModel options) = await Opened();

        Assert.Equal(["This Server", "box", "Any Server"], options.Targets.Select(target => target.Name));

        swarm = new SwarmStatus { Server = new SwarmServer(), Peers = [Peer("b", "listener", false)] };
        await options.Open();

        Assert.Equal(["This Server"], options.Targets.Select(target => target.Name));
        Assert.True(options.Target.IsLocal);
    }

    [Theory]
    [InlineData(1, "a")]
    [InlineData(2, null)]
    public async Task ARemoteNewSessionDelegatesATaskThatIsBroughtInUnlessKeptSeparate(int target, string? peer)
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened(" port the parser ");
        options.IsFork = true;
        options.Target = options.Targets[target];

        Assert.Equal(("Delegate Task", "Title", true, false), (options.ConfirmText, options.NameLabel, options.BringsIn, options.ShowStartingFiles));
        Confirm(options);
        Assert.Equal("Enter a title.", options.Error);
        options.Name = " port it ";

        options.ExpectedResult = "it builds";
        options.SelectedCapability = options.Capabilities.Single(choice => choice.Value == AiCapability.Strong);
        SwarmTaskInfo added = new() { Id = Guid.NewGuid(), Title = "port it", State = SwarmTaskState.Pending };
        SwarmTaskRequest? sent = null;
        connection.Setup(x => x.DelegateTask(workspace.Id, It.IsAny<SwarmTaskRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, SwarmTaskRequest request, CancellationToken _) =>
        {
            sent = request;
            return swarm with { Tasks = [added] };
        });
        IReadOnlyList<Guid>? followed = null;
        view.Delegated += ids => followed = ids;

        Confirm(options);

        Assert.Equal(("port it", "port the parser\nRun with capability: Strong", "it builds", (AiCapability?)null, peer, true), (sent!.Title, sent.Instructions, sent.ExpectedResult, sent.Capability, sent.PeerId, sent.BringIn));
        Assert.Equal([added.Id], followed);
        Assert.Equal((false, string.Empty, "The task was delegated."), (options.IsOpen, view.Chat.Input, view.Chat.Notice));
        connection.Verify(x => x.CreateSideSession(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<SideSessionStart>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ANewSessionIsGivenWhatIsSubmittedAndBroughtInUnlessKeptSeparate(bool? chosen, bool expected)
    {
        (_, SendOptionsViewModel options) = await Opened(" work ");
        options.IsFork = true;
        options.Name = "second";

        if (chosen is { } bringIn)
        {
            options.BringsIn = bringIn;
            options.KeepsSeparate = !bringIn;
        }

        Assert.Equal(expected, options.BringsIn);
        Confirm(options);

        connection.Verify(x => x.CreateSideSession(workspace.Id, "second", SideSessionStart.Files, "work", expected, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ANewSessionElsewhereIsNotMadeWithAttachedFilesNorAnyAfterASettingsSaveThatFailed()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("work");
        options.IsFork = true;
        options.Name = "second";
        view.Chat.Attach("a.txt", new byte[] { 1 });
        options.Target = options.Targets[1];

        Assert.False(options.ConfirmCommand.CanExecute(null));
        Confirm(options);

        view.Chat.Attachments.Clear();
        options.Target = options.Targets[0];
        options.PrepareMain = _ => Task.FromResult(false);
        Confirm(options);

        Assert.Equal("The workspace's settings could not be saved.", options.Error);
        connection.Verify(x => x.CreateSideSession(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<SideSessionStart>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AFailureOfARequestWhosePanelWasClosedShowsInTheChat()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened("go");
        TaskCompletionSource slow = new();
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Returns(slow.Task);
        options.IsRepeat = true;
        Confirm(options);

        options.CancelCommand.Execute(null);
        slow.SetException(new RemoteException("it did not work"));
        await Task.Delay(50);

        Assert.Equal("it did not work", view.Chat.Error);
    }

    [Theory]
    [InlineData("Review", "review it")]
    [InlineData("Expand", "expand it")]
    public async Task OpenedForASavedPromptItSubmitsThatPromptWhateverIsChosen(string name, string prompt)
    {
        SavedPrompt saved = new() { Id = Guid.NewGuid(), Name = name, Prompt = prompt };
        WorkspaceViewModel view = await Started();
        SendOptionsViewModel options = view.SendOptions;
        List<LoopSettings> loops = [];
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Callback((Guid _, LoopSettings settings, CancellationToken _) => loops.Add(settings)).Returns(Task.CompletedTask);

        async Task Open()
        {
            await options.Open([PromptPart.From(saved)]);
        }

        await Open();
        Assert.Equal((true, true, name), (options.IsOpen, options.IsSend, string.Join(" + ", options.PromptLabels.Select(label => label.Title))));
        Confirm(options);
        await Open();
        options.CommitsAfter = true;
        Confirm(options);
        await Open();
        options.IsQueue = true;
        Confirm(options);
        await Open();
        options.IsRepeat = true;
        Confirm(options);
        await Open();
        options.IsFork = true;
        options.Name = "second";
        Assert.True(options.BringsIn);
        Confirm(options);

        connection.Verify(x => x.Prompt(workspace.Id, prompt, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.PromptWithCommit(workspace.Id, prompt, false, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.QueueInput(workspace.Id, It.Is<InputOptions>(input => input.Text == prompt && input.AutoCommit && input.Repeat == null && input.Parts!.Single() == PromptPart.From(saved)), null, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal((prompt, false), (Assert.Single(loops).Prompt, loops[0].AutoCommit));
        // The loop keeps what its prompt is made of.
        Assert.Equal([PromptPart.From(saved)], loops[0].Parts!);
        connection.Verify(x => x.CreateSideSession(workspace.Id, "second", SideSessionStart.Files, prompt, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(WorkspaceState.Managing, "This chat cannot take it now: git is working, wait for it to finish.")]
    [InlineData(WorkspaceState.Canceling, "This chat cannot take it now: cancelling and reverting, wait for it to finish.")]
    public async Task TheSendButtonOpensItWithWhatIsNotOfferedClosedWhileTheChatTakesNothingAtOnce(WorkspaceState state, string reason)
    {
        WorkspaceViewModel view = await Started();
        view.Chat.Input = "do it";

        if (state == WorkspaceState.Managing)
        {
            await GitWorks(view);
        }
        else
        {
            Server(state);
        }

        Assert.Equal((true, true, false), (view.ShowSendButton, view.SubmitCommand.CanExecute(null), view.Chat.SendCommand.CanExecute(null)));

        view.SubmitCommand.Execute(null);
        await Task.Delay(20);
        SendOptionsViewModel options = view.SendOptions;

        Assert.Equal((true, true, false, true), (options.IsOpen, options.IsQueue, options.IsSend, options.CanRepeat));
        Assert.Equal(reason, options.UnavailableNote);
        connection.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        connection.Verify(x => x.QueueInput(It.IsAny<Guid>(), It.IsAny<InputOptions>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
        // Sending stays ruled out, while a new session is still made of it and it can be kept.
        options.IsSend = true;
        Assert.True(options.IsQueue);
        options.IsFork = true;
        Assert.True(options.IsFork);
        options.IsDraft = true;
        Assert.True(options.IsDraft);
    }

    [Fact]
    public async Task DuringACommitThatFollowsWorkALoopCanStillBeStarted()
    {
        WorkspaceViewModel view = await Started();
        view.Chat.Input = "do it";
        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.AutoCommitChanged, WorkspaceId = workspace.Id, AutoCommit = AutoCommitState.Committing });
        Assert.Equal(WorkspaceState.Managing, view.State);

        view.SubmitCommand.Execute(null);
        await Task.Delay(20);

        Assert.Equal((true, true, true), (view.SendOptions.IsOpen, view.SendOptions.IsQueue, view.SendOptions.CanRepeat));
        view.SendOptions.IsRepeat = true;
        view.SendOptions.IsSend = true;
        Assert.Equal((true, "Start Loop"), (view.SendOptions.IsSend, view.SendOptions.ConfirmText));
    }

    [Fact]
    public async Task WhileFilesAreAttachedAndTheChatTakesNothingAtOnceSendingIsNotOffered()
    {
        WorkspaceViewModel view = await Started();
        view.Chat.Input = "do it";
        view.Chat.Attach("a.txt", new byte[] { 1 });
        await GitWorks(view);

        view.SubmitCommand.Execute(null);
        await Task.Delay(20);
        view.SendOptions.IsSend = true;

        Assert.Equal((true, false, true), (view.SendOptions.IsQueue, view.SendOptions.CanSend, view.SendOptions.CanRepeat));
    }

    [Fact]
    public async Task WhatWasChosenIsNotChangedWhenItStopsBeingOfferedButCannotBeConfirmed()
    {
        (_, SendOptionsViewModel options) = await Opened();

        Server(WorkspaceState.Canceling);

        Assert.Equal((true, false), (options.IsSend, options.ConfirmCommand.CanExecute(null)));
        Server(WorkspaceState.Ready);
        Assert.True(options.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheSendButtonSendsAtOnceWhileTheChatTakesIt()
    {
        WorkspaceViewModel view = await Started();
        view.Chat.Input = "do it";

        view.SubmitCommand.Execute(null);
        await Task.Delay(20);

        Assert.False(view.SendOptions.IsOpen);
        connection.Verify(x => x.Prompt(workspace.Id, "do it", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InADelegatedWorkspaceItIsNotOffered()
    {
        (WorkspaceViewModel view, SendOptionsViewModel options) = await Opened();

        view.Delegation = new WorkspaceDelegation { WorkspaceId = workspace.Id, From = "laptop", Title = "t" };

        Assert.Equal((false, false, false), (options.IsOpen, view.OpenSendOptionsCommand.CanExecute(null), view.OpenSendOptionsCommand.CanExecute(SavedPrompt.DefaultReview)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStoredInput_OpensOnWhatWasChosenAboutItAndLeavesTheMessageBoxAlone(bool queued)
    {
        WorkspaceViewModel view = await Started();
        view.Chat.Input = "typed";
        SavedInput input = Input("fix the login page\nAttached file: /data/0123abcd-notes.txt", queued) with { AutoCommit = false };
        Tell(input);

        view.OpenStoredCommand.Execute(input);
        await Task.Delay(20);
        SendOptionsViewModel options = view.SendOptions;

        Assert.Equal((true, queued, !queued, queued ? "Queue" : "Save Draft"), (options.IsOpen, options.IsQueue, options.IsDraft, options.ConfirmText));
        Assert.Equal((true, false, "fix the login page", true, "notes.txt"), (options.ShowText, options.ShowParts, options.PromptText, options.ShowText, Assert.Single(options.Files).Name));
        Assert.Equal((true, true, false, true, true), (options.KeepsChanges, options.IsOnce, options.ShowLoop, options.CanRepeat, options.ShowFork));
        Assert.Equal(("fix the login page", "typed"), (options.Name, view.Chat.Input));

        options.CancelCommand.Execute(null);

        Assert.Equal((false, "typed"), (options.IsOpen, view.Chat.Input));
        VerifyDiscarded(input, Times.Never());
    }

    [Fact]
    public async Task AStoredRepeat_OpensWithTheSettingsOfItsLoopWhichOnceTakesAway()
    {
        SavedInput input = Input("check", true) with { AutoCommit = false, Repeat = new LoopSettings { Prompt = "check", Condition = LoopCondition.Runs, Runs = 7, IntervalSeconds = 120 } };
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        List<InputOptions> stored = Stored(true, input.Id);

        Assert.Equal((true, true, LoopCondition.Runs, (decimal?)7, (decimal?)2), (options.IsRepeat, options.ShowLoop, options.Loop.SelectedCondition.Condition, options.Loop.Runs, options.Loop.IntervalMinutes));
        Confirm(options);
        await Task.Delay(20);
        Assert.Equal((LoopCondition.Runs, (int?)7, 120, "check"), (stored[0].Repeat!.Condition, stored[0].Repeat!.Runs, stored[0].Repeat!.IntervalSeconds, stored[0].Repeat!.Prompt));

        options = (await OpenedStored(input)).Options;
        Stored(true, input.Id).Clear();
        List<InputOptions> once = Stored(true, input.Id);
        options.IsOnce = true;
        Confirm(options);
        await Task.Delay(20);

        Assert.Null(Assert.Single(once).Repeat);
        VerifyDiscarded(input, Times.Never());
    }

    [Fact]
    public async Task AStoredInputOfSavedPrompts_NamesItsPartsInsteadOfItsText()
    {
        PromptPart part = new() { SavedPromptId = Guid.NewGuid(), Name = "Review", Text = "review it" };
        SavedInput input = Input("review it") with { Parts = [part] };
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        List<InputOptions> stored = Stored(false, input.Id);

        Assert.Equal((false, true, "Review"), (options.ShowText, options.ShowParts, string.Join(" + ", options.PromptLabels.Select(label => label.Title))));
        Confirm(options);
        await Task.Delay(20);

        Assert.Equal([part], Assert.Single(stored).Parts!);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task QueuingOrKeepingAStoredInput_ReplacesItWithWhatIsChosen(bool queued, bool queue)
    {
        SavedInput input = Input("do it\nAttached file: /data/a.txt", queued);
        (WorkspaceViewModel view, SendOptionsViewModel options) = await OpenedStored(input);
        List<InputOptions> stored = Stored(queue, input.Id);
        view.Chat.IsStoredInputsOpen = true;
        options.IsQueue = queue;
        options.IsDraft = !queue;
        options.PromptText = "do it well";
        options.KeepsChanges = true;

        Confirm(options);
        await Task.Delay(20);

        Assert.Equal(new InputOptions { Text = "do it well\nAttached file: /data/a.txt", AutoCommit = false }, Assert.Single(stored));
        Assert.Equal((false, true), (options.IsOpen, view.Chat.IsStoredInputsOpen));
        VerifyDiscarded(input, Times.Never());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacingAStoredInput_ThatTheServerRefusesKeepsThePanelWithTheReason(bool queue)
    {
        SavedInput input = Input("do it");
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), input.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("full"));
        connection.Setup(x => x.SaveInput(workspace.Id, It.IsAny<InputOptions>(), input.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("full"));
        options.IsQueue = queue;

        Confirm(options);
        await Task.Delay(20);

        Assert.Equal((true, "full"), (options.IsOpen, options.Error));
        VerifyDiscarded(input, Times.Never());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendingAStoredInput_DiscardsItOnlyOnceTheServerTookIt(bool refused)
    {
        SavedInput input = Input("do it\nAttached file: /data/a.txt", true) with { AutoCommit = false };
        (WorkspaceViewModel view, SendOptionsViewModel options) = await OpenedStored(input);
        TaskCompletionSource sending = new();
        connection.Setup(x => x.Prompt(workspace.Id, "do it well\nAttached file: /data/a.txt", It.IsAny<CancellationToken>())).Returns(sending.Task);
        view.Chat.Input = "typed";
        view.Chat.IsStoredInputsOpen = true;
        options.PromptText = "do it well";
        options.IsSend = true;

        Confirm(options);

        Assert.Equal((false, false), (options.IsOpen, view.Chat.IsStoredInputsOpen));
        VerifyDiscarded(input, Times.Never());

        if (refused)
        {
            sending.SetException(new RemoteException("no"));
        }
        else
        {
            sending.SetResult();
        }

        await Task.Delay(50);

        VerifyDiscarded(input, refused ? Times.Never() : Times.Once());
        Assert.Equal("typed", view.Chat.Input);
        connection.Verify(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SendingAStoredInput_ThatCannotBeDiscardedSaysSo()
    {
        SavedInput input = Input("do it");
        (WorkspaceViewModel view, SendOptionsViewModel options) = await OpenedStored(input);
        connection.Setup(x => x.DiscardSavedInput(workspace.Id, input.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("kept"));
        options.IsSend = true;

        Confirm(options);
        await Task.Delay(50);

        Assert.Equal("kept", view.Chat.Error);
        // Sent as it was stored, which was to be committed.
        connection.Verify(x => x.PromptWithCommit(workspace.Id, "do it", false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendingAStoredInputOverTheUsageLimit_DiscardsItOnlyOnceItIsSentOrQueuedAnyway(bool queued)
    {
        SavedInput input = Input("do it") with { AutoCommit = false };
        (WorkspaceViewModel view, SendOptionsViewModel options) = await OpenedStored(input);
        connection.Setup(x => x.Prompt(workspace.Id, "do it", It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("over", new LimitPause { Window = "5 hours", PercentUsed = 99, MaxPercent = 95, PausedAt = DateTimeOffset.UnixEpoch, NextCheckAt = DateTimeOffset.UnixEpoch }));
        options.IsSend = true;
        Confirm(options);
        await Task.Delay(50);
        VerifyDiscarded(input, Times.Never());

        (queued ? view.Chat.QueueOverLimitCommand : view.Chat.ConfirmOverLimitCommand).Execute(null);
        await Task.Delay(50);

        VerifyDiscarded(input, Times.Once());
    }

    [Fact]
    public async Task RepeatingAStoredInputAtOnce_StartsItsLoopAndThenDiscardsIt()
    {
        SavedInput input = Input("check the logs");
        (WorkspaceViewModel view, SendOptionsViewModel options) = await OpenedStored(input);
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("no"));
        view.Chat.Input = "typed";
        options.IsSend = true;
        options.IsRepeat = true;

        Confirm(options);
        await Task.Delay(20);

        Assert.Equal((true, "no"), (options.IsOpen, options.Error));
        VerifyDiscarded(input, Times.Never());

        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Confirm(options);
        await Task.Delay(20);

        connection.Verify(x => x.StartLoop(workspace.Id, It.Is<LoopSettings>(settings => settings.Prompt == "check the logs"), It.IsAny<CancellationToken>()), Times.Exactly(2));
        VerifyDiscarded(input, Times.Once());
        Assert.Equal("typed", view.Chat.Input);
    }

    [Fact]
    public async Task ForkingAStoredInput_GivesItToTheNewSessionAndThenDiscardsIt()
    {
        SavedInput input = Input("port the parser");
        (WorkspaceViewModel view, SendOptionsViewModel options) = await OpenedStored(input);
        connection.Setup(x => x.CreateSideSession(workspace.Id, "port the parser", SideSessionStart.Files, "port the parser", true, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("no"));
        view.Chat.Input = "typed";
        options.IsFork = true;

        Confirm(options);
        await Task.Delay(20);
        VerifyDiscarded(input, Times.Never());

        connection.Setup(x => x.CreateSideSession(workspace.Id, "port the parser", SideSessionStart.Files, "port the parser", true, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = Guid.NewGuid(), Folder = "/data/s" });
        Confirm(options);
        await Task.Delay(20);

        VerifyDiscarded(input, Times.Once());
        Assert.Equal((false, "typed"), (options.IsOpen, view.Chat.Input));
    }

    [Theory]
    [InlineData("send")]
    [InlineData("repeat")]
    [InlineData("queue")]
    [InlineData("draft")]
    [InlineData("fork")]
    public async Task AStoredInputThatIsGone_IsNeitherSentNorStored(string choice)
    {
        SavedInput input = Input("do it", true);
        (_, SendOptionsViewModel options) = await OpenedStored(input);
        options.IsSend = choice is "send" or "repeat";
        options.IsRepeat = choice == "repeat";
        options.IsDraft = choice == "draft";
        options.IsFork = choice == "fork";

        Tell();
        Confirm(options);

        Assert.Equal((true, "That input is no longer there."), (options.IsOpen, options.Error));
        connection.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        connection.Verify(x => x.StartLoop(It.IsAny<Guid>(), It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>()), Times.Never);
        connection.Verify(x => x.QueueInput(It.IsAny<Guid>(), It.IsAny<InputOptions>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
        connection.Verify(x => x.SaveInput(It.IsAny<Guid>(), It.IsAny<InputOptions>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
        connection.Verify(x => x.CreateSideSession(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<SideSessionStart>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AStoredInputWithoutAnyText_CannotBeConfirmedAndOneThatCannotBeTakenIsNotOpened()
    {
        SavedInput input = Input("do it");
        (WorkspaceViewModel view, SendOptionsViewModel options) = await OpenedStored(input);

        options.PromptText = string.Empty;

        Assert.False(options.ConfirmCommand.CanExecute(null));
        options.CancelCommand.Execute(null);

        view.OpenStoredCommand.Execute(input with { IsConverting = true });
        view.OpenStoredCommand.Execute(input with { Error = "Nothing was heard." });
        Assert.False(options.IsOpen);

        view.Delegation = new WorkspaceDelegation { WorkspaceId = workspace.Id, From = "laptop", Title = "t" };

        Assert.False(view.OpenStoredCommand.CanExecute(input));
    }

    [Fact]
    public async Task WhereWhatIsSentStartsAChange_OnlyStartingItAndKeepingADraftAreOffered()
    {
        WorkspaceInfo simple = workspace with { Tracking = TrackingMode.Simple };
        WorkspaceViewModel view = new(connection.Object, simple);
        await view.Start();
        await Task.Delay(20);
        SendOptionsViewModel options = view.SendOptions;
        SavedInput input = Input("add a page", true);
        Tell(input);

        view.OpenStoredCommand.Execute(input);
        await Task.Delay(20);

        Assert.Equal((true, true, false, false, false, false, false), (options.IsOpen, options.IsDraft, options.ShowQueue, options.ShowFork, options.ShowRepeat, options.ShowCommitChoice, options.HasUnavailableNote));
        options.IsQueue = true;
        options.IsFork = true;
        Assert.True(options.IsDraft);
        options.IsSend = true;
        Assert.Equal("Start Change", options.ConfirmText);

        connection.Setup(x => x.StartChange(workspace.Id, "add a page", It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = Guid.NewGuid(), Folder = "/data/s" });
        Confirm(options);
        await Task.Delay(20);

        connection.Verify(x => x.StartChange(workspace.Id, "add a page", It.IsAny<CancellationToken>()), Times.Once);
        VerifyDiscarded(input, Times.Once());
    }

    [Fact]
    public async Task TheCapabilityAndEffortStartAtDefaultAndAddNothingToWhatIsSubmitted()
    {
        (_, SendOptionsViewModel options) = await Opened("later");
        List<InputOptions> stored = Stored(true, null);

        Assert.Equal(("Default", "Default", true, false), (options.SelectedCapability.Name, options.SelectedEffort.Name, options.CanChooseRun, options.ShowRunNote));
        options.IsQueue = true;
        Confirm(options);

        Assert.Equal("later", Assert.Single(stored).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsChosenForRunningIsCarriedWithWhatIsQueuedOrKeptAsADraft(bool queue)
    {
        (_, SendOptionsViewModel options) = await Opened("later");
        List<InputOptions> stored = Stored(queue, null);
        options.SelectedCapability = options.Capabilities.Single(choice => choice.Value == AiCapability.Max);
        options.SelectedEffort = options.Efforts.Single(choice => choice.Value == AiEffort.Low);

        if (queue)
        {
            options.IsQueue = true;
        }
        else
        {
            options.IsDraft = true;
        }

        Confirm(options);

        Assert.Equal("later\nRun with capability: Max\nRun with effort: Low", Assert.Single(stored).Text);
    }

    [Fact]
    public async Task WhatIsSentIntoWorkUnderWayKeepsWhatThatWasStartedWith()
    {
        (_, SendOptionsViewModel options) = await Opened("also this");
        options.SelectedEffort = options.Efforts.Single(choice => choice.Value == AiEffort.Max);

        connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });

        Assert.Equal((false, true), (options.CanChooseRun, options.ShowRunNote));

        options.IsQueue = true;

        Assert.Equal((true, false), (options.CanChooseRun, options.ShowRunNote));
    }

    [Fact]
    public async Task AStoredInputOpensWithWhatWasChosenForIt()
    {
        (_, SendOptionsViewModel options) = await OpenedStored(Input("later\nRun with capability: Fast\nRun with effort: High"));

        Assert.Equal((AiCapability.Fast, AiEffort.High), (options.SelectedCapability.Value, options.SelectedEffort.Value));
    }
}
