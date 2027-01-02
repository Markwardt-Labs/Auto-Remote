namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Slows down guessing at the access key by limiting how many wrong ones an address may present.
/// </summary>
internal interface IKeyThrottle
{
    /// <summary>
    /// Tries a key that a client presented, unless its address presented too many wrong ones lately.
    /// </summary>
    /// <param name="address">Where the client connects from.</param>
    /// <param name="matches">Checks the key.</param>
    /// <returns>Whether the key is right, or <see langword="null" /> when it was not tried.</returns>
    bool? Try(IPAddress address, Func<bool> matches);
}

/// <inheritdoc />
internal sealed class KeyThrottle(TimeProvider time) : IKeyThrottle
{
    private readonly int limit = 10;

    private readonly TimeSpan window = TimeSpan.FromMinutes(1);

    private readonly int remembered = 1000;

    private readonly Dictionary<IPAddress, Queue<DateTimeOffset>> failures = [];

    private readonly Lock gate = new();

    /// <inheritdoc />
    public bool? Try(IPAddress address, Func<bool> matches)
    {
        // The key is checked under the lock, so that guesses sent at once count one by one.
        lock (gate)
        {
            DateTimeOffset now = time.GetUtcNow();

            if (failures.TryGetValue(address, out Queue<DateTimeOffset>? recent))
            {
                while (recent.Count > 0 && now - recent.Peek() >= window)
                {
                    recent.Dequeue();
                }

                if (recent.Count >= limit)
                {
                    return null;
                }
            }

            if (matches())
            {
                return true;
            }

            if (recent is null)
            {
                Sweep(now);
                recent = failures[address] = new();
            }

            recent.Enqueue(now);
            return false;
        }
    }

    private void Sweep(DateTimeOffset now)
    {
        if (failures.Count < remembered)
        {
            return;
        }

        foreach (IPAddress stale in failures.Where(pair => pair.Value.All(failed => now - failed >= window)).Select(pair => pair.Key).ToList())
        {
            failures.Remove(stale);
        }
    }
}
