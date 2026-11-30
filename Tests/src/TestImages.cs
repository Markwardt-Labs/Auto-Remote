namespace Markwardt.AutoRemote.Tests;

/// <summary>
/// Small image files made for tests.
/// </summary>
internal static class TestImages
{
    /// <summary>
    /// Makes a PNG of one color.
    /// </summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="color">The color, red when not given.</param>
    /// <returns>The file content.</returns>
    public static byte[] Png(int width, int height, SkiaSharp.SKColor? color = null)
    {
        using SkiaSharp.SKBitmap bitmap = new(width, height);
        bitmap.Erase(color ?? SkiaSharp.SKColors.Red);
        using SkiaSharp.SKData data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Makes a JPEG of 40 by 20 pixels, red on the left and blue on the right as stored, with the note of a camera that says how it is to be turned.
    /// </summary>
    /// <param name="orientation">The EXIF orientation, 1 to 8.</param>
    /// <returns>The file content.</returns>
    public static byte[] Photo(byte orientation)
    {
        using SkiaSharp.SKBitmap bitmap = new(40, 20);

        using (SkiaSharp.SKCanvas canvas = new(bitmap))
        {
            canvas.Clear(SkiaSharp.SKColors.Blue);
            using SkiaSharp.SKPaint red = new() { Color = SkiaSharp.SKColors.Red };
            canvas.DrawRect(0, 0, 20, 20, red);
        }

        using SkiaSharp.SKData data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 100);
        byte[] plain = data.ToArray();
        byte[] note = [0xFF, 0xE1, 0, 34, .. "Exif"u8, 0, 0, .. "II"u8, 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, orientation, 0, 0, 0, 0, 0, 0, 0];
        return [.. plain[..2], .. note, .. plain[2..]];
    }

    /// <summary>
    /// Makes a GIF of one pixel that is red and then blue, for 50 milliseconds each.
    /// </summary>
    /// <param name="repeats">How often it plays again after the first time, zero for one that never ends.</param>
    /// <returns>The file content.</returns>
    public static byte[] AnimatedGif(byte repeats = 0)
    {
        byte[] Frame(byte pixels) => [0x21, 0xF9, 4, 0, 5, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, pixels, 1, 0];

        return [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 255, 0, 0, 0, 0, 255, 0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, repeats, 0, 0, .. Frame(0x44), .. Frame(0x4C), 0x3B];
    }

    /// <summary>
    /// Makes an SVG of a green square.
    /// </summary>
    /// <param name="side">The length of its sides.</param>
    /// <returns>The file content.</returns>
    public static byte[] Svg(int side) => Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' width='{side}' height='{side}'>\n  <rect width='{side}' height='{side}' fill='#00ff00'/>\n</svg>\n");
}
