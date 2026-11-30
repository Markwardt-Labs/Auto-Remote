namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A diagram drawn as a picture.
/// </summary>
internal sealed record DiagramPicture
{
    /// <summary>
    /// Gets the picture, sharper than <see cref="Width" /> and <see cref="Height" /> ask for so it stays crisp on a screen with many pixels per unit.
    /// </summary>
    public required Avalonia.Media.Imaging.Bitmap Image { get; init; }

    /// <summary>
    /// Gets the width the diagram is shown at, in device independent units.
    /// </summary>
    public required double Width { get; init; }

    /// <summary>
    /// Gets the height the diagram is shown at, in device independent units.
    /// </summary>
    public required double Height { get; init; }

    /// <summary>
    /// Gets how many pixels of <see cref="Image" /> make up one unit of <see cref="Width" /> and <see cref="Height" />.
    /// </summary>
    public required double Scale { get; init; }
}
