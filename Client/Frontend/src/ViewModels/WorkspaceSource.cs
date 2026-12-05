namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Where the files of a new workspace come from.
/// </summary>
internal enum WorkspaceSource
{
    /// <summary>
    /// A folder that is made for it.
    /// </summary>
    NewFolder,

    /// <summary>
    /// A folder that is already on the server.
    /// </summary>
    ExistingFolder,

    /// <summary>
    /// A clone of a git repository.
    /// </summary>
    Repository
}
