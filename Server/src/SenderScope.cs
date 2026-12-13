namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Who the work sent at the moment comes from, so that its messages and activity can name them.
/// </summary>
internal interface ISenderScope
{
    /// <summary>
    /// Gets who it comes from, the owner being a contributor that is no guest; empty for what happens by itself.
    /// </summary>
    IReadOnlyList<Contributor> Current { get; }

    /// <summary>
    /// Sets who work comes from, for the calling flow until disposed. What the flow started and leaves running no longer sees them afterwards, so it is not taken for theirs.
    /// </summary>
    /// <param name="senders">Who it comes from; empty for what happens by itself.</param>
    /// <returns>What ends it.</returns>
    IDisposable As(IReadOnlyList<Contributor> senders);
}

/// <inheritdoc />
internal sealed class SenderScope : ISenderScope
{
    private readonly AsyncLocal<Held?> current = new();

    /// <inheritdoc />
    public IReadOnlyList<Contributor> Current => current.Value is { IsOver: false } held ? held.Senders : [];

    /// <inheritdoc />
    public IDisposable As(IReadOnlyList<Contributor> senders)
    {
        Held? before = current.Value;
        Held held = new(senders);
        current.Value = held;
        return new Restore(() =>
        {
            held.IsOver = true;
            current.Value = before;
        });
    }

    private sealed class Held(IReadOnlyList<Contributor> senders)
    {
        public IReadOnlyList<Contributor> Senders { get; } = senders;

        public bool IsOver { get; set; }
    }

    private sealed class Restore(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
