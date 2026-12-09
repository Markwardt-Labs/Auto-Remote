namespace Markwardt.AutoRemote.Client;

/// <summary>
/// An entry of the dropdown that switches between what the client shows: a server or the shared workspaces.
/// </summary>
internal abstract class ServerChoice : ViewModelBase
{
    /// <summary>
    /// Gets the name the entry is listed under.
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// Gets a short note for the dropdown: empty when there is nothing to say.
    /// </summary>
    public abstract string Detail { get; }
}
