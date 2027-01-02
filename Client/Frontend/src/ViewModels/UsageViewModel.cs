namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The usage limits of the AI service of the focused workspace, kept up to date while one is focused.
/// </summary>
internal sealed class UsageViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// Initializes a view model that reads the limits of a server.
    /// </summary>
    /// <param name="connection">The connection to the server.</param>
    /// <param name="interval">The time between reads; a minute by default.</param>
    public UsageViewModel(IServerConnection connection, TimeSpan? interval = null)
    {
        this.connection = connection;
        this.interval = interval ?? TimeSpan.FromMinutes(1);
        // What is shown is from before the connection was lost.
        connection.Reconnected += Reconnected;
    }

    private readonly IServerConnection connection;

    private readonly CancellationTokenSource stopping = new();

    private readonly TimeSpan interval;

    private AiService? service;

    private string? account;

    private UsageStatus? status;

    private bool polling;

    private string? revealed;

    /// <summary>
    /// Gets the name of the AI service whose limits are shown.
    /// </summary>
    public string ServiceName => (service ?? AiService.ClaudeCode).Label();

    /// <summary>
    /// Gets a value indicating whether the service reported any limit.
    /// </summary>
    public bool HasLimits => Windows.Count > 0;

    /// <summary>
    /// Gets every window the service reports: those for all models first and then those for some, the shortest first among each.
    /// </summary>
    public IReadOnlyList<UsageLine> Windows => [.. (status?.Windows ?? []).OrderBy(window => window.Scope is not null).ThenBy(window => window.Scope, StringComparer.Ordinal).ThenBy(window => window.WindowMinutes > 0 ? window.WindowMinutes : int.MaxValue).Select(Line)];

    /// <summary>
    /// Gets the pace that colors the usage icon: <c>High</c> or <c>VeryHigh</c> when the session window (the shortest one, which is the week when the service reports no session) is over an even pace, otherwise <c>Even</c>.
    /// </summary>
    public string IconPace
    {
        get
        {
            UsagePace pace = Session?.Pace(DateTimeOffset.UtcNow) ?? UsagePace.Even;
            return (pace is UsagePace.High or UsagePace.VeryHigh ? pace : UsagePace.Even).ToString();
        }
    }

    /// <summary>
    /// Shows the limits of an AI service and keeps them up to date, or stops showing any.
    /// </summary>
    /// <param name="service">The AI service, or <see langword="null" /> when no workspace is focused.</param>
    /// <param name="account">The account the workspace works with, or <see langword="null" /> for the sign-in of the server's computer.</param>
    /// <returns>A task that completes once the first read has finished.</returns>
    public async Task Show(AiService? service, string? account = null)
    {
        if (this.service != service || this.account != account)
        {
            this.service = service;
            this.account = account;
            status = null;
            revealed = null;
            RaiseAll();
        }

        if (service is null)
        {
            return;
        }

        if (!polling)
        {
            polling = true;
            _ = Poll();
        }

        await Refresh();
    }

    /// <summary>
    /// Stops keeping the limits up to date.
    /// </summary>
    public void Dispose()
    {
        connection.Reconnected -= Reconnected;
        stopping.Cancel();
        stopping.Dispose();
    }

    private void Reconnected() => _ = Refresh();

    private async Task Poll()
    {
        using PeriodicTimer timer = new(interval);
        CancellationToken stopped = stopping.Token;

        try
        {
            while (await timer.WaitForNextTickAsync(stopped))
            {
                await Refresh();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task Refresh()
    {
        if (service is not { } asked || stopping.IsCancellationRequested)
        {
            return;
        }

        try
        {
            string? of = account;
            UsageStatus? read = of is null ? await connection.GetUsage(asked, stopping.Token) : await connection.GetUsage(asked, of, stopping.Token);

            if (service == asked && account == of)
            {
                status = read;
                RaiseAll();
            }
        }
        // Whatever a read fails with, the reading goes on: the connection reopens by itself, and reading that had ended would never start again.
        catch (Exception)
        {
        }
    }

    private UsagePeriod? Session => status?.Windows.Where(window => window.WindowMinutes > 0).MinBy(window => window.WindowMinutes);

    private UsageLine Line(UsagePeriod period)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        int? passed = period.PercentPassed(now) is { } share ? (int)share : null;
        string? reset = period.ResetsAt is { } resets ? $"Resets {resets.ToStamp(now)}" : null;

        return new()
        {
            Name = period.Scope is { } scope && status!.Windows.Count(window => window.Scope == scope) == 1 ? scope : period.Name,
            IsScoped = period.Scope is not null,
            Used = Math.Clamp(period.PercentUsed, 0, 100),
            Percent = $"{Math.Round(period.PercentUsed):0}%",
            IsHigh = period.PercentUsed >= 90,
            Passed = passed,
            Said = $"{Math.Round(period.PercentUsed):0}% used{(passed is null ? null : $", {passed}% of time passed")}",
            Left = period.ResetsAt is { } end ? Left(end - now) : string.Empty,
            Reset = reset,
            IsRevealed = reset is not null && revealed == period.Name,
            Reveal = new AsyncCommand(_ =>
            {
                revealed = revealed == period.Name ? null : period.Name;
                Raise(nameof(Windows));
                return Task.CompletedTask;
            })
        };
    }

    // In as few characters as say it.
    private string Left(TimeSpan left)
    {
        left = left > TimeSpan.Zero ? left : TimeSpan.Zero;
        return left.TotalDays >= 1 ? $"{left.Days}d {left.Hours}h" : left.TotalHours >= 1 ? $"{left.Hours}h {left.Minutes}m" : $"{left.Minutes}m";
    }

    private void RaiseAll()
    {
        Raise(nameof(ServiceName));
        Raise(nameof(HasLimits));
        Raise(nameof(Windows));
        Raise(nameof(IconPace));
    }
}
