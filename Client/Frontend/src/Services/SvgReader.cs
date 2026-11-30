namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Reads SVG documents without letting them load anything from outside themselves: an SVG comes from a workspace, and would otherwise be able to read files of this device or make requests over the network.
/// </summary>
internal interface ISvgReader
{
    /// <summary>
    /// Reads a document.
    /// </summary>
    /// <param name="svg">The document, in the encoding it declares.</param>
    /// <returns>The document, whose <see cref="Svg.Skia.SKSvg.Picture" /> draws it. The caller disposes of it.</returns>
    /// <exception cref="InvalidDataException">It is not an SVG that can be drawn.</exception>
    Svg.Skia.SKSvg Read(Stream svg);
}

/// <inheritdoc />
internal sealed class SvgReader : ISvgReader
{
    static SvgReader()
    {
        // These hold for the whole library, which loads local files and web addresses unless told not to. What a document embeds as data stays.
        Svg.SvgDocument.ResolveExternalImages = Svg.ExternalType.None;
        Svg.SvgDocument.ResolveExternalElements = Svg.ExternalType.None;
        Svg.SvgDocument.ResolveExternalXmlEntites = Svg.ExternalType.None;
    }

    /// <inheritdoc />
    public Svg.Skia.SKSvg Read(Stream svg)
    {
        Svg.Skia.SKSvg document = new();

        try
        {
            if (document.Load(svg) is null || document.Picture is not { } picture || picture.CullRect.Width < 1 || picture.CullRect.Height < 1)
            {
                throw new InvalidDataException("It is not an SVG with anything to draw.");
            }

            return document;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The library fails in many ways on a document it does not understand.
            document.Dispose();
            throw exception as InvalidDataException ?? new InvalidDataException($"The SVG cannot be read: {exception.Message}", exception);
        }
    }
}
