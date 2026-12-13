namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PromptEditingTests
{
    public PromptEditingTests()
    {
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(workspace.Id, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => offered);
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetSwarm(It.IsAny<CancellationToken>())).ReturnsAsync(new SwarmStatus { Server = new SwarmServer(), Peers = [] });
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, text, _) => sent.Add(text)).Returns(Task.CompletedTask);
        connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), null, It.IsAny<CancellationToken>())).Callback<Guid, InputOptions, Guid?, CancellationToken>((_, input, _, _) => queued.Add(input.Text)).ReturnsAsync([]);
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Callback<Guid, LoopSettings, CancellationToken>((_, settings, _) => loops.Add(settings)).Returns(Task.CompletedTask);
        connection.Setup(x => x.UploadAttachment(workspace.Id, It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, string name, ReadOnlyMemory<byte> _, CancellationToken _) => $"/uploads/{name}");
        offered = [ship, docs];
    }

    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly List<string> sent = [];

    private readonly List<string> queued = [];

    private readonly List<LoopSettings> loops = [];

    private readonly SavedPrompt ship = new() { Id = Guid.NewGuid(), Name = "Ship", Prompt = "ship it" };

    private readonly SavedPrompt docs = new() { Id = Guid.NewGuid(), Name = "Docs", Prompt = "write the docs" };

    private IReadOnlyList<SavedPrompt> offered = [];

    private PromptPart Own(string text) => new() { Text = text };

    private async Task<WorkspaceViewModel> Started(LoopInfo? loop = null)
    {
        connection.Setup(x => x.GetLoop(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(loop);
        WorkspaceViewModel view = new(connection.Object, workspace);
        await view.Start();
        await Task.Delay(20);
        return view;
    }

    private async Task<WorkspaceViewModel> Typed(string typed, params string[] files)
    {
        WorkspaceViewModel view = await Started();
        view.Chat.Input = typed;

        foreach (string file in files)
        {
            view.Chat.Attachments.Add(new ChatAttachment { Name = file, Data = "x"u8.ToArray() });
        }

        await view.SendOptions.Open();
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

    private string Made(IReadOnlyList<PromptLabel> labels) => string.Join(" + ", labels.Select(label => label.Title));

    private (string Title, string Text)[] Shown(IReadOnlyList<PromptLabel> labels) => [.. labels.Select(label => (label.Title, label.Text))];

    private (string Name, bool Chosen)[] Listed(PromptCombinerViewModel listing) => [.. listing.Rows.Select(row => (row.Name, row.IsSelected))];

    // Opens the listing on what the panel submits, makes the changes and confirms them.
    private async Task Edit(WorkspaceViewModel view, AsyncCommand open, Action<PromptCombinerViewModel> change)
    {
        PromptCombinerViewModel listing = view.PromptEditor;
        open.Execute(null);
        await Until(() => listing.IsOpen && listing.Rows.Count >= offered.Count);
        change(listing);
        listing.ConfirmCommand.Execute(null);
        Assert.False(listing.IsOpen);
    }

    private Task EditSubmission(WorkspaceViewModel view, Action<PromptCombinerViewModel> change) => Edit(view, view.SendOptions.EditPromptCommand, change);

    private void Tick(PromptCombinerViewModel listing, string name, bool ticked = true) => listing.Rows.Single(row => row.Name == name).IsSelected = ticked;

    private void Send(WorkspaceViewModel view) => view.SendOptions.ConfirmCommand.Execute(null);

    [Fact]
    public async Task TheLabelOfWhatIsTypedShowsAllOfItAndTheFilesThatGoWithIt()
    {
        WorkspaceViewModel view = await Typed("fix this", "log.txt", "shot.png");

        Assert.Equal([("Custom", "fix this\nAttached file: log.txt\nAttached file: shot.png")], Shown(view.SendOptions.PromptLabels));

        view.Chat.Input = "fix that";
        view.Chat.Attachments.RemoveAt(1);

        Assert.Equal([("Custom", "fix that\nAttached file: log.txt")], Shown(view.SendOptions.PromptLabels));
    }

    [Fact]
    public async Task TheLabelsAreLeftAsTheyAreWhileWhatTheySayStaysSo()
    {
        WorkspaceViewModel view = await Typed("fix this");
        int told = 0;
        view.SendOptions.PropertyChanged += (_, args) => told += args.PropertyName == nameof(SendOptionsViewModel.PromptLabels) ? 1 : 0;

        view.SendOptions.IsQueue = true;
        view.SendOptions.IsSend = true;

        Assert.Equal(0, told);
    }

    [Fact]
    public async Task Edit_OpensOnWhatIsSubmittedAndAddsSavedPromptsToWhatIsTypedWhichAreSentWithItAndEmptyTheBox()
    {
        WorkspaceViewModel view = await Typed(" and test it ");

        await EditSubmission(view, listing =>
        {
            Assert.Equal(("Edit Prompt", "Done", true, "and test it"), (listing.Title, listing.ConfirmText, listing.IsCustomSelected, listing.CustomPrompt));
            Assert.Equal([("Ship", false), ("Docs", false)], Listed(listing));
            Tick(listing, "Docs");
        });

        Assert.Equal([("Docs", "write the docs"), ("Custom", "and test it")], Shown(view.SendOptions.PromptLabels));
        Assert.True(view.SendOptions.IsOpen);
        Assert.Empty(sent);

        Send(view);
        await Until(() => sent.Count == 1);

        Assert.Equal("write the docs\n\nand test it", sent[0]);
        Assert.Equal(string.Empty, view.Chat.Input);
    }

    [Fact]
    public async Task Edit_OfWhatIsTypedIsTypedIntoTheMessageBoxWhichKeepsItWhenThePanelIsLeft()
    {
        WorkspaceViewModel view = await Typed("typed");

        await EditSubmission(view, listing => listing.CustomPrompt = "typed better");

        Assert.Equal("typed better", view.Chat.Input);
        view.SendOptions.CancelCommand.Execute(null);
        Assert.Equal("typed better", view.Chat.Input);
        Assert.Empty(sent);
    }

    [Fact]
    public async Task Edit_ThatLeavesOutWhatIsTypedLeavesItAndItsFilesInTheMessageBoxWhichCanBeAddedAgain()
    {
        WorkspaceViewModel view = await Typed("keep me", "log.txt");

        await EditSubmission(view, listing =>
        {
            Tick(listing, "Ship");
            listing.IsCustomSelected = false;
        });

        Assert.Equal("Ship", Made(view.SendOptions.PromptLabels));
        await EditSubmission(view, listing =>
        {
            Assert.Equal((false, "keep me"), (listing.IsCustomSelected, listing.CustomPrompt));
            listing.IsCustomSelected = true;
        });
        Assert.Equal("Ship + Custom", Made(view.SendOptions.PromptLabels));
        await EditSubmission(view, listing => listing.IsCustomSelected = false);

        Send(view);
        await Until(() => sent.Count == 1);

        Assert.Equal("ship it", sent[0]);
        Assert.Equal(("keep me", 1), (view.Chat.Input, view.Chat.Attachments.Count));
        connection.Verify(x => x.UploadAttachment(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AttachedFilesGoWithWhatIsTypedAlsoBesideSavedPromptsAndAlsoWithoutAnyText(bool queues)
    {
        WorkspaceViewModel view = await Typed(string.Empty, "log.txt");
        await EditSubmission(view, listing =>
        {
            Assert.True(listing.IsCustomSelected);
            Tick(listing, "Ship");
        });
        Assert.Equal([("Ship", "ship it"), ("Custom", "Attached file: log.txt")], Shown(view.SendOptions.PromptLabels));

        view.SendOptions.IsQueue = queues;
        Send(view);
        List<string> given = queues ? queued : sent;
        await Until(() => given.Count == 1);

        Assert.Equal("ship it\nAttached file: /uploads/log.txt", given[0]);
        Assert.Empty(view.Chat.Attachments);
    }

    [Fact]
    public async Task WhatAttachedFilesRuleOutFollowsWhetherWhatIsTypedIsAPartOfWhatIsSubmitted()
    {
        WorkspaceViewModel view = await Typed("typed", "log.txt");
        SendOptionsViewModel options = view.SendOptions;
        Assert.Equal((true, false), (options.CanRepeat, options.CanFork));
        await EditSubmission(view, listing =>
        {
            Tick(listing, "Ship");
            listing.IsCustomSelected = false;
        });
        Assert.Equal((true, true, false), (options.CanRepeat, options.CanFork, options.HasUnavailableNote));

        options.IsRepeat = true;
        await EditSubmission(view, listing => listing.IsCustomSelected = true);

        Assert.Equal((true, true, true, false), (options.IsRepeat, options.IsSend, options.CanRepeat, options.CanFork));
        options.IsOnce = true;

        await EditSubmission(view, listing => listing.IsCustomSelected = false);
        options.IsFork = true;
        await EditSubmission(view, listing => listing.IsCustomSelected = true);

        Assert.Equal((false, true, "Send"), (options.IsFork, options.IsSend, options.ConfirmText));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASendThatFailsGivesBackOnlyWhatWasTypedNotTheSavedPromptsAddedToIt(bool queues)
    {
        WorkspaceViewModel view = await Typed("typed", "log.txt");
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("no"));
        connection.Setup(x => x.QueueInput(workspace.Id, It.IsAny<InputOptions>(), null, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("no"));
        await EditSubmission(view, listing => Tick(listing, "Ship"));

        view.SendOptions.IsQueue = queues;
        Send(view);
        await Until(() => view.Chat.Error is not null && view.Chat.Input.Length > 0);

        Assert.Equal(("typed", 1), (view.Chat.Input, view.Chat.Attachments.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PastAUsageLimitOnlyWhatWasTypedLeavesOrStaysInTheBox(bool anyway)
    {
        WorkspaceViewModel view = await Typed("typed");
        LimitPause pause = new() { Window = "5 hours", PercentUsed = 99, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow };
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("Over the limit.", pause));
        List<string> pushed = [];
        connection.Setup(x => x.PromptOverLimit(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, text, _) => pushed.Add(text)).Returns(Task.CompletedTask);
        await EditSubmission(view, listing => Tick(listing, "Ship"));
        Send(view);
        await Until(() => view.Chat.IsAskingOverLimit);
        Assert.Equal("typed", view.Chat.Input);

        (anyway ? view.Chat.ConfirmOverLimitCommand : view.Chat.CancelOverLimitCommand).Execute(null);
        await Until(() => !view.Chat.IsAskingOverLimit && (!anyway || pushed.Count == 1));
        await Task.Delay(20);

        Assert.Equal(anyway ? string.Empty : "typed", view.Chat.Input);
        Assert.Equal(anyway ? ["ship it\n\ntyped"] : [], pushed);
    }

    [Fact]
    public async Task Repeat_GivesTheLoopWhatItsPromptIsMadeOfAndEmptiesTheBoxItWasTypedIn()
    {
        WorkspaceViewModel view = await Typed("and test it");
        await EditSubmission(view, listing => Tick(listing, "Ship"));

        view.SendOptions.IsRepeat = true;
        Send(view);
        await Until(() => loops.Count == 1 && !view.SendOptions.IsOpen);

        Assert.Equal("ship it\n\nand test it", loops[0].Prompt);
        Assert.Equal([PromptPart.From(ship), Own("and test it")], loops[0].Parts!);
        Assert.Equal(string.Empty, view.Chat.Input);
    }

    [Fact]
    public async Task Repeat_KeepsNothingAboutWhatWasOnlyTyped()
    {
        WorkspaceViewModel view = await Typed("just this");

        view.SendOptions.IsRepeat = true;
        Send(view);
        await Until(() => loops.Count == 1);

        Assert.Equal(("just this", null), (loops[0].Prompt, loops[0].Parts));
    }

    [Fact]
    public async Task ASavedPromptCanBeAddedToAndRemoved()
    {
        WorkspaceViewModel view = await Started();
        await view.SendOptions.Open([PromptPart.From(ship)]);

        await EditSubmission(view, listing =>
        {
            Assert.Equal([("Ship", true), ("Docs", false)], Listed(listing));
            Assert.Equal((false, string.Empty), (listing.IsCustomSelected, listing.CustomPrompt));
            Tick(listing, "Ship", false);
            Assert.False(listing.ConfirmCommand.CanExecute(null));
            Tick(listing, "Docs");
            listing.IsCustomSelected = true;
            listing.CustomPrompt = " also this ";
        });

        Assert.Equal([("Docs", "write the docs"), ("Custom", "also this")], Shown(view.SendOptions.PromptLabels));
        Send(view);
        await Until(() => sent.Count == 1);
        Assert.Equal("write the docs\n\nalso this", sent[0]);
        Assert.Equal(string.Empty, view.Chat.Input);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("deleted")]
    [InlineData("unreadable")]
    public async Task APartStaysAsItWasTakenWhateverBecameOfItsSavedPrompt(string became)
    {
        WorkspaceViewModel view = await Started();
        await view.SendOptions.Open([PromptPart.From(ship)]);
        offered = became == "changed" ? [ship with { Name = "Shipping", Prompt = "ship it all" }, docs] : [docs];

        if (became == "unreadable")
        {
            connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("down"));
        }

        view.SendOptions.EditPromptCommand.Execute(null);
        PromptCombinerViewModel listing = view.PromptEditor;
        await Until(() => !listing.Picker.IsLoading && listing.Rows.Any(row => row.Name == "Ship") && (became == "unreadable" ? listing.Picker.HasError : listing.Rows.Any(row => row.Name == "Docs")));

        Assert.Equal(became switch { "changed" => [("Ship", true), ("Docs", false)], "deleted" => [("Docs", false), ("Ship", true)], _ => [("Ship", true)] }, Listed(listing));
        listing.ConfirmCommand.Execute(null);

        Assert.Equal([("Ship", "ship it")], Shown(view.SendOptions.PromptLabels));
    }

    [Fact]
    public async Task LeavingTheListingChangesNothingAndItGoesWithThePanelItEdits()
    {
        WorkspaceViewModel view = await Typed("typed");
        view.SendOptions.EditPromptCommand.Execute(null);
        PromptCombinerViewModel listing = view.PromptEditor;
        await Until(() => listing.Rows.Count == 2);
        Tick(listing, "Ship");
        listing.CustomPrompt = "never mind";

        listing.CancelCommand.Execute(null);

        Assert.Equal(("Custom", "typed"), (Made(view.SendOptions.PromptLabels), view.Chat.Input));
        view.SendOptions.EditPromptCommand.Execute(null);
        Assert.Equal((false, "typed"), (listing.Rows.Single(row => row.Name == "Ship").IsSelected, listing.CustomPrompt));

        view.SendOptions.CancelCommand.Execute(null);

        Assert.False(listing.IsOpen);
    }

    [Fact]
    public async Task WhatWasCombinedAndThenEditedIsOfferedThatWayAgainAndForgottenOnceSent()
    {
        WorkspaceViewModel view = await Started();
        PromptCombinerViewModel combiner = view.PromptCombiner;
        await combiner.Open();
        combiner.Rows[0].IsSelected = true;
        combiner.ConfirmCommand.Execute(null);
        await Until(() => view.SendOptions.IsOpen);

        await EditSubmission(view, listing =>
        {
            Tick(listing, "Ship", false);
            Tick(listing, "Docs");
            listing.IsCustomSelected = true;
            listing.CustomPrompt = "more";
        });
        view.SendOptions.CancelCommand.Execute(null);
        await combiner.Open();

        Assert.Equal([("Ship", false), ("Docs", true)], Listed(combiner));
        Assert.Equal((true, "more", "Combine Prompts"), (combiner.IsCustomSelected, combiner.CustomPrompt, combiner.Title));

        combiner.ConfirmCommand.Execute(null);
        await Until(() => view.SendOptions.IsOpen);
        Send(view);
        await Until(() => sent.Count == 1);
        await Until(() => !combiner.IsCustomSelected && combiner.Rows.All(row => !row.IsSelected) && combiner.CustomPrompt.Length == 0);
    }

    [Fact]
    public async Task TheEditorOfALoopNamesItsPartsAndSavesThemAsTheyWereEdited()
    {
        LoopSettings running = new() { Prompt = "ship it\n\ntest it", Parts = [PromptPart.From(ship), Own("test it")] };
        WorkspaceViewModel view = await Started(new LoopInfo { Settings = running, StartedAt = DateTimeOffset.UtcNow });
        await Until(() => view.IsLooping);
        List<LoopSettings> saved = [];
        connection.Setup(x => x.UpdateLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback<Guid, LoopSettings, DateTimeOffset?, CancellationToken>((_, settings, _, _) => saved.Add(settings)).Returns(Task.CompletedTask);
        // The saved prompt was reworded since the loop started, which goes on with what it took.
        offered = [ship with { Prompt = "ship it all" }, docs];
        await view.LoopEditor.Open();

        Assert.Equal([("Ship", "ship it"), ("Custom", "test it")], Shown(view.LoopEditor.PromptLabels));

        await Edit(view, view.LoopEditor.EditPromptCommand, listing =>
        {
            Assert.Equal([("Ship", true), ("Docs", false)], Listed(listing));
            Assert.Equal((true, "test it"), (listing.IsCustomSelected, listing.CustomPrompt));
            Tick(listing, "Docs");
            listing.IsCustomSelected = false;
        });

        Assert.Equal("Ship + Docs", Made(view.LoopEditor.PromptLabels));
        Assert.Empty(saved);
        view.LoopEditor.SaveCommand.Execute(null);
        await Until(() => saved.Count == 1);
        Assert.Equal("ship it\n\nwrite the docs", saved[0].Prompt);
        Assert.Equal([PromptPart.From(ship), PromptPart.From(docs)], saved[0].Parts!);
    }

    [Fact]
    public async Task ALoopWhosePartsDoNotMakeItsPromptShowsItAsTheUsersOwn()
    {
        LoopSettings running = new() { Prompt = "changed since", Parts = [PromptPart.From(ship)] };
        WorkspaceViewModel view = await Started(new LoopInfo { Settings = running, StartedAt = DateTimeOffset.UtcNow });
        await Until(() => view.IsLooping);

        await view.LoopEditor.Open();

        Assert.Equal([("Custom", "changed since")], Shown(view.LoopEditor.PromptLabels));
    }

    [Fact]
    public async Task TheListingGoesWithTheEditorOfTheLoopAndWhatItConfirmsLaterCountsForNothing()
    {
        WorkspaceViewModel view = await Started(new LoopInfo { Settings = new LoopSettings { Prompt = "go" }, StartedAt = DateTimeOffset.UtcNow });
        await Until(() => view.IsLooping);
        await view.LoopEditor.Open();
        view.LoopEditor.EditPromptCommand.Execute(null);
        Assert.True(view.PromptEditor.IsOpen);

        view.LoopEditor.CloseCommand.Execute(null);

        Assert.False(view.PromptEditor.IsOpen);
    }
}
