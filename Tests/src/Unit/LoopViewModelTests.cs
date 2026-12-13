namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class LoopViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };

    private readonly DateTimeOffset now = new(2026, 11, 3, 15, 0, 0, TimeSpan.Zero);

    private LoopViewModel Opened()
    {
        Windows();
        LoopViewModel panel = Panel();
        panel.Prepare().GetAwaiter().GetResult();
        return panel;
    }

    private LoopViewModel Panel() => new(connection.Object, workspace);

    private void Windows(params string[] names) => connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [.. names.Select(name => new UsagePeriod { Name = name, PercentUsed = 10, WindowMinutes = 300 })] });

    [Fact]
    public void Build_SendsThePromptItIsGivenUncommittedAndRunsForeverBackToBackWhenAsked()
    {
        LoopViewModel panel = Opened();
        panel.IntervalMinutes = 0;

        LoopSettings built = panel.Build(now, "check the logs");

        Assert.Equal(("check the logs", 0, LoopCondition.Forever, false), (built.Prompt, built.IntervalSeconds, built.Condition, built.AutoCommit));
    }

    [Fact]
    public void Build_TurnsTheMinutesIntoSecondsAndTheConditionIntoItsParameters()
    {
        LoopViewModel panel = Opened();
        panel.IntervalMinutes = 2.5m;

        panel.SelectedCondition = panel.Conditions.Single(choice => choice.Condition == LoopCondition.Runs);
        panel.Runs = 7;
        LoopSettings runs = panel.Build(now, "go");
        panel.SelectedCondition = panel.Conditions.Single(choice => choice.Condition == LoopCondition.ForDuration);
        panel.Hours = 2;
        panel.Minutes = 30;
        LoopSettings duration = panel.Build(now, "go");

        Assert.Equal((150, LoopCondition.Runs, 7), (runs.IntervalSeconds, runs.Condition, runs.Runs));
        Assert.Equal((LoopCondition.ForDuration, 9000), (duration.Condition, duration.DurationSeconds));
    }

    [Fact]
    public void Build_EndsAtTheChosenDateAndTime()
    {
        LoopViewModel panel = Opened();
        panel.SelectedCondition = panel.Conditions.Single(choice => choice.Condition == LoopCondition.UntilTime);
        DateTimeOffset local = new(new DateTime(2026, 11, 3, 15, 0, 0));

        panel.EndDate = new DateTimeOffset(new DateTime(2026, 11, 3));
        panel.EndTime = new TimeSpan(17, 30, 0);
        DateTimeOffset today = panel.Build(local, "go").Until!.Value;
        panel.EndDate = new DateTimeOffset(new DateTime(2026, 11, 6));
        panel.EndTime = new TimeSpan(9, 0, 0);
        DateTimeOffset later = panel.Build(local, "go").Until!.Value;

        Assert.Equal(new DateTime(2026, 11, 3, 17, 30, 0), today.LocalDateTime);
        Assert.Equal(new DateTime(2026, 11, 6, 9, 0, 0), later.LocalDateTime);
    }

    [Theory]
    [InlineData(0, 15, "Choose a time ahead.")]
    [InlineData(-1, 17, "Choose a time ahead.")]
    [InlineData(25, 17, "The loop must end within the next 24 days.")]
    [InlineData(null, 17, "Choose the date and time the loop ends.")]
    [InlineData(1, null, "Choose the date and time the loop ends.")]
    public void Build_RefusesAnEndThatIsNoneIsPastOrIsTooFarOff(int? days, int? hour, string message)
    {
        LoopViewModel panel = Opened();
        panel.SelectedCondition = panel.Conditions.Single(choice => choice.Condition == LoopCondition.UntilTime);
        DateTimeOffset local = new(new DateTime(2026, 11, 3, 15, 0, 0));
        panel.EndDate = days is { } ahead ? new DateTimeOffset(new DateTime(2026, 11, 3).AddDays(ahead)) : null;
        panel.EndTime = hour is { } chosen ? new TimeSpan(chosen, 0, 0) : null;

        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => panel.Build(local, "go")).Message);
    }

    [Fact]
    public async Task Prepare_EndsAtTheNextElevenInTheEveningUntilAnotherTimeIsChosen()
    {
        Windows();
        LoopViewModel panel = Panel();
        DateTime before = DateTime.Now;

        await panel.Prepare();

        DateTime end = panel.EndDate!.Value.Date + panel.EndTime!.Value;
        Assert.Equal(new TimeSpan(23, 0, 0), panel.EndTime);
        Assert.InRange(end, before, before.AddDays(1).AddMinutes(1));
    }

    [Theory]
    [InlineData(LoopCondition.Forever, "", null, "nothing for the loop to send")]
    [InlineData(LoopCondition.Runs, "go", 0, "at least one run")]
    [InlineData(LoopCondition.ForDuration, "go", 0, "between a minute and 24 days")]
    public void Build_RefusesWhatIsMissing(LoopCondition condition, string prompt, int? amount, string expected)
    {
        LoopViewModel panel = Panel();
        panel.SelectedCondition = panel.Conditions.Single(choice => choice.Condition == condition);
        panel.Runs = amount;
        panel.Hours = 0;
        panel.Minutes = 0;

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => panel.Build(now, prompt));

        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public void Build_TakesAnEmptyIntervalAsZero()
    {
        LoopViewModel panel = Opened();
        panel.IntervalMinutes = null;

        Assert.Equal(0, panel.Build(now, "go").IntervalSeconds);
        Assert.Null(panel.IntervalMinutes);
    }

    [Fact]
    public void Build_RefusesAnIntervalOutOfRange()
    {
        LoopViewModel panel = Opened();
        panel.IntervalMinutes = 2000;

        Assert.Contains("between 0 and 1440", Assert.Throws<InvalidOperationException>(() => panel.Build(now, "go")).Message);
    }

    [Fact]
    public async Task Prepare_OffersTheUsageWindowConditionOnlyWhenTheServiceReportsWindows()
    {
        Windows();
        LoopViewModel without = Panel();
        await without.Prepare();
        Windows("Session", "Week");
        LoopViewModel with = Panel();
        await with.Prepare();

        Assert.DoesNotContain(without.Conditions, choice => choice.Condition == LoopCondition.UntilWindow);
        Assert.Contains(with.Conditions, choice => choice.Condition == LoopCondition.UntilWindow);
        Assert.Equal(["Session", "Week"], with.Windows);
        Assert.Equal("Session", with.SelectedWindow);
    }

    [Fact]
    public async Task Prepare_StartsEveryFifteenMinutesUntilCancelledEvenAfterEarlierChanges()
    {
        Windows();
        LoopViewModel fresh = Opened();
        LoopSettings initial = fresh.Build(now, "go");
        LoopViewModel changed = Panel();
        changed.IntervalMinutes = 1;
        changed.SelectedCondition = changed.Conditions.Single(choice => choice.Condition == LoopCondition.Runs);

        await changed.Prepare();
        LoopSettings reset = changed.Build(now, "go");

        Assert.Equal((900, LoopCondition.Forever), (initial.IntervalSeconds, initial.Condition));
        Assert.Equal(initial, reset);
    }

    // The time of day an end shows as, which the time picker holds to the minute.
    private TimeSpan Shown(DateTimeOffset time) => new(time.ToLocalTime().Hour, time.ToLocalTime().Minute, 0);

    private LoopSettings Running(LoopCondition condition) => new()
    {
        Prompt = "go",
        IntervalSeconds = 100,
        Condition = condition,
        // Days ahead and with seconds, which the time picker can say neither of.
        Until = condition == LoopCondition.UntilTime ? now.AddDays(3).AddSeconds(42) : null,
        DurationSeconds = condition == LoopCondition.ForDuration ? 7290 : null,
        Runs = condition == LoopCondition.Runs ? 12 : null,
        Window = condition == LoopCondition.UntilWindow ? "Week" : null,
        Percent = condition == LoopCondition.UntilWindow ? 72.5 : null
    };

    [Theory]
    [InlineData(LoopCondition.Forever)]
    [InlineData(LoopCondition.UntilTime)]
    [InlineData(LoopCondition.ForDuration)]
    [InlineData(LoopCondition.Runs)]
    [InlineData(LoopCondition.UntilWindow)]
    public async Task Load_ShowsARunningLoopAndBuildsItAgainExactlyWhileNothingIsChanged(LoopCondition condition)
    {
        Windows("Session", "Week");
        LoopViewModel panel = Panel();
        LoopSettings running = Running(condition);

        await panel.Load(running);

        Assert.Equal(condition, panel.SelectedCondition.Condition);
        Assert.Equal(running, panel.Build(now, "go"));
    }

    [Fact]
    public async Task Load_FillsTheBoxesWithWhatTheLoopRunsWithAndWithTheUsualValuesForTheOtherWaysOfEnding()
    {
        Windows("Session", "Week");
        LoopViewModel panel = Panel();

        await panel.Load(Running(LoopCondition.ForDuration));

        Assert.Equal((100 / 60m, 2m, 1m, 5m, 90m, "Session"), (panel.IntervalMinutes, panel.Hours, panel.Minutes, panel.Runs, panel.Percent, panel.SelectedWindow));
        Assert.Equal(new TimeSpan(23, 0, 0), panel.EndTime);

        await panel.Load(Running(LoopCondition.UntilTime));

        Assert.Equal((Shown(now.AddDays(3)), 2m, 0m), (panel.EndTime, panel.Hours, panel.Minutes));
        Assert.Equal(now.AddDays(3).ToLocalTime().Date, panel.EndDate!.Value.Date);

        await panel.Load(Running(LoopCondition.UntilWindow));

        Assert.Equal(("Week", 72.5m), (panel.SelectedWindow, panel.Percent));
    }

    [Fact]
    public async Task Build_TakesAnEndThatWasChangedAsNewOnes()
    {
        Windows();
        LoopViewModel panel = Panel();
        await panel.Load(Running(LoopCondition.ForDuration));
        panel.Minutes = 30;
        LoopSettings longer = panel.Build(now, "go");
        await panel.Load(Running(LoopCondition.UntilTime));
        TimeSpan chosen = panel.EndTime!.Value.Add(TimeSpan.FromMinutes(5));
        panel.EndTime = chosen;
        LoopSettings later = panel.Build(now, "go");

        Assert.Equal(9000, longer.DurationSeconds);
        Assert.Equal(chosen, Shown(later.Until!.Value));
        // The date stays as it was.
        Assert.Equal(panel.EndDate!.Value.Date, later.Until!.Value.LocalDateTime.Date);
    }

    [Fact]
    public async Task Load_KeepsTheWindowTheLoopWatchesAlsoWhileTheServiceReportsNone()
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("down"));
        LoopViewModel panel = Panel();

        await panel.Load(Running(LoopCondition.UntilWindow));

        Assert.Equal(["Week"], panel.Windows);
        Assert.Equal(("Week", LoopCondition.UntilWindow), (panel.SelectedWindow, panel.SelectedCondition.Condition));
    }

    [Fact]
    public async Task Load_ShowsTheLoopAtOnceAndKeepsWhatIsChangedWhileTheWindowsAreRead()
    {
        TaskCompletionSource<UsageStatus> reading = new();
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).Returns(reading.Task);
        LoopViewModel panel = Panel();

        Task loading = panel.Load(Running(LoopCondition.Runs));
        Assert.Equal((LoopCondition.Runs, 12m), (panel.SelectedCondition.Condition, panel.Runs));
        panel.SelectedCondition = panel.Conditions.Single(choice => choice.Condition == LoopCondition.ForDuration);
        panel.Hours = 7;
        reading.SetResult(new UsageStatus { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "Week", PercentUsed = 1, WindowMinutes = 10080 }] });
        await loading;

        Assert.Equal((LoopCondition.ForDuration, 7m, "Week"), (panel.SelectedCondition.Condition, panel.Hours, panel.SelectedWindow));
        Assert.Contains(panel.Conditions, choice => choice.Condition == LoopCondition.UntilWindow);
    }

    [Fact]
    public async Task Prepare_ForgetsTheLoopThatWasShownBefore()
    {
        Windows();
        LoopViewModel panel = Panel();
        await panel.Load(Running(LoopCondition.ForDuration));

        await panel.Prepare();
        panel.SelectedCondition = panel.Conditions.Single(choice => choice.Condition == LoopCondition.ForDuration);
        panel.Hours = 2;
        panel.Minutes = 1;

        Assert.Equal(7260, panel.Build(now, "go").DurationSeconds);
    }
}
