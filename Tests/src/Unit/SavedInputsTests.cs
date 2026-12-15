namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SavedInputsTests
{
    private readonly Mock<IWorkspaceStore> store = new();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<IEventHub> events = new();

    private readonly List<RemoteEvent> published = [];

    private readonly Guid id = Guid.NewGuid();

    private List<SavedInput> stored = [];

    private readonly Mock<ISpeechService> speech = new();

    private readonly SavedInputs inputs;

    public SavedInputsTests()
    {
        store.Setup(x => x.LoadInputs(id, It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. stored]);
        store.Setup(x => x.SaveInputs(id, It.IsAny<IReadOnlyList<SavedInput>>(), It.IsAny<CancellationToken>())).Returns((Guid _, IReadOnlyList<SavedInput> saved, CancellationToken _) =>
        {
            stored = [.. saved];
            return Task.CompletedTask;
        });
        workspaces.Setup(x => x.Get(id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = id, Folder = "/work/app" });
        events.Setup(x => x.Publish(It.IsAny<RemoteEvent>())).Callback<RemoteEvent>(published.Add);
        inputs = new SavedInputs(store.Object, workspaces.Object, events.Object, speech.Object);
    }

    [Fact]
    public async Task Save_AddsTheNewestEntryFirstAndTellsEveryClient()
    {
        await Save(id, "first", true);
        await Task.Delay(5);

        IReadOnlyList<SavedInput> saved = await Save(id, "second", true);

        Assert.Equal(["second", "first"], saved.Select(input => input.Text).ToList());
        Assert.Equal(["second", "first"], (await inputs.List(id, CancellationToken.None)).Select(input => input.Text).ToList());
        Assert.Equal(2, published.Count);
        Assert.All(published, remoteEvent => Assert.Equal((RemoteEventKind.SavedInputsChanged, id), (remoteEvent.Kind, remoteEvent.WorkspaceId)));
        Assert.Equal(["second", "first"], published[^1].SavedInputs!.Select(input => input.Text).ToList());
    }

    [Fact]
    public async Task List_SortsByTheTimeSavedWhateverTheStoredOrder()
    {
        stored = [new SavedInput { Id = Guid.NewGuid(), Text = "old", Time = DateTimeOffset.UnixEpoch }, new SavedInput { Id = Guid.NewGuid(), Text = "new", Time = DateTimeOffset.UnixEpoch.AddHours(1) }, new SavedInput { Id = Guid.NewGuid(), Text = "middle", Time = DateTimeOffset.UnixEpoch.AddMinutes(30) }];

        Assert.Equal(["new", "middle", "old"], (await inputs.List(id, CancellationToken.None)).Select(input => input.Text).ToList());
    }

    [Fact]
    public async Task Queue_PutsQueuedInputsFirstInTheOrderTheyAreSent()
    {
        await Save(id, "saved", true);
        await Queue(id, "first", false);
        await Task.Delay(5);
        await Save(id, "saved later", true);

        IReadOnlyList<SavedInput> queued = await Queue(id, "second", true);

        Assert.Equal(["first", "second", "saved later", "saved"], queued.Select(input => input.Text).ToList());
        Assert.Equal([true, true, false, false], queued.Select(input => input.IsQueued).ToList());
        Assert.True(inputs.HasQueued(id));
        Assert.True(inputs.WantsCommit(id));
        Assert.Equal([id], inputs.Waiting);
    }

    [Fact]
    public async Task WantsCommit_IsOnlyForQueuedInputsThatAreToBeCommitted()
    {
        await Save(id, "saved", true);
        SavedInput queued = (await Queue(id, "first", false))[0];
        Assert.False(inputs.WantsCommit(id));

        await inputs.Queue(id, new InputOptions { Text = "first" }, queued.Id, CancellationToken.None);

        Assert.True(inputs.WantsCommit(id));
    }

    [Fact]
    public async Task SendNext_SendsTheOldestQueuedInputAndRemovesItOnlyOnceItWasSent()
    {
        await Save(id, "saved", true);
        await Queue(id, "first", true);
        await Task.Delay(5);
        await Queue(id, "second", true);
        await Assert.ThrowsAsync<RequestException>(() => inputs.SendNext(id, _ => throw new RequestException("busy"), CancellationToken.None));
        List<string> sent = [];

        while (await inputs.SendNext(id, input =>
        {
            sent.Add(input.Text);
            return Task.FromResult(true);
        }, CancellationToken.None))
        {
        }

        Assert.Equal(["first", "second"], sent);
        Assert.Equal(["saved"], stored.Select(input => input.Text).ToList());
        Assert.False(inputs.HasQueued(id));
        Assert.Empty(inputs.Waiting);
    }

    [Theory]
    [InlineData(2, -1, "first,third,second")]
    [InlineData(0, 1, "second,first,third")]
    [InlineData(2, -2, "third,first,second")]
    [InlineData(0, -1, "first,second,third")]
    [InlineData(2, 1, "first,second,third")]
    [InlineData(1, int.MaxValue, "first,third,second")]
    [InlineData(1, int.MinValue, "second,first,third")]
    public async Task Move_ChangesTheOrderTheQueuedInputsAreSentIn(int moved, int offset, string expected)
    {
        await Save(id, "draft", true);

        foreach (string text in new[] { "first", "second", "third" })
        {
            await Queue(id, text, true);
            await Task.Delay(5);
        }

        SavedInput chosen = (await inputs.List(id, CancellationToken.None))[moved];
        published.Clear();

        IReadOnlyList<SavedInput> changed = await inputs.Move(id, chosen.Id, offset, CancellationToken.None);

        Assert.Equal($"{expected},draft", string.Join(',', changed.Select(input => input.Text)));
        Assert.Equal($"{expected},draft", string.Join(',', (await inputs.List(id, CancellationToken.None)).Select(input => input.Text)));
        Assert.Equal($"{expected},draft", string.Join(',', Assert.Single(published).SavedInputs!.Select(input => input.Text)));
        // What is queued later still goes behind, wherever the others were moved to.
        Assert.Equal($"{expected},fourth,draft", string.Join(',', (await Queue(id, "fourth", true)).Select(input => input.Text)));
        List<string> sent = [];

        while (await inputs.SendNext(id, input =>
        {
            sent.Add(input.Text);
            return Task.FromResult(true);
        }, CancellationToken.None))
        {
        }

        Assert.Equal($"{expected},fourth", string.Join(',', sent));
    }

    [Fact]
    public async Task Move_RefusesWhatIsNotQueued()
    {
        SavedInput draft = Assert.Single(await Save(id, "draft", true));
        await Queue(id, "queued", true);
        published.Clear();

        foreach (Guid other in new[] { draft.Id, Guid.NewGuid() })
        {
            Assert.Equal("That input is no longer queued.", (await Assert.ThrowsAsync<RequestException>(() => inputs.Move(id, other, 1, CancellationToken.None))).Message);
        }

        Assert.Equal(["queued", "draft"], stored.Select(input => input.Text).ToList());
        Assert.Empty(published);
    }

    [Fact]
    public async Task Keep_AndEntriesStoredBeforeTheyHadOneHaveAutoCommitOn()
    {
        Assert.True(Assert.Single(await inputs.Keep(id, "kept", CancellationToken.None)).AutoCommit);

        SavedInput old = JsonSerializer.Deserialize<SavedInput>("{\"id\":\"0f8fad5b-d9cb-469f-a165-70867728950e\",\"text\":\"old\",\"time\":\"2026-01-01T00:00:00Z\"}", new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;

        Assert.True(old.AutoCommit);
        Assert.False(JsonSerializer.Deserialize<SavedInput>(JsonSerializer.Serialize(old with { AutoCommit = false }))!.AutoCommit);
    }

    [Fact]
    public async Task Save_DropsTheOldestSavedInputsBeforeAnyQueuedOne()
    {
        stored = [new SavedInput { Id = Guid.NewGuid(), Text = "queued long ago", Time = DateTimeOffset.UnixEpoch, IsQueued = true }, .. Enumerable.Range(1, 199).Select(index => new SavedInput { Id = Guid.NewGuid(), Text = $"saved {index}", Time = DateTimeOffset.UnixEpoch.AddMinutes(index) })];

        IReadOnlyList<SavedInput> saved = await Save(id, "newest", true);

        Assert.Equal(200, saved.Count);
        Assert.Equal(["queued long ago", "newest"], saved.Take(2).Select(input => input.Text).ToList());
        Assert.DoesNotContain(saved, input => input.Text == "saved 1");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n ")]
    public async Task Queue_RefusesAnEmptyInput(string text) => await Assert.ThrowsAsync<RequestException>(() => Queue(id, text, true));

    [Theory]
    [InlineData("")]
    [InlineData("   \n ")]
    public async Task Save_RefusesAnEmptyInput(string text)
    {
        await Assert.ThrowsAsync<RequestException>(() => Save(id, text, true));

        Assert.Empty(stored);
        Assert.Empty(published);
    }

    [Fact]
    public async Task Save_RefusesATooLongInputAndKeepsTheTextExactly()
    {
        await Assert.ThrowsAsync<RequestException>(() => Save(id, new string('x', 100001), true));

        await Save(id, "  indented\n\ttext  ", true);

        Assert.Equal("  indented\n\ttext  ", Assert.Single(stored).Text);
    }

    [Fact]
    public async Task Keep_SavesAPromptThatWillNotRunHoweverLongItIs()
    {
        string text = new('a', 150_000);

        IReadOnlyList<SavedInput> saved = await inputs.Keep(id, text, CancellationToken.None);

        Assert.Equal(text, Assert.Single(saved).Text);
    }

    [Fact]
    public async Task Save_DropsTheOldestEntriesBeyondTheLimit()
    {
        for (int number = 1; number <= 202; number++)
        {
            await Save(id, $"entry {number}", true);
        }

        Assert.Equal(200, stored.Count);
        Assert.DoesNotContain(stored, input => input.Text is "entry 1" or "entry 2");
        Assert.Equal("entry 202", (await inputs.List(id, CancellationToken.None))[0].Text);
    }

    [Fact]
    public async Task EveryCall_RefusesAnUnknownWorkspace()
    {
        Guid other = Guid.NewGuid();
        workspaces.Setup(x => x.Get(other, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("No such workspace."));

        await Assert.ThrowsAsync<RequestException>(() => inputs.List(other, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => Save(other, "x", true));
        await Assert.ThrowsAsync<RequestException>(() => inputs.Move(other, Guid.NewGuid(), 1, CancellationToken.None));
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 400 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Transcribe_AddsAnEntryBeingConvertedAtOnceAndFillsItWithTheTextAsAnOrdinarySavedInputWhenDone()
    {
        TaskCompletionSource<string> heard = new();
        speech.Setup(x => x.Transcribe("AQ==", It.IsAny<CancellationToken>())).Returns(heard.Task);

        IReadOnlyList<SavedInput> started = await inputs.Transcribe(id, "AQ==", CancellationToken.None);

        SavedInput entry = Assert.Single(started);
        Assert.Equal((true, string.Empty, null, false), (entry.IsConverting, entry.Text, entry.Error, entry.IsReady));
        Assert.Empty(stored);
        Assert.Equal(entry, Assert.Single(await inputs.List(id, CancellationToken.None)));
        Assert.Single(published);

        heard.SetResult("  hello there ");
        await Until(() => stored.Count == 1);

        SavedInput saved = Assert.Single(stored);
        Assert.Equal((entry.Id, "hello there", false, true, entry.Time), (saved.Id, saved.Text, saved.IsConverting, saved.IsReady, saved.Time));
        Assert.Equal("hello there", Assert.Single(published[^1].SavedInputs!).Text);
    }

    [Fact]
    public async Task Transcribe_KeepsTheReasonOfAFailureInTheEntryUntilItIsDiscarded()
    {
        speech.Setup(x => x.Transcribe(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("Voice input is not set up on the server."));

        IReadOnlyList<SavedInput> started = await inputs.Transcribe(id, "AQ==", CancellationToken.None);
        await Until(() => published.Count == 2);

        SavedInput failed = Assert.Single(published[^1].SavedInputs!);
        Assert.Equal((started[0].Id, false, "Voice input is not set up on the server.", true), (failed.Id, failed.IsConverting, failed.Error, failed.HasError));
        Assert.Empty(stored);
        await Assert.ThrowsAsync<RequestException>(() => inputs.Queue(id, new InputOptions { Text = "x" }, failed.Id, CancellationToken.None));

        IReadOnlyList<SavedInput> left = await inputs.Discard(id, failed.Id, CancellationToken.None);

        Assert.Empty(left);
        Assert.Empty(await inputs.List(id, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Transcribe_SaysSoWhenTheTextCannotBeSavedInsteadOfLeavingTheEntryConverting(bool deniedAccess)
    {
        speech.Setup(x => x.Transcribe(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("hello there");
        Exception failure = deniedAccess ? new UnauthorizedAccessException("denied") : new IOException("disk full");
        store.Setup(x => x.SaveInputs(id, It.IsAny<IReadOnlyList<SavedInput>>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        IReadOnlyList<SavedInput> started = await inputs.Transcribe(id, "AQ==", CancellationToken.None);
        await Until(() => published.Count == 2);

        SavedInput failed = Assert.Single(published[^1].SavedInputs!);
        Assert.Equal((started[0].Id, false, $"The text could not be saved: {failure.Message}"), (failed.Id, failed.IsConverting, failed.Error));
        Assert.Empty(stored);
    }

    [Theory]
    [InlineData("   ", "Nothing was heard.")]
    public async Task Transcribe_MakesNothingHeardAFailureAndNeverSavesAnEmptyInput(string heard, string expected)
    {
        speech.Setup(x => x.Transcribe(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(heard);

        await inputs.Transcribe(id, "AQ==", CancellationToken.None);
        await Until(() => published.Count == 2);

        Assert.Equal(expected, Assert.Single(published[^1].SavedInputs!).Error);
        Assert.Empty(stored);
    }

    [Fact]
    public async Task Transcribe_ReportsAnEngineThatFailedUnexpectedlyWithoutTheDetails()
    {
        speech.Setup(x => x.Transcribe(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("secret path /x/y"));

        await inputs.Transcribe(id, "AQ==", CancellationToken.None);
        await Until(() => published.Count == 2);

        Assert.Equal("The speech could not be turned into text.", Assert.Single(published[^1].SavedInputs!).Error);
    }

    [Fact]
    public async Task Discard_CancelsAConversionThatIsRunningAndNeverSavesItsResult()
    {
        CancellationToken seen = default;
        TaskCompletionSource<string> heard = new();
        speech.Setup(x => x.Transcribe(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns((string _, CancellationToken cancellation) =>
        {
            seen = cancellation;
            return heard.Task;
        });
        IReadOnlyList<SavedInput> started = await inputs.Transcribe(id, "AQ==", CancellationToken.None);
        published.Clear();

        IReadOnlyList<SavedInput> left = await inputs.Discard(id, started[0].Id, CancellationToken.None);
        heard.SetResult("too late");
        await Task.Delay(100);

        Assert.True(seen.IsCancellationRequested);
        Assert.Empty(left);
        Assert.Empty(stored);
        Assert.Empty(Assert.Single(published).SavedInputs!);
    }

    [Fact]
    public async Task Discard_RemovesAStoredEntryAndIgnoresOneThatIsGone()
    {
        IReadOnlyList<SavedInput> saved = await Save(id, "drop", true);
        published.Clear();

        Assert.Empty(await inputs.Discard(id, saved[0].Id, CancellationToken.None));
        Assert.Empty(stored);
        Assert.Single(published);

        Assert.Empty(await inputs.Discard(id, saved[0].Id, CancellationToken.None));
        Assert.Single(published);
    }

    [Fact]
    public async Task Transcribe_RefusesAnEmptyRecordingAndAnUnknownWorkspace()
    {
        Guid other = Guid.NewGuid();
        workspaces.Setup(x => x.Get(other, It.IsAny<CancellationToken>())).ThrowsAsync(new RequestException("No such workspace."));

        await Assert.ThrowsAsync<RequestException>(() => inputs.Transcribe(id, " ", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => inputs.Transcribe(other, "AQ==", CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => inputs.Discard(other, Guid.NewGuid(), CancellationToken.None));
        Assert.Empty(published);
    }

    [Fact]
    public async Task Save_KeepsAnEntryBeingConvertedInTheListItPublishes()
    {
        speech.Setup(x => x.Transcribe(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(new TaskCompletionSource<string>().Task);
        await inputs.Transcribe(id, "AQ==", CancellationToken.None);

        IReadOnlyList<SavedInput> saved = await Save(id, "typed", true);

        Assert.Equal([true, false], saved.Select(input => input.IsConverting).OrderByDescending(converting => converting));
        Assert.Equal(2, published[^1].SavedInputs!.Count);
    }

    [Fact]
    public async Task Queue_RefusesMoreThanTheLimitAndSavingBesideAFullQueueLosesNothing()
    {
        stored = [.. Enumerable.Range(1, 200).Select(index => new SavedInput { Id = Guid.NewGuid(), Text = $"queued {index}", Time = DateTimeOffset.UnixEpoch.AddMinutes(index), IsQueued = true })];

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => Queue(id, "one more", true));
        IReadOnlyList<SavedInput> saved = await Save(id, "kept", true);

        Assert.Equal("200 inputs are queued already.", refused.Message);
        Assert.Equal(201, saved.Count);
        Assert.Equal("kept", saved[^1].Text);
    }

    [Fact]
    public async Task SendNext_NeverSendsAnInputTwiceThoughItCouldNotBeTakenOffTheDisk()
    {
        await Queue(id, "once", true);
        store.Setup(x => x.SaveInputs(id, It.IsAny<IReadOnlyList<SavedInput>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("disk full"));

        Assert.True(await inputs.SendNext(id, _ => Task.FromResult(true), CancellationToken.None));

        Assert.False(await inputs.SendNext(id, _ => throw new InvalidOperationException("Sent it again."), CancellationToken.None));
        Assert.Empty(await inputs.List(id, CancellationToken.None));
        Assert.Empty(inputs.Waiting);
    }

    [Fact]
    public async Task Forget_StopsCountingTheQueueOfAWorkspace()
    {
        await Queue(id, "left", true);

        inputs.Forget(id);

        Assert.Empty(inputs.Waiting);
        Assert.False(inputs.HasQueued(id));
    }
    [Fact]
    public async Task Queue_InPlaceOfAQueuedInput_KeepsItsPlaceAndTakesWhatWasChosen()
    {
        await Queue(id, "first", false);
        SavedInput second = (await Queue(id, "second", true))[1];
        SavedInput first = (await inputs.List(id, CancellationToken.None))[0];

        IReadOnlyList<SavedInput> changed = await inputs.Queue(id, new InputOptions { Text = "first, reworded", Repeat = new LoopSettings { Prompt = "other", Condition = LoopCondition.Runs, Runs = 3 } }, first.Id, CancellationToken.None);

        Assert.Equal(first with { Text = "first, reworded", AutoCommit = true, Repeat = new LoopSettings { Prompt = "first, reworded", Condition = LoopCondition.Runs, Runs = 3, AutoCommit = true } }, changed[0]);
        Assert.Equal(second, changed[1]);
        Assert.Equal(changed, stored);
        Assert.Equal(changed, published[^1].SavedInputs);
    }

    [Fact]
    public async Task QueueAndSave_InPlaceOfAnInput_MoveItBetweenTheDraftsAndTheQueue()
    {
        SavedInput draft = Assert.Single(await Save(id, "draft", true));
        await Queue(id, "queued", true);

        IReadOnlyList<SavedInput> queued = await inputs.Queue(id, new InputOptions { Text = "draft" }, draft.Id, CancellationToken.None);

        Assert.Equal([("queued", true), ("draft", true)], queued.Select(input => (input.Text, input.IsQueued)).ToList());
        Assert.Equal(draft.Id, queued[1].Id);

        IReadOnlyList<SavedInput> drafted = await inputs.Save(id, new InputOptions { Text = "draft", AutoCommit = false }, draft.Id, CancellationToken.None);

        Assert.Equal([("queued", true), ("draft", false)], drafted.Select(input => (input.Text, input.IsQueued)).ToList());
        Assert.False(drafted[1].AutoCommit);
    }

    [Fact]
    public async Task QueueAndSave_RefuseToReplaceAnInputThatIsGone()
    {
        Assert.Equal("That input is no longer there.", (await Assert.ThrowsAsync<RequestException>(() => inputs.Queue(id, new InputOptions { Text = "x" }, Guid.NewGuid(), CancellationToken.None))).Message);
        Assert.Equal("That input is no longer there.", (await Assert.ThrowsAsync<RequestException>(() => inputs.Save(id, new InputOptions { Text = "x" }, Guid.NewGuid(), CancellationToken.None))).Message);
        Assert.Empty(stored);
        Assert.Empty(published);
    }

    [Fact]
    public async Task Save_KeepsThePartsOnlyWhenTheyMakeTheText()
    {
        PromptPart saved = new() { SavedPromptId = Guid.NewGuid(), Name = "Review", Text = "Review it" };

        SavedInput kept = Assert.Single(await inputs.Save(id, new InputOptions { Text = "Review it", Parts = [saved] }, null, CancellationToken.None));
        SavedInput dropped = (await inputs.Save(id, new InputOptions { Text = "Something else", Parts = [saved] }, null, CancellationToken.None))[0];

        Assert.Equal([saved], kept.Parts);
        Assert.Null(dropped.Parts);
    }

    [Fact]
    public async Task SendNext_SetsAsideAsADraftWhatCannotRun()
    {
        await Queue(id, "late", true);
        await Queue(id, "next", true);

        Assert.True(await inputs.SendNext(id, _ => Task.FromResult(false), CancellationToken.None));

        Assert.Equal([("next", true), ("late", false)], (await inputs.List(id, CancellationToken.None)).Select(input => (input.Text, input.IsQueued)).ToList());
    }

    [Fact]
    public async Task PlaceLoop_PutsTheNextRunFirstAndThenChangesItWhereItStands()
    {
        await Queue(id, "first", false);
        published.Clear();

        await Place("round");
        SavedInput placed = stored[0];
        Assert.Equal(("round", true, true), (placed.Text, placed.IsLoop, placed.IsQueued));
        await inputs.Move(id, placed.Id, 1, CancellationToken.None);
        published.Clear();

        await Place("round");
        Assert.Empty(published);

        await Place("changed");
        Assert.Equal(["first", "changed"], stored.Select(input => input.Text).ToList());
        Assert.Equal((placed.Id, placed.Time), (stored[1].Id, stored[1].Time));
        Assert.Single(published);

        await Place(null);
        await Place(null);
        Assert.Equal(["first"], stored.Select(input => input.Text).ToList());
        Assert.Equal(2, published.Count);
    }

    [Fact]
    public async Task TheNextRunOfALoop_IsNotSentNorCountedAndHoldsWhatIsBehindIt()
    {
        await Place("round");
        Assert.False(inputs.HasQueued(id));
        Assert.False(inputs.WantsCommit(id));
        Assert.Empty(inputs.Waiting);

        SavedInput behind = (await Queue(id, "behind", true))[1];

        Assert.True(inputs.HasQueued(id));
        Assert.False(inputs.IsAhead(id));
        Assert.False(await inputs.SendNext(id, _ => Task.FromResult(true), CancellationToken.None));
        Assert.Equal(["round", "behind"], stored.Select(input => input.Text).ToList());

        await inputs.Move(id, behind.Id, -1, CancellationToken.None);

        Assert.True(inputs.IsAhead(id));
        Assert.True(await inputs.SendNext(id, _ => Task.FromResult(true), CancellationToken.None));
        Assert.False(inputs.IsAhead(id));
        Assert.Equal(["round"], stored.Select(input => input.Text).ToList());
    }

    [Fact]
    public async Task ARepeatedInput_GoesNoFurtherAheadThanRightBehindTheNextRunOfTheLoopThatRuns()
    {
        await Place("round");
        SavedInput once = (await Queue(id, "once", true))[1];
        IReadOnlyList<SavedInput> queued = await inputs.Queue(id, new InputOptions { Text = "again", Repeat = new LoopSettings { Prompt = "again" } }, null, CancellationToken.None);
        Guid run = queued[0].Id;
        Guid again = queued[2].Id;

        // Ahead of the run directly, or by taking the run past it.
        await Assert.ThrowsAsync<RequestException>(() => inputs.Move(id, again, -2, CancellationToken.None));
        await inputs.Move(id, again, -1, CancellationToken.None);
        await Assert.ThrowsAsync<RequestException>(() => inputs.Move(id, run, 1, CancellationToken.None));
        Assert.Equal(["round", "again", "once"], stored.Select(input => input.Text).ToList());

        await inputs.Move(id, once.Id, -2, CancellationToken.None);
        IReadOnlyList<SavedInput> repeated = await inputs.Queue(id, new InputOptions { Text = "once repeated", Repeat = new LoopSettings { Prompt = "once repeated" } }, once.Id, CancellationToken.None);

        Assert.Equal(["round", "once repeated", "again"], repeated.Select(input => input.Text).ToList());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheNextRunThatIsQueuedOrKeptAsSomethingElse_IsNoLongerTheLoops(bool queue)
    {
        await Place("round");
        InputOptions other = new() { Text = "once" };

        IReadOnlyList<SavedInput> saved = queue ? await inputs.Queue(id, other, stored[0].Id, CancellationToken.None) : await inputs.Save(id, other, stored[0].Id, CancellationToken.None);

        Assert.Equal(("once", queue, false), (saved.Single().Text, saved.Single().IsQueued, saved.Single().IsLoop));
    }

    private Task Place(string? text) => inputs.PlaceLoop(id, () => text is null ? null : new SavedInput { Id = Guid.NewGuid(), Text = text, Time = DateTimeOffset.UtcNow, Repeat = new LoopSettings { Prompt = text } }, CancellationToken.None);

    private Task<IReadOnlyList<SavedInput>> Queue(Guid workspace, string text, bool commit) => inputs.Queue(workspace, new InputOptions { Text = text, AutoCommit = commit }, null, CancellationToken.None);

    private Task<IReadOnlyList<SavedInput>> Save(Guid workspace, string text, bool commit) => inputs.Save(workspace, new InputOptions { Text = text, AutoCommit = commit }, null, CancellationToken.None);

}
