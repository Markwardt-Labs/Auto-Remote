namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Which guest the work sent at the moment comes from, so that its messages and activity can name them.
/// </summary>
internal interface ISenderScope
{
    /// <summary>
    /// Gets the guest, or <see langword="null" /> for the owner or the server itself.
    /// </summary>
    GitPerson? Current { get; }

    /// <summary>
    /// Sets the guest for the calling flow until disposed.
    /// </summary>
    /// <param name="guest">The guest, or <see langword="null" /> for the owner or the server.</param>
    /// <returns>What ends it.</returns>
    IDisposable As(GitPerson? guest);
}

/// <inheritdoc />
internal sealed class SenderScope : ISenderScope
{
    private readonly AsyncLocal<GitPerson?> current = new();

    /// <inheritdoc />
    public GitPerson? Current => current.Value;

    /// <inheritdoc />
    public IDisposable As(GitPerson? guest)
    {
        GitPerson? before = current.Value;
        current.Value = guest;
        return new Restore(() => current.Value = before);
    }

    private sealed class Restore(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
