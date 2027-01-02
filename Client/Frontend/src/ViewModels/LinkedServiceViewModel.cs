namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A service linked to an account, with whether workspaces are given it; a change is saved at once.
/// </summary>
/// <param name="name">What the service is called.</param>
/// <param name="isUsable">Whether it works without being connected again.</param>
/// <param name="isChosen">Whether workspaces are given it.</param>
/// <param name="save">Saves the choices.</param>
internal sealed class LinkedServiceViewModel(string name, bool isUsable, bool isChosen, Func<Task> save) : ViewModelBase
{
    private bool chosen = isChosen;

    /// <summary>
    /// Gets what the service is called.
    /// </summary>
    public string Name => name;

    /// <summary>
    /// Gets the text of its choice, which says when it has to be connected again.
    /// </summary>
    public string Label => isUsable ? name : $"{name} (connect again)";

    /// <summary>
    /// Gets or sets a value indicating whether workspaces are given the service.
    /// </summary>
    public bool IsChosen
    {
        get => chosen;
        set
        {
            if (Set(ref chosen, value))
            {
                _ = save();
            }
        }
    }
}
