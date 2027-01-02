namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One row of the environment settings: the checkpoint of the local image server for one kind of image.
/// </summary>
/// <param name="name">What the checkpoint is for.</param>
internal sealed class ImageModelRowViewModel(string name) : ViewModelBase
{
    private string model = string.Empty;

    /// <summary>
    /// Gets what the checkpoint is for.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Gets or sets the name of the checkpoint; empty when none is chosen.
    /// </summary>
    public string Model
    {
        get => model;
        set => Set(ref model, value ?? string.Empty);
    }
}
