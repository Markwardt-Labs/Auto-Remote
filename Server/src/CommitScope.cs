namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Whose name and email commits are made with.
/// </summary>
internal interface ICommitScope
{
    /// <summary>
    /// Tells who makes the commits in a folder, as their author and committer.
    /// </summary>
    /// <param name="folder">The folder git runs in.</param>
    /// <returns>The person the workspace of the folder or the server settings name, or <see langword="null" /> to leave it to git.</returns>
    GitPerson? For(string folder);
}

/// <inheritdoc />
internal sealed class CommitScope(Func<string, GitPerson?> owner) : ICommitScope
{
    /// <inheritdoc />
    public GitPerson? For(string folder) => owner(folder);
}
