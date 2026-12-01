namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One row of the environment settings: the model a capability uses.
/// </summary>
/// <param name="name">The capability the row is for.</param>
internal sealed class CapabilityRowViewModel(string name) : ViewModelBase
{
    private string model = string.Empty;

    /// <summary>
    /// Gets the name of the capability.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Gets or sets the name of the model; empty when none is chosen.
    /// </summary>
    public string Model
    {
        get => model;
        set => Set(ref model, value ?? string.Empty);
    }
}
