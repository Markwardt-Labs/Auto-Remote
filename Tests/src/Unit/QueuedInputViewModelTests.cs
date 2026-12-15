namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class QueuedInputViewModelTests
{
    public QueuedInputViewModelTests()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main" });
        connection.Setup(x => x.GetUsage(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        model = new HomeViewModel(connection.Object, ClientLayout.Tabs, null, null, null, notifier.Object, keeper.Object);
    }

    private readonly Mock<IServerConnection> connection = new();

    private readonly Mock<IReadyNotifier> notifier = new();

    private readonly Mock<IWorkKeeper> keeper = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly HomeViewModel model;

    private ChatViewModel Chat => model.Active!.Chat;

    private async Task<WorkspaceViewModel> Started()
    {
        await model.Start();
        await Task.Delay(50);
        return model.Active!;
    }

    private void Raise(RemoteEvent remoteEvent) => connection.Raise(x => x.EventReceived += null, remoteEvent);

    private void Working(bool working) => Raise(new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = working });

    private void AutoCommit(AutoCommitState state) => Raise(new RemoteEvent { Kind = RemoteEventKind.AutoCommitChanged, WorkspaceId = workspace.Id, AutoCommit = state });

    private void Saved(params SavedInput[] inputs) => Raise(new RemoteEvent { Kind = RemoteEventKind.SavedInputsChanged, WorkspaceId = workspace.Id, SavedInputs = inputs });

    private SavedInput Input(string text, bool queued = false) => new() { Id = Guid.NewGuid(), Text = text, Time = DateTimeOffset.UtcNow, IsQueued = queued };

    private void Told(Agenda agenda) => Raise(new RemoteEvent { Kind = RemoteEventKind.AgendaChanged, WorkspaceId = workspace.Id, Agenda = agenda });

    private AgendaItem Item(AgendaKind kind, string title, Guid? id = null, bool? commit = null) => new() { Kind = kind, Title = title, Id = id, AutoCommit = commit };

    private Agenda Pending(params AgendaItem[] items) => new() { Items = items };

    // What the queued part of the list shows, in order: the text of each queued input, and the title of anything else.
    private string[] Queue() => [.. Chat.QueueRows.Select(row => row is StoredInputRowViewModel stored ? stored.Input.Text : ((AgendaRowViewModel)row).Title)];

    [Fact]
    public async Task CommitButton_ShowsWhileTheAiWorksLoopRunsIncludedAndTogglesOnTheServer()
    {
        WorkspaceViewModel view = await Started();
        Assert.False(view.ShowAutoCommitButton);

        Working(true);

        Assert.True(view.ShowAutoCommitButton);
        Assert.Equal((false, "When Done: Don't Commit"), (Chat.IsAutoCommitOn, Chat.AutoCommitText));

        Chat.ToggleAutoCommitCommand.Execute(null);

        connection.Verify(x => x.SetAutoCommit(workspace.Id, true, It.IsAny<CancellationToken>()), Times.Once);
        // Only what the server says turns it on.
        Assert.False(Chat.IsAutoCommitOn);
        AutoCommit(AutoCommitState.On);
        Assert.Equal((true, "When Done: Commit"), (Chat.IsAutoCommitOn, Chat.AutoCommitText));
        Assert.StartsWith("The changes are committed", Chat.AutoCommitTip);

        Chat.ToggleAutoCommitCommand.Execute(null);

        connection.Verify(x => x.SetAutoCommit(workspace.Id, false, It.IsAny<CancellationToken>()), Times.Once);

        LoopInfo loop = new() { Settings = new LoopSettings { Prompt = "x" }, StartedAt = DateTimeOffset.UnixEpoch, IsRunning = true };
        Raise(new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id, Loop = loop });

        Assert.True(view.ShowAutoCommitButton);
    }

    [Fact]
    public async Task TheNextRunOfALoop_IsAQueuedInputThatARepeatedOneDoesNotPass()
    {
        await Started();
        SavedInput run = Input("round", true) with { IsLoop = true, Repeat = new LoopSettings { Prompt = "round", Condition = LoopCondition.Runs, Runs = 3 } };
        SavedInput again = Input("again", true) with { Repeat = new LoopSettings { Prompt = "again" } };
        SavedInput once = Input("once", true);
        Told(Pending(Item(AgendaKind.Loop, "Loop: round", run.Id) with { Waiting = "After this run" }));

        Saved(run, again, once);

        Assert.Equal(["round", "again", "once"], Queue());
        List<StoredInputRowViewModel> rows = [.. Chat.QueueRows.Cast<StoredInputRowViewModel>()];
        Assert.Equal(["Next run of the loop · 3 runs", "Repeats", string.Empty], rows.Select(row => row.Repeat));
        Assert.Equal("After this run", rows[0].Detail);
        // Neither the run nor the repeated input behind it can change places.
        Assert.Equal([(false, false), (false, true), (true, false)], rows.Select(row => (row.Place!.CanMoveUp, row.Place.CanMoveDown)).ToList());

        Chat.AskDeleteSavedInputCommand.Execute(run);

        Assert.Equal("Delete the next run of the loop? This cancels the loop.", Chat.DeleteQuestion);
    }

    [Fact]
    public async Task TypedInput_IsSentAsEverAndQueuedWithAutoCommitOn()
    {
        await Started();
        Chat.Input = "typed";
        Chat.SendCommand.Execute(null);
        Chat.Input = "queued";
        Chat.QueueCommand.Execute(null);
        await Task.Delay(50);

        connection.Verify(x => x.Prompt(workspace.Id, "typed", It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.QueueInput(workspace.Id, new InputOptions { Text = "queued" }, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StoredInputs_AreQueuedOrDraftsAndTheirButtonSaysOnlyHowManyAreQueued()
    {
        await Started();
        Assert.Equal(("Stored Inputs", false, false, false), (Chat.StoredInputsTip, Chat.HasQueuedInputs, Chat.HasQueueRows, Chat.HasDrafts));
        List<string> raised = [];
        Chat.PropertyChanged += (_, args) => raised.Add(args.PropertyName!);

        Saved(Input("a", true), Input("b", true), Input("c"));

        Assert.Equal(["a", "b"], Queue());
        Assert.Equal(["c"], Chat.Drafts.Select(draft => draft.Input.Text));
        Assert.Equal((2, true, "Stored Inputs: 2 queued", true, true, 1), (Chat.QueuedCount, Chat.HasQueuedInputs, Chat.StoredInputsTip, Chat.HasQueueRows, Chat.HasDrafts, Chat.DraftCount));
        Assert.Contains(nameof(ChatViewModel.StoredInputsTip), raised);

        Saved(Input("c"), Input("d"));

        Assert.Equal(("Stored Inputs", false, false, 2), (Chat.StoredInputsTip, Chat.HasQueuedInputs, Chat.HasQueueRows, Chat.DraftCount));
    }

    [Fact]
    public async Task StoredInputRows_StayAsTheyAreWhileOthersChangeSoTheirButtonsAreNotMadeAnew()
    {
        await Started();
        SavedInput first = Input("first", true);
        SavedInput second = Input("second", true);
        SavedInput draft = Input("draft");
        Saved(first, second, draft);
        object kept = Chat.QueueRows[1];
        StoredInputRowViewModel keptDraft = Chat.Drafts[0];

        Saved(second, Input("newer"), draft);

        Assert.Same(kept, Assert.Single(Chat.QueueRows));
        // It is first and last now, which the row it keeps says.
        Assert.Equal((false, false), (((StoredInputRowViewModel)kept).Place!.CanMoveUp, ((StoredInputRowViewModel)kept).Place!.CanMoveDown));
        Assert.Same(keptDraft, Chat.Drafts[1]);

        // A change of the order moves rows, and one that changed is made anew.
        Saved(Input("third", true), second, draft with { AutoCommit = false });

        Assert.Equal(["third", "second"], Queue());
        Assert.Same(kept, Chat.QueueRows[1]);
        Assert.False(Assert.Single(Chat.Drafts).Input.AutoCommit);
    }

    [Fact]
    public async Task QueueRows_ThatAreAlikeEachShow()
    {
        await Started();
        AgendaItem again = Item(AgendaKind.Retry, "again");

        Told(Pending(again, again, Item(AgendaKind.Loop, "Loop: x")));
        Assert.Equal(["again", "again", "Loop: x"], Queue());

        Told(Pending(Item(AgendaKind.Commit, "Commit the changes"), again, again, again));
        Assert.Equal(["Commit the changes", "again", "again", "again"], Queue());

        Told(Pending(again));
        Assert.Equal(["again"], Queue());
    }

    [Theory]
    [InlineData("do it\nAttached file: /data/0123abcd-a.txt\nAttached file: C:\\data\\b.png", "do it", "a.txt, b.png")]
    [InlineData("Attached file: /data/a.txt", "", "a.txt")]
    [InlineData("plain words", "plain words", "")]
    public void StoredInputRow_NamesItsAttachedFilesApartFromItsText(string stored, string text, string files)
    {
        StoredInputRowViewModel row = new(Input(stored));

        Assert.Equal((text, text.Length > 0, files, files.Length > 0, false), (row.Text, row.HasText, row.Attachments, row.HasAttachments, row.HasDetail));
    }

    [Theory]
    [InlineData(LoopCondition.Forever, "Repeats")]
    [InlineData(LoopCondition.Runs, "Repeats · 3 runs")]
    [InlineData(LoopCondition.ForDuration, "Repeats · 1 h 30 min")]
    [InlineData(LoopCondition.UntilWindow, "Repeats · until Week 40%")]
    public void StoredInputRow_SaysHowItIsRepeated(LoopCondition condition, string expected)
    {
        LoopSettings repeat = new() { Prompt = "x", Condition = condition, Runs = 3, DurationSeconds = 5400, Window = "Week", Percent = 40 };
        StoredInputRowViewModel row = new(Input("x") with { Repeat = repeat });

        Assert.Equal((expected, true), (row.Repeat, row.IsRepeated));
        Assert.Equal((string.Empty, false), (new StoredInputRowViewModel(Input("x")).Repeat, new StoredInputRowViewModel(Input("x")).IsRepeated));
    }

    [Fact]
    public void StoredInputRow_SaysWhenARepeatEnds()
    {
        DateTimeOffset until = new(2026, 5, 4, 12, 30, 0, TimeSpan.Zero);
        StoredInputRowViewModel row = new(Input("x") with { Repeat = new LoopSettings { Prompt = "x", Condition = LoopCondition.UntilTime, Until = until } });

        Assert.Equal($"Repeats · until {until.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}", row.Repeat);
    }

    [Fact]
    public async Task ListOfStoredInputs_ClosesWithItsQuestionAndTheStatusLineOnlyOpensIt()
    {
        await Started();
        SavedInput draft = Input("draft");
        Saved(draft);

        Chat.OpenStoredInputsCommand.Execute(null);
        Chat.OpenStoredInputsCommand.Execute(null);
        Assert.True(Chat.IsStoredInputsOpen);
        Chat.AskDeleteSavedInputCommand.Execute(draft);

        Chat.CloseStoredInputsCommand.Execute(null);

        Assert.Equal((false, false), (Chat.IsStoredInputsOpen, Chat.IsAskingDelete));

        Chat.ToggleStoredInputsCommand.Execute(null);
        Assert.True(Chat.IsStoredInputsOpen);
        Chat.ToggleStoredInputsCommand.Execute(null);
        Assert.False(Chat.IsStoredInputsOpen);
    }

    [Fact]
    public async Task DelegatedWorkspace_ListsItsStoredInputsWithNothingToDoWithThem()
    {
        await Started();
        SavedInput draft = Input("draft");
        Saved(draft);
        Chat.OpenStoredInputsCommand.Execute(null);

        model.Active!.Delegation = new WorkspaceDelegation { WorkspaceId = workspace.Id, From = "laptop", Title = "t" };

        Assert.False(Chat.IsStoredInputsOpen);
        Assert.Equal((false, false), (Chat.MoveQueuedUpCommand.CanExecute(draft), Chat.MoveQueuedDownCommand.CanExecute(draft)));
        Assert.Equal((false, false, false), (Chat.ToggleStoredInputsCommand.CanExecute(null), model.Active!.OpenStoredCommand.CanExecute(draft), Chat.AskDeleteSavedInputCommand.CanExecute(draft)));
        Assert.Equal((true, true), (Chat.OpenStoredInputsCommand.CanExecute(null), Chat.CloseStoredInputsCommand.CanExecute(null)));

        model.Active.Delegation = null;

        Assert.True(model.Active.OpenStoredCommand.CanExecute(draft));
        Assert.Equal((true, true), (Chat.ToggleStoredInputsCommand.CanExecute(null), Chat.AskDeleteSavedInputCommand.CanExecute(draft)));
    }

    [Fact]
    public async Task Agenda_IsReadOnOpeningAndFollowedAsItChanges()
    {
        connection.Setup(x => x.GetAgenda(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Pending(Item(AgendaKind.BringIn, "Bring in fix")) with { Status = "1 up next" });
        await Started();

        Assert.Equal(("1 up next", true, false), (Chat.StatusText, Chat.HasStatusLine, Chat.HasStatusButtons));
        Assert.Equal(["Bring in fix"], Queue());

        Told(new Agenda());

        Assert.Equal((false, false), (Chat.HasStatusLine, Chat.HasQueueRows));
    }

    [Fact]
    public async Task Agenda_IsReadAgainAfterAReconnect()
    {
        await Started();
        connection.Setup(x => x.GetAgenda(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new Agenda { Status = "Stopped", IsStopped = true });

        connection.Raise(x => x.Reconnected += null);
        await Task.Delay(100);

        Assert.Equal(("Stopped", true), (Chat.StatusText, Chat.IsStopped));
    }

    [Fact]
    public async Task StatusLine_OffersWhatAppliesAndSaysItItselfWhileTheServerHasNotSaid()
    {
        await Started();
        Assert.False(Chat.HasStatusLine);

        Told(new Agenda { IsStopped = true });
        Assert.Equal(("Stopped", true, true), (Chat.StatusText, Chat.HasStatusLine, Chat.HasStatusButtons));

        Told(new Agenda());
        Raise(new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = workspace.Id, LimitPause = new LimitPause { Window = "Week", PercentUsed = 96, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow } });
        Assert.Equal(("Paused at the usage limit", true), (Chat.StatusText, Chat.HasStatusButtons));
    }

    [Fact]
    public async Task Resume_AsksTheServerAndWaitsForTheWorkLikeQueuingDoes()
    {
        WorkspaceViewModel view = await Started();
        Told(new Agenda { IsStopped = true, Status = "Stopped · 1 up next" });

        Chat.ResumeAutomationCommand.Execute(null);
        await Task.Delay(50);

        connection.Verify(x => x.ResumeAutomation(workspace.Id, It.IsAny<CancellationToken>()), Times.Once);
        Assert.True(view.NotifyWhenReady);
        keeper.Verify(x => x.Hold(workspace.Id, "app"), Times.Once);
    }

    [Fact]
    public async Task Resume_ThatIsRefusedWaitsForNothing()
    {
        WorkspaceViewModel view = await Started();
        connection.Setup(x => x.ResumeAutomation(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("refused"));

        Chat.ResumeAutomationCommand.Execute(null);
        await Task.Delay(50);

        Assert.False(view.NotifyWhenReady);
        Assert.Equal("refused", Chat.Error);
    }

    [Fact]
    public async Task Queue_HoldsTheQueuedInputsBetweenWhatTheWorkspaceDoesByItselfBeforeAndAfterThemWithWhyAndWhenEachWaits()
    {
        await Started();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        SavedInput next = Input("next", true);
        SavedInput later = Input("later", true);
        Saved(next, later, Input("draft"));

        // The agenda lists the queued inputs by their titles, and may not know of the last one yet.
        Told(Pending(
            Item(AgendaKind.Retry, "again") with { Waiting = "usage limit reached", At = now },
            Item(AgendaKind.BringIn, "Bring in fix", Guid.NewGuid(), true),
            Item(AgendaKind.Loop, "Loop: check"),
            Item(AgendaKind.Queued, "a title", next.Id, false) with { Waiting = "it could not be sent" },
            Item(AgendaKind.Queued, "gone", Guid.NewGuid(), false)));

        Assert.Equal(["again", "Bring in fix", "Loop: check", "next", "later"], Queue());
        AgendaRowViewModel retry = Assert.IsType<AgendaRowViewModel>(Chat.QueueRows[0]);
        Assert.Equal($"usage limit reached - at {now.ToStamp(now)}", retry.Describe(now));
        Assert.Equal([(false, false), (true, true), (false, false)], Chat.QueueRows.OfType<AgendaRowViewModel>().Select(row => (row.HasCommitChoice, row.IsCommitOn)));
        Assert.Equal([("it could not be sent", true), (string.Empty, false)], Chat.QueueRows.OfType<StoredInputRowViewModel>().Select(row => (row.Detail, row.HasDetail)));

        // What was just taken or deleted goes at once, though the agenda says so a moment later.
        Saved(later);

        Assert.Equal(["again", "Bring in fix", "Loop: check", "later"], Queue());
    }

    [Fact]
    public async Task Queue_SaysItIsHeldWhileTheWorkIsStoppedAndSomethingIsInIt()
    {
        await Started();

        Told(new Agenda { IsStopped = true });
        Assert.False(Chat.IsQueueStopped);

        Saved(Input("next", true));
        Assert.True(Chat.IsQueueStopped);

        Told(new Agenda());
        Assert.False(Chat.IsQueueStopped);
    }

    [Fact]
    public async Task BringInCommitToggle_TellsTheServer()
    {
        await Started();
        Guid bringIn = Guid.NewGuid();
        Told(Pending(Item(AgendaKind.BringIn, "Bring in fix", bringIn, true), Item(AgendaKind.Retry, "again")));

        Chat.ToggleAgendaCommitCommand.Execute(Chat.QueueRows[0]);
        Chat.ToggleAgendaCommitCommand.Execute(Chat.QueueRows[1]);

        connection.Verify(x => x.SetBringInCommit(workspace.Id, bringIn, false, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.SetBringInCommit(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AStoredInput_IsNamedForASessionAfterItsFirstWords()
    {
        WorkspaceViewModel view = await Started();
        SavedInput draft = Input("fix the login page today please now\nand test it");
        Saved(draft);

        view.OpenStoredCommand.Execute(draft);

        Assert.Equal((true, "fix the login page today"), (view.SendOptions.IsOpen, view.SendOptions.Name));
    }

    [Theory]
    [InlineData("Fix the bug", "Fix the bug")]
    [InlineData("one two three four five six seven", "one two three four five")]
    [InlineData("\n  spaced\tout   words \nsecond line", "spaced out words")]
    [InlineData("Attached file: /data/a.txt", "Session")]
    [InlineData("main", "main 2")]
    [InlineData("taken", "taken 3")]
    [InlineData("supercalifragilisticexpialidocious_and_even_longer_than_that", "supercalifragilisticexpialidocious_and_e")]
    public void SessionNames_AreTheFirstWordsAndOfTheirOwn(string text, string expected) => Assert.Equal(expected, text.ToSessionName(["Taken", "taken 2"]));

    [Fact]
    public async Task LoopNext_SaysTheLoopIsPausedWhileTheWorkIsStopped()
    {
        WorkspaceViewModel view = await Started();
        Raise(new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "x", AutoCommit = true }, StartedAt = DateTimeOffset.UtcNow } });
        Assert.Contains("committing each run", view.LoopTip);

        Told(new Agenda { IsStopped = true, Items = [Item(AgendaKind.Loop, "Loop: x")] });

        Assert.Equal("The loop is paused since the work was stopped. It goes on after Resume.", view.LoopNext);
    }

    [Fact]
    public async Task QueuedInputs_CanBeMovedWithinTheQueueOnTheServer()
    {
        await Started();
        SavedInput first = Input("first", true);
        SavedInput second = Input("second", true);
        SavedInput third = Input("third", true);
        Saved(first, second, third, Input("draft"));

        Assert.Equal([(false, true), (true, true), (true, false)], Chat.QueueRows.Cast<StoredInputRowViewModel>().Select(row => (row.Place!.CanMoveUp, row.Place.CanMoveDown)).ToList());
        Assert.Null(Chat.Drafts[0].Place);

        Chat.MoveQueuedUpCommand.Execute(second);
        Chat.MoveQueuedDownCommand.Execute(second);

        connection.Verify(x => x.MoveQueuedInput(workspace.Id, second.Id, -1, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.MoveQueuedInput(workspace.Id, second.Id, 1, It.IsAny<CancellationToken>()), Times.Once);

        // Only what the server says moves them.
        Saved(second, first, third);

        Assert.Equal(["second", "first", "third"], Queue());
        Assert.Equal([(false, true), (true, true), (true, false)], Chat.QueueRows.Cast<StoredInputRowViewModel>().Select(row => (row.Place!.CanMoveUp, row.Place.CanMoveDown)).ToList());

        Saved(second);

        Assert.Equal([(false, false)], Chat.QueueRows.Cast<StoredInputRowViewModel>().Select(row => (row.Place!.CanMoveUp, row.Place.CanMoveDown)).ToList());
    }

    [Fact]
    public async Task AutoCommitButton_StaysWhileAutoCommitWaitsAndIsNotOfferedOutsideARepository()
    {
        connection.Setup(x => x.GetHistory(workspace.Id, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [], AutoCommit = AutoCommitState.On });
        WorkspaceViewModel view = await Started();

        Assert.True(view.ShowAutoCommitButton);

        AutoCommit(AutoCommitState.Off);

        Assert.False(view.ShowAutoCommitButton);

        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        await view.Git.Refresh();
        Working(true);

        Assert.False(view.ShowAutoCommitButton);
    }

    [Fact]
    public async Task Committing_CountsAsGitWorkingFromBeforeTheAiSaysItStoppedUntilTheCommitIsDone()
    {
        WorkspaceViewModel view = await Started();
        Working(true);
        AutoCommit(AutoCommitState.On);
        List<WorkspaceState> states = [];
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.State))
            {
                states.Add(view.State);
            }
        };

        AutoCommit(AutoCommitState.Committing);
        Working(false);

        Assert.Equal(WorkspaceState.Managing, view.State);
        Assert.DoesNotContain(WorkspaceState.Ready, states);
        Assert.Equal("Committing the changes, queue what comes next", Chat.Placeholder);
        Assert.False(view.ShowAutoCommitButton);
        Chat.Input = "after the commit";
        Assert.True(view.ShowSendButton);
        Assert.True(view.SubmitCommand.CanExecute(null));
        Assert.True(Chat.QueueCommand.CanExecute(null));
        Assert.False(Chat.SendCommand.CanExecute(null));

        AutoCommit(AutoCommitState.Off);

        Assert.Equal(WorkspaceState.Ready, view.State);
    }

    [Fact]
    public async Task Queue_TakesWhatIsTypedWithItsAttachmentsOutOfTheBox()
    {
        WorkspaceViewModel view = await Started();
        Assert.False(view.ShowSendButton);
        connection.Setup(x => x.UploadAttachment(workspace.Id, "a.txt", It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync("/data/0123abcd-a.txt");
        connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), null, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        Chat.Input = "  do it  ";
        Chat.Attach("a.txt", new byte[] { 1 });
        Assert.True(view.ShowSendButton);

        Chat.QueueCommand.Execute(null);
        await Task.Delay(50);

        connection.Verify(x => x.QueueInput(workspace.Id, new InputOptions { Text = "do it\nAttached file: /data/0123abcd-a.txt" }, null, It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(string.Empty, Chat.Input);
        Assert.Empty(Chat.Attachments);
        // It is not part of the chat until the server sends it.
        Assert.Empty(Chat.Messages);
        Assert.True(view.NotifyWhenReady);
        keeper.Verify(x => x.Hold(workspace.Id, "app"), Times.Once);
    }

    [Fact]
    public async Task Queue_GivesBackWhatCouldNotBeQueued()
    {
        WorkspaceViewModel view = await Started();
        connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), null, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("refused"));
        Chat.Input = "do it";

        Chat.QueueCommand.Execute(null);
        await Task.Delay(50);

        Assert.Equal("do it", Chat.Input);
        Assert.Equal("refused", Chat.Error);
        Assert.False(view.NotifyWhenReady);
        keeper.Verify(x => x.Release(workspace.Id), Times.Once);
    }

    [Fact]
    public async Task Delete_AsksFirstAndDeletesOnlyWhenConfirmed()
    {
        await Started();
        SavedInput first = Input("first", true);
        SavedInput second = Input("second");
        Saved(first, second);
        connection.Setup(x => x.DiscardSavedInput(workspace.Id, second.Id, It.IsAny<CancellationToken>())).ReturnsAsync([first]);

        Chat.AskDeleteSavedInputCommand.Execute(first);

        Assert.True(Chat.IsAskingDelete);
        Assert.Equal(("Delete this queued input? It will not be sent.", "first"), (Chat.DeleteQuestion, Chat.DeletePreview));

        Chat.CancelDeleteSavedInputCommand.Execute(null);

        Assert.False(Chat.IsAskingDelete);
        connection.Verify(x => x.DiscardSavedInput(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        Chat.AskDeleteSavedInputCommand.Execute(second);
        Assert.Equal("Delete this draft? This cannot be undone.", Chat.DeleteQuestion);
        Chat.ConfirmDeleteSavedInputCommand.Execute(null);
        await Task.Delay(50);

        connection.Verify(x => x.DiscardSavedInput(workspace.Id, second.Id, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(["first"], Chat.SavedInputs.Select(input => input.Text).ToList());
    }

    [Fact]
    public async Task Delete_DropsItsQuestionOnceTheInputIsGoneAnyway()
    {
        await Started();
        SavedInput queued = Input("first", true);
        Saved(queued);
        Chat.AskDeleteSavedInputCommand.Execute(queued);

        Saved();

        Assert.False(Chat.IsAskingDelete);
    }

    [Fact]
    public async Task Notification_WaitsWhileTheAgendaHoldsMoreWork()
    {
        WorkspaceViewModel view = await Started();
        Working(true);
        model.ToggleNotifyCommand.Execute(null);
        Told(Pending(Item(AgendaKind.Queued, "next", Guid.NewGuid(), true)));

        Working(false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        Assert.True(view.NotifyWhenReady);

        // The queued input starts, and only then leaves the agenda.
        Working(true);
        Told(new Agenda());
        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        Working(false);

        notifier.Verify(x => x.Notify(workspace.Id, "app"), Times.Once);
        keeper.Verify(x => x.Release(workspace.Id), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Notification_IsGivenWhenWhatWasUpNextIsStoppedOrRemovedWhileTheWorkspaceIsReady(bool stopped)
    {
        await Started();
        Working(true);
        model.ToggleNotifyCommand.Execute(null);
        Agenda pending = Pending(Item(AgendaKind.Queued, "next", Guid.NewGuid(), true));
        Told(pending);
        Working(false);

        Told(stopped ? pending with { IsStopped = true } : new Agenda());

        notifier.Verify(x => x.Notify(workspace.Id, "app"), Times.Once);
    }

    [Fact]
    public async Task Notification_ReadsTheAgendaAgainAsWorkEndsBeforeTheServerHasToldOfWhatFollows()
    {
        WorkspaceViewModel view = await Started();
        Working(true);
        model.ToggleNotifyCommand.Execute(null);
        connection.Setup(x => x.GetAgenda(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Pending(Item(AgendaKind.Retry, "again")));

        Working(false);

        notifier.Verify(x => x.Notify(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
        Assert.True(view.NotifyWhenReady);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Notification_WaitsForALoopUnlessItIsStopped(bool stopped, bool notified)
    {
        await Started();
        Working(true);
        model.ToggleNotifyCommand.Execute(null);
        Raise(new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "x" }, StartedAt = DateTimeOffset.UnixEpoch } });
        Told(new Agenda { IsStopped = stopped, Items = [Item(AgendaKind.Loop, "Loop: x")] });

        Working(false);

        notifier.Verify(x => x.Notify(workspace.Id, "app"), notified ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task NotifyButton_ShowsWhileMoreIsUpNext()
    {
        await Started();
        Assert.False(model.CanNotify);

        Told(Pending(Item(AgendaKind.BringIn, "Bring in fix", Guid.NewGuid(), true)));

        Assert.True(model.CanNotify);
    }

    private ActivityEntry Entry(bool attention, bool ended) => new() { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.UtcNow, EndedAt = ended ? DateTimeOffset.UtcNow : null, Source = ActivitySource.Queue, Title = "t", NeedsAttention = attention };

    private void Activity(ActivityEntry entry) => Raise(new RemoteEvent { Kind = RemoteEventKind.ActivityChanged, WorkspaceId = workspace.Id, ActivityEntry = entry });

    [Fact]
    public async Task EndedActivityThatNeedsAttention_IsAnnouncedOncePerEntry()
    {
        await Started();
        ActivityEntry entry = Entry(true, true);

        Activity(entry);
        Activity(entry with { Notes = ["more"] });
        Activity(Entry(true, false));
        Activity(Entry(false, true));

        notifier.Verify(x => x.Announce(workspace.Id, "app needs attention"), Times.Once);
        notifier.Verify(x => x.Announce(It.IsAny<Guid>(), It.IsAny<string>()), Times.Once);
    }
}
