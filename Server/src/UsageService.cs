namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Reads how much of the subscription of an AI provider is used, from the provider's own report.
/// </summary>
internal interface IUsageService
{
    /// <summary>
    /// Reads the usage limits of a provider as of at most a minute ago, so asking often costs nothing.
    /// </summary>
    /// <param name="source">The AI provider.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The limits the provider reports; without any windows when it reports none or could not be read.</returns>
    Task<UsageStatus> Get(UsageSource source, CancellationToken cancellation);

    /// <summary>
    /// Takes the limits a prompt of a workspace reported, which are as good as a reading and cost nothing.
    /// </summary>
    /// <param name="source">The AI provider.</param>
    /// <param name="windows">The limits.</param>
    void Note(UsageSource source, IReadOnlyList<PromptWindow> windows);

    /// <summary>
    /// Reads the usage limits of a provider right now, whatever was read before.
    /// </summary>
    /// <param name="source">The AI provider.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The limits the provider reports, or <see langword="null" /> when they could not be read, for example because its tool cannot be started.</returns>
    Task<UsageStatus?> Refresh(UsageSource source, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class UsageService(IPrompterHost host, TimeProvider? time = null) : IUsageService
{
    private readonly ConcurrentDictionary<UsageSource, Cached> cache = new();

    private readonly SemaphoreSlim reading = new(1, 1);

    // Short of the minute between the reads of a client, and counted from when a read began, so that each of them gets a new reading and not the one its last ask made.
    private readonly TimeSpan lifetime = TimeSpan.FromSeconds(55);

    private readonly TimeSpan retry = TimeSpan.FromSeconds(10);

    private readonly TimeProvider clock = time ?? TimeProvider.System;

    /// <inheritdoc />
    public void Note(UsageSource source, IReadOnlyList<PromptWindow> windows) => cache[source] = new Cached(Status(source, windows), clock.GetUtcNow() + lifetime);

    /// <inheritdoc />
    public async Task<UsageStatus?> Refresh(UsageSource source, CancellationToken cancellation)
    {
        await reading.WaitAsync(cancellation);

        try
        {
            DateTimeOffset began = clock.GetUtcNow();
            UsageStatus? read = await Read(source, cancellation);

            if (read is not null)
            {
                cache[source] = new Cached(read, began + lifetime);
            }

            return read;
        }
        finally
        {
            reading.Release();
        }
    }

    /// <inheritdoc />
    public async Task<UsageStatus> Get(UsageSource source, CancellationToken cancellation)
    {
        await reading.WaitAsync(cancellation);

        try
        {
            DateTimeOffset began = clock.GetUtcNow();

            if (cache.TryGetValue(source, out Cached? known) && began < known.Until)
            {
                return known.Status;
            }

            UsageStatus? read = await Read(source, cancellation);
            Cached next = read is null ? new Cached(known?.Status ?? new UsageStatus { Service = source.Service, Account = source.Account }, clock.GetUtcNow() + retry) : new Cached(read, began + lifetime);
            cache[source] = next;
            return next.Status;
        }
        finally
        {
            reading.Release();
        }
    }

    private async Task<UsageStatus?> Read(UsageSource source, CancellationToken cancellation)
    {
        try
        {
            IReadOnlyList<PromptWindow> windows = await host.Prompter.GetWindows(source.Account is { } account ? host.AccountSetup(source.Service, account) : host.Setup(source.Service), cancellation);
            return Status(source, windows);
        }
        catch (Exception exception) when (exception is PromptException or ArgumentException or RequestException)
        {
            cancellation.ThrowIfCancellationRequested();
            return null;
        }
    }

    private UsageStatus Status(UsageSource source, IReadOnlyList<PromptWindow> windows) => new() { Service = source.Service, Account = source.Account, Windows = [.. windows.Select(Period)] };

    private UsagePeriod Period(PromptWindow window)
    {
        bool passed = window.ResetsAt is { } reset && reset <= clock.GetUtcNow();
        return new UsagePeriod { Name = window.Name, PercentUsed = passed ? 0 : Math.Round(window.Used * 100, 1), WindowMinutes = (int)(window.Length?.TotalMinutes ?? 0), Scope = window.Scope, ResetsAt = passed ? null : window.ResetsAt };
    }

    private sealed record Cached(UsageStatus Status, DateTimeOffset Until);
}
