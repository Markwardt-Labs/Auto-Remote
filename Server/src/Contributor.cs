namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Someone who gave a session work, or asked for its work to be committed or merged.
/// </summary>
internal sealed record Contributor
{
    /// <summary>
    /// Gets the name and email of the guest's key, or <see langword="null" /> for the owner, whose name and email are read when a commit is made. They are kept as they were, so that a key that is revoked since is still credited.
    /// </summary>
    public GitPerson? Guest { get; init; }
}
