namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class LoopEditorViewModelTests
{
    public LoopEditorViewModelTests()
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => new GitStatus { IsRepo = repo, Branch = "main" });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        git = new GitViewModel(connection.Object, workspace.Id);
        listing = new PromptCombinerViewModel(new PromptPickerViewModel(connection.Object, workspace.Id, _ => Task.CompletedTask, _ => Task.CompletedTask));
        editor = new LoopEditorViewModel(connection.Object, workspace, git, () => running, () => next, listing);
        running = Loop(new LoopSettings { Prompt = "check it", IntervalSeconds = 600, Condition = LoopCondition.Runs, Runs = 8, AutoCommit = true });
    }

    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly GitViewModel git;

    private readonly LoopEditorViewModel editor;

    private readonly PromptCombinerViewModel listing;

    private LoopInfo? running;

    private string next = "The next prompt is due now.";

    private bool repo = true;

    private LoopInfo Loop(LoopSettings settings, int runs = 2) => new() { Settings = settings, StartedAt = new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero), Runs = runs };

    private async Task Opened()
    {
        await git.Refresh();
        await editor.Open();
    }

    // What the editor says the prompt is made of.
    private string Made() => string.Join(" + ", editor.PromptLabels.Select(label => $"{label.Title}: {label.Text}"));

    private void Type(string prompt)
    {
        editor.EditPromptCommand.Execute(null);
        listing.CustomPrompt = prompt;
        listing.ConfirmCommand.Execute(null);
    }

    private void Sent(Times times) => connection.Verify(x => x.UpdateLoop(It.IsAny<Guid>(), It.IsAny<LoopSettings>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), times);

    [Fact]
    public async Task Open_ShowsWhatTheLoopRunsWithAndWhatItIsDoing()
    {
        await Opened();

        Assert.Equal((true, "Custom: check it", true, false, true), (editor.IsOpen, Made(), editor.CommitsEachRound, editor.KeepsChanges, editor.ShowCommitChoice));
        Assert.False(editor.CommitsAfter);
        Assert.Equal((10m, LoopCondition.Runs, 8m), (editor.Loop.IntervalMinutes, editor.Loop.SelectedCondition.Condition, editor.Loop.Runs));
        Assert.Equal("2 runs so far. The next prompt is due now.", editor.Status);
        Assert.Equal((false, true), (editor.HasEnded, editor.SaveCommand.CanExecute(null)));
    }

    [Fact]
    public async Task Open_DoesNothingWithoutALoop()
    {
        running = null;

        await Opened();

        Assert.False(editor.IsOpen);
    }

    [Fact]
    public async Task Save_KeepsTheFilesTheLoopSends()
    {
        running = Loop(new LoopSettings { Prompt = "check it\nAttached file: /data/0123abcd-a.txt" });
        await Opened();
        Assert.Equal(("Custom: check it", "a.txt"), (Made(), Assert.Single(editor.Files).Name));

        Type("check again");
        editor.SaveCommand.Execute(null);

        connection.Verify(x => x.UpdateLoop(workspace.Id, It.Is<LoopSettings>(loop => loop.Prompt == "check again\nAttached file: /data/0123abcd-a.txt"), running!.StartedAt, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Save_UploadsTheFilesThatWereAddedAndLeavesOutThoseThatWereRemoved()
    {
        running = Loop(new LoopSettings { Prompt = "check it\nAttached file: /data/old.txt" });
        connection.Setup(x => x.UploadAttachment(workspace.Id, "new.png", It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync("/data/new.png");
        await Opened();

        editor.RemoveFileCommand.Execute(editor.Files[0]);
        editor.Attach("new.png", new byte[] { 1 });
        editor.Attach("empty.txt", ReadOnlyMemory<byte>.Empty);
        Assert.True(editor.HasError);
        editor.SaveCommand.Execute(null);

        connection.Verify(x => x.UpdateLoop(workspace.Id, It.Is<LoopSettings>(loop => loop.Prompt == "check it\nAttached file: /data/new.png"), running!.StartedAt, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Save_ChangesTheLoopToWhatTheEditorHoldsAndCloses()
    {
        await Opened();
        Type("  check it again  ");
        editor.Loop.IntervalMinutes = 2;
        editor.Loop.Runs = 20;
        editor.KeepsChanges = true;

        editor.SaveCommand.Execute(null);

        // The loop that was edited is named, so one that takes its place is not changed.
        connection.Verify(x => x.UpdateLoop(workspace.Id, new LoopSettings { Prompt = "check it again", IntervalSeconds = 120, Condition = LoopCondition.Runs, Runs = 20 }, new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal((false, (string?)null), (editor.IsOpen, editor.Error));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Save_CommitsTheLoopAsChosen(bool commits, bool atEnd)
    {
        await Opened();
        editor.CommitsAfter = commits && atEnd;
        editor.CommitsEachRound = commits && !atEnd;
        editor.KeepsChanges = !commits;

        editor.SaveCommand.Execute(null);

        connection.Verify(x => x.UpdateLoop(workspace.Id, It.Is<LoopSettings>(settings => settings.AutoCommit == commits && settings.CommitAtEnd == atEnd), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TheCommitChoices_AreTurnedOnByChoosingTheOtherNotByTurningOneOff()
    {
        await Opened();
        List<string?> changed = [];
        editor.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        editor.CommitsEachRound = false;
        Assert.True(editor.CommitsEachRound);
        Assert.Empty(changed);

        editor.KeepsChanges = true;

        Assert.Equal((false, false, true), (editor.CommitsAfter, editor.CommitsEachRound, editor.KeepsChanges));
        Assert.Contains(nameof(LoopEditorViewModel.CommitsAfter), changed);
        Assert.Contains(nameof(LoopEditorViewModel.CommitsEachRound), changed);
        Assert.Contains(nameof(LoopEditorViewModel.KeepsChanges), changed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Save_OutsideARepositoryOffersNoCommitChoiceAndLeavesTheLoopsAsItWas(bool commits)
    {
        repo = false;
        running = Loop(new LoopSettings { Prompt = "x", AutoCommit = commits });
        await Opened();
        Assert.False(editor.ShowCommitChoice);

        editor.SaveCommand.Execute(null);

        connection.Verify(x => x.UpdateLoop(workspace.Id, It.Is<LoopSettings>(settings => settings.AutoCommit == commits), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0, "The loop needs at least one run.")]
    [InlineData(null, "The loop needs at least one run.")]
    public async Task Save_SaysWhatIsMissingAndStaysOpen(int? runs, string error)
    {
        await Opened();
        editor.Loop.Runs = runs;

        editor.SaveCommand.Execute(null);

        Assert.Equal((true, error), (editor.IsOpen, editor.Error));
        Sent(Times.Never());
    }

    [Fact]
    public async Task Save_ThatTheServerRefusesKeepsWhatWasTypedAndSaysWhy()
    {
        connection.Setup(x => x.UpdateLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The loop has made 2 runs already."));
        await Opened();
        Type("typed");

        editor.SaveCommand.Execute(null);

        Assert.Equal((true, "Custom: typed", "The loop has made 2 runs already."), (editor.IsOpen, Made(), editor.Error));

        await editor.Open();

        Assert.Equal(("Custom: check it", (string?)null), (Made(), editor.Error));
    }

    [Fact]
    public async Task Close_ChangesNothing()
    {
        await Opened();
        Type("typed");

        editor.CloseCommand.Execute(null);

        Assert.False(editor.IsOpen);
        Sent(Times.Never());
        Assert.False(editor.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Follow_KeepsWhatIsBeingEditedWhileTheLoopGoesOn()
    {
        await Opened();
        Type("typed");
        editor.Loop.IntervalMinutes = 3;
        List<string?> changed = [];
        editor.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        running = running! with { Runs = 3, Settings = running.Settings with { Prompt = "changed elsewhere" } };
        next = "The next prompt is sent in 9 min.";
        editor.Follow();

        Assert.Equal(("Custom: typed", 3m, false), (Made(), editor.Loop.IntervalMinutes, editor.HasEnded));
        Assert.Equal("3 runs so far. The next prompt is sent in 9 min.", editor.Status);
        Assert.Contains(nameof(LoopEditorViewModel.Status), changed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoopThatEnded_OrGaveWayToAnotherCanNoLongerBeSaved(bool another)
    {
        await Opened();
        Type("typed");

        running = another ? running! with { StartedAt = running.StartedAt.AddMinutes(1) } : null;
        editor.Follow();
        editor.SaveCommand.Execute(null);

        Assert.Equal((true, true, false, "Custom: typed"), (editor.IsOpen, editor.HasEnded, editor.SaveCommand.CanExecute(null), Made()));
        Assert.False(editor.EditPromptCommand.CanExecute(null));
        Assert.Equal("This loop has ended, so there is nothing left to change.", editor.Status);
        Sent(Times.Never());
    }

    [Fact]
    public async Task Save_ThatEndsAfterTheEditorWasOpenedAgainLeavesItOpen()
    {
        TaskCompletionSource answer = new();
        connection.Setup(x => x.UpdateLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(answer.Task);
        await Opened();
        editor.SaveCommand.Execute(null);
        editor.CloseCommand.Execute(null);
        await editor.Open();

        answer.SetResult();
        await Task.Delay(50);

        Assert.True(editor.IsOpen);
    }

    [Fact]
    public async Task Save_KeepsWhatWasChosenForRunningThePrompt()
    {
        running = Loop(new LoopSettings { Prompt = "check it\nRun with model: opus\nRun with effort: max\nAttached file: /data/0123abcd-a.txt" });
        await Opened();
        Assert.Equal("Custom: check it", Made());

        Type("check again");
        editor.SaveCommand.Execute(null);

        connection.Verify(x => x.UpdateLoop(workspace.Id, It.Is<LoopSettings>(loop => loop.Prompt == "check again\nRun with model: opus\nRun with effort: max\nAttached file: /data/0123abcd-a.txt"), running!.StartedAt, It.IsAny<CancellationToken>()), Times.Once);
    }
}
