namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class UsageViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private UsageStatus Status(double session, int sessionMinutesLeft, double week) => new()
    {
        Service = AiService.ClaudeCode,
        Windows =
        [
            new UsagePeriod { Name = "Session", PercentUsed = session, WindowMinutes = 300, ResetsAt = DateTimeOffset.UtcNow.AddMinutes(sessionMinutesLeft) },
            new UsagePeriod { Name = "Week", PercentUsed = week, WindowMinutes = 10080, ResetsAt = DateTimeOffset.UtcNow.AddDays(3) }
        ]
    };

    [Fact]
    public async Task Show_ListsEveryWindowTheServiceReportsWithItsShareAndHowLongUntilItResets()
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(Status(80, 150, 10) with { Windows = [.. Status(80, 150, 10).Windows, new UsagePeriod { Name = "Week (Opus)", PercentUsed = 0, WindowMinutes = 10080 }] });
        using UsageViewModel model = new(connection.Object);

        await model.Show(AiService.ClaudeCode);

        Assert.True(model.HasLimits);
        Assert.Equal("Claude Code", model.ServiceName);
        Assert.Equal(["Session", "Week", "Week (Opus)"], model.Windows.Select(line => line.Name).ToList());
        Assert.Equal(["80%", "10%", "0%"], model.Windows.Select(line => line.Percent).ToList());
        Assert.Equal([80, 10, 0], model.Windows.Select(line => line.Used).ToList());
        Assert.StartsWith("2h ", model.Windows[0].Left);
        Assert.StartsWith("2d ", model.Windows[1].Left);
        Assert.StartsWith("Resets ", model.Windows[0].Reset);
        Assert.Equal(string.Empty, model.Windows[2].Left);
        Assert.Null(model.Windows[2].Reset);
    }

    [Theory]
    [InlineData(300, 150, 50)]
    [InlineData(300, 75, 75)]
    [InlineData(0, 150, null)]
    [InlineData(300, null, null)]
    [InlineData(300, -5, null)]
    public async Task Show_MarksHowFarThroughItsTimeAWindowIsOnlyWhenThatCanBeTold(int length, int? left, int? passed)
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(One(new UsagePeriod { Name = "Session", PercentUsed = 40, WindowMinutes = length, ResetsAt = left is { } minutes ? DateTimeOffset.UtcNow.AddMinutes(minutes).AddSeconds(-1) : null }));
        using UsageViewModel model = new(connection.Object);

        await model.Show(AiService.ClaudeCode);

        Assert.Equal(passed, model.Windows[0].Passed);
        Assert.Equal(passed is null ? "40% used" : $"40% used, {passed}% of time passed", model.Windows[0].Said);
    }

    [Theory]
    [InlineData(2 * 1440 + 3 * 60, "2d 3h")]
    [InlineData(2 * 60 + 10, "2h 10m")]
    [InlineData(45, "45m")]
    [InlineData(-10, "0m")]
    public async Task Show_SaysInFewCharactersHowLongUntilAWindowResets(int minutes, string left)
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(One(new UsagePeriod { Name = "Session", PercentUsed = 1, WindowMinutes = 300, ResetsAt = DateTimeOffset.UtcNow.AddMinutes(minutes).AddSeconds(30) }));
        using UsageViewModel model = new(connection.Object);

        await model.Show(AiService.ClaudeCode);

        Assert.Equal(left, model.Windows[0].Left);
    }

    [Theory]
    [InlineData(89, false, 89, "89%")]
    [InlineData(90, true, 90, "90%")]
    [InlineData(120, true, 100, "120%")]
    public async Task Show_WarnsOfAWindowNearlyUsedUp(int used, bool high, int filled, string percent)
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(One(new UsagePeriod { Name = "Session", PercentUsed = used, WindowMinutes = 300 }));
        using UsageViewModel model = new(connection.Object);

        await model.Show(AiService.ClaudeCode);

        Assert.Equal(high, model.Windows[0].IsHigh);
        Assert.Equal(filled, model.Windows[0].Used);
        Assert.Equal(percent, model.Windows[0].Percent);
    }

    [Fact]
    public async Task Show_PutsTheWindowsForAllModelsFirstAndCallsThoseForSomeByTheirModels()
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(One(
            new UsagePeriod { Name = "Week (Sonnet)", PercentUsed = 1, WindowMinutes = 10080, Scope = "Sonnet" },
            new UsagePeriod { Name = "Unknown", PercentUsed = 1, WindowMinutes = 0 },
            new UsagePeriod { Name = "Week", PercentUsed = 1, WindowMinutes = 10080 },
            new UsagePeriod { Name = "Week (Opus)", PercentUsed = 1, WindowMinutes = 10080, Scope = "Opus" },
            new UsagePeriod { Name = "Session", PercentUsed = 1, WindowMinutes = 300 },
            new UsagePeriod { Name = "Session (Opus)", PercentUsed = 1, WindowMinutes = 300, Scope = "Opus" }));
        using UsageViewModel model = new(connection.Object);

        await model.Show(AiService.ClaudeCode);

        Assert.Equal(["Session", "Week", "Unknown", "Session (Opus)", "Week (Opus)", "Sonnet"], model.Windows.Select(line => line.Name).ToList());
        Assert.Equal([false, false, false, true, true, true], model.Windows.Select(line => line.IsScoped).ToList());
    }

    [Fact]
    public async Task Reveal_ShowsWhenOneWindowResetsAtATimeAndAnotherServiceForgetsIt()
    {
        connection.Setup(x => x.GetUsage(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(50, 150, 10));
        using UsageViewModel model = new(connection.Object);
        await model.Show(AiService.ClaudeCode);

        model.Windows[0].Reveal.Execute(null);

        Assert.Equal([true, false], model.Windows.Select(line => line.IsRevealed).ToList());
        model.Windows[1].Reveal.Execute(null);
        Assert.Equal([false, true], model.Windows.Select(line => line.IsRevealed).ToList());
        model.Windows[1].Reveal.Execute(null);
        Assert.Equal([false, false], model.Windows.Select(line => line.IsRevealed).ToList());
        model.Windows[0].Reveal.Execute(null);
        await model.Show(AiService.Codex);
        Assert.Equal([false, false], model.Windows.Select(line => line.IsRevealed).ToList());
    }

    private UsageStatus One(params UsagePeriod[] windows) => new() { Service = AiService.ClaudeCode, Windows = windows };

    [Fact]
    public async Task Show_FallsBackToTheWeekWhenThereIsNoSessionWindow()
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus
        {
            Service = AiService.ClaudeCode,
            Windows =
            [
                new UsagePeriod { Name = "Unknown", PercentUsed = 0, WindowMinutes = 0 },
                new UsagePeriod { Name = "Week", PercentUsed = 90, WindowMinutes = 10080, ResetsAt = DateTimeOffset.UtcNow.AddDays(5) }
            ]
        });
        using UsageViewModel model = new(connection.Object);

        await model.Show(AiService.ClaudeCode);

        Assert.Equal("VeryHigh", model.IconPace);
        Assert.Equal(["Week", "Unknown"], model.Windows.Select(line => line.Name).ToList());
        Assert.Equal(28, model.Windows[0].Passed);
    }

    [Fact]
    public async Task Show_ColorsTheIconByTheShortestWindowAndOnlyWhenItIsOver()
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus
        {
            Service = AiService.ClaudeCode,
            Windows =
            [
                new UsagePeriod { Name = "Week", PercentUsed = 100, WindowMinutes = 10080, ResetsAt = DateTimeOffset.UtcNow.AddDays(3) },
                new UsagePeriod { Name = "Session", PercentUsed = 80, WindowMinutes = 300, ResetsAt = DateTimeOffset.UtcNow.AddMinutes(150) }
            ]
        });
        using UsageViewModel model = new(connection.Object);

        await model.Show(AiService.ClaudeCode);

        Assert.Equal("VeryHigh", model.IconPace);
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(Status(50, 150, 100));
        await model.Show(AiService.ClaudeCode);
        Assert.Equal("Even", model.IconPace);
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(Status(10, 150, 100));
        await model.Show(AiService.ClaudeCode);
        Assert.Equal("Even", model.IconPace);
    }

    [Fact]
    public async Task Show_SwitchingServiceReadsTheNewServiceAndForgetsTheOld()
    {
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(Status(50, 150, 10));
        connection.Setup(x => x.GetUsage(AiService.Codex, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.Codex });
        using UsageViewModel model = new(connection.Object);
        await model.Show(AiService.ClaudeCode);

        await model.Show(AiService.Codex);

        Assert.Equal("OpenAI Codex", model.ServiceName);
        Assert.False(model.HasLimits);
        Assert.Equal("Even", model.IconPace);
        Assert.Empty(model.Windows);
    }

    [Fact]
    public async Task Show_KeepsTheLastLimitsWhenARefreshIsRefused()
    {
        connection.SetupSequence(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(Status(50, 150, 10)).ThrowsAsync(new RemoteException("busy"));
        using UsageViewModel model = new(connection.Object);
        await model.Show(AiService.ClaudeCode);

        await model.Show(AiService.ClaudeCode);

        Assert.Equal("50%", model.Windows[0].Percent);
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(SocketException))]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(InvalidDataException))]
    [InlineData(typeof(RemoteException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task Show_KeepsReadingAfterAReadFailsWithAnything(Type kind)
    {
        Exception failure = kind == typeof(SocketException) ? new SocketException() : (Exception)Activator.CreateInstance(kind, "the connection was lost")!;
        int reads = 0;
        TaskCompletionSource failed = new();
        double session = 12;
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).Returns(() =>
        {
            // The read after the first one fails, as one does that runs while the server is away.
            if (Interlocked.Increment(ref reads) is 2 or 3)
            {
                failed.TrySetResult();
                return Task.FromException<UsageStatus>(failure);
            }

            return Task.FromResult(Status(session, 150, 1));
        });
        using UsageViewModel model = new(connection.Object, TimeSpan.FromMilliseconds(10));
        await model.Show(AiService.ClaudeCode);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("12%", model.Windows[0].Percent);

        session = 45;

        await Until(() => model.Windows[0].Percent == "45%");
    }

    [Fact]
    public async Task Show_ReadsAgainAsSoonAsTheConnectionIsBack()
    {
        connection.SetupSequence(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(Status(12, 150, 1)).ReturnsAsync(Status(45, 150, 17));
        using UsageViewModel model = new(connection.Object, TimeSpan.FromHours(1));
        await model.Show(AiService.ClaudeCode);

        connection.Raise(x => x.Reconnected += null);

        Assert.Equal(["45%", "17%"], model.Windows.Select(line => line.Percent).ToList());
    }

    [Fact]
    public async Task Dispose_EndsTheReadingAlsoWhenTheConnectionComesBack()
    {
        int reads = 0;
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            Interlocked.Increment(ref reads);
            return Status(12, 150, 1);
        });
        UsageViewModel model = new(connection.Object, TimeSpan.FromMilliseconds(10));
        await model.Show(AiService.ClaudeCode);
        await Until(() => Volatile.Read(ref reads) > 2);

        model.Dispose();
        // A read that was starting as the view went may still be counted.
        await Task.Delay(50);
        int ended = Volatile.Read(ref reads);
        connection.Raise(x => x.Reconnected += null);
        await Task.Delay(100);

        Assert.Equal(ended, Volatile.Read(ref reads));
    }

    [Fact]
    public async Task Show_NothingShowsNoLimitsAndAsksNothing()
    {
        using UsageViewModel model = new(connection.Object);

        await model.Show(null);

        Assert.False(model.HasLimits);
        connection.Verify(x => x.GetUsage(It.IsAny<AiService>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
