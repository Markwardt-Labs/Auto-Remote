namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The picture of an image file, ready to be drawn frame by frame; a still image has one frame.
/// </summary>
internal interface IDecodedImage : IDisposable
{
    /// <summary>
    /// Gets the width of the image as it is shown, in its own pixels (the units of an SVG), turned the way its file says.
    /// </summary>
    int Width { get; }

    /// <summary>
    /// Gets the height of the image as it is shown.
    /// </summary>
    int Height { get; }

    /// <summary>
    /// Gets how long each frame shows; one entry for a still image.
    /// </summary>
    IReadOnlyList<TimeSpan> Durations { get; }

    /// <summary>
    /// Gets how many times an animation plays before it stays on its last frame, zero for one that never ends.
    /// </summary>
    int Plays { get; }

    /// <summary>
    /// Draws a frame, as pixels in blue, green, red and alpha order with the alpha multiplied in. An SVG is drawn with more pixels than it has units, so that it stays sharp when it is enlarged.
    /// </summary>
    /// <param name="index">The frame, from zero.</param>
    /// <returns>The pixels, which belong to the image and change with the next call.</returns>
    /// <exception cref="InvalidDataException">The frame cannot be decoded.</exception>
    SkiaSharp.SKBitmap Frame(int index);
}
