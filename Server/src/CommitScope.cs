namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Whose names the git commands run at the moment make commits with.
/// </summary>
internal interface ICommitScope
{
    /// <summary>
    /// Gets the signature in use, or <see langword="null" /> when none was set.
    /// </summary>
    CommitSignature? Current { get; }

    /// <summary>
    /// Tells the signature for a command run in a folder: the one in use, or else the owner's name and email for the workspace of the folder.
    /// </summary>
    /// <param name="folder">The folder git runs in.</param>
    /// <returns>The signature, or <see langword="null" /> to leave it to git.</returns>
    CommitSignature? For(string folder);

    /// <summary>
    /// Uses a signature for the commands of the calling flow until disposed.
    /// </summary>
    /// <param name="signature">The signature.</param>
    /// <returns>What ends it.</returns>
    IDisposable Use(CommitSignature signature);
}

/// <inheritdoc />
internal sealed class CommitScope(Func<string, GitPerson?> owner) : ICommitScope
{
    private readonly AsyncLocal<CommitSignature?> current = new();

    /// <inheritdoc />
    public CommitSignature? Current => current.Value;

    /// <inheritdoc />
    public CommitSignature? For(string folder) => current.Value ?? (owner(folder) is { } person ? new CommitSignature { Author = person, Committer = person } : null);

    /// <inheritdoc />
    public IDisposable Use(CommitSignature signature)
    {
        CommitSignature? before = current.Value;
        current.Value = signature;
        return new Restore(() => current.Value = before);
    }

    private sealed class Restore(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
