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

/// <summary>
/// Turns the content of an image file into a picture.
/// </summary>
internal interface IImageDecoder
{
    /// <summary>
    /// Decodes an image.
    /// </summary>
    /// <param name="data">The content of the file.</param>
    /// <param name="mediaType">The kind of image, as <see cref="FileImage.MediaType" /> has it.</param>
    /// <returns>The picture. The caller disposes of it.</returns>
    /// <exception cref="InvalidDataException">It cannot be decoded, or has too many pixels to be shown; the message says which.</exception>
    IDecodedImage Decode(ReadOnlyMemory<byte> data, string mediaType);
}

/// <inheritdoc />
internal sealed class ImageDecoder : IImageDecoder
{
    private readonly ISvgReader svgs = new SvgReader();

    private readonly long maxPixels = 64_000_000;

    private readonly float svgSharpness = 3;

    private readonly float svgSharpSide = 2048;

    private readonly float svgLargestSide = 4096;

    /// <inheritdoc />
    public IDecodedImage Decode(ReadOnlyMemory<byte> data, string mediaType) => mediaType == "image/svg+xml" ? Vector(data) : Raster(data);

    private IDecodedImage Vector(ReadOnlyMemory<byte> data)
    {
        using MemoryStream stream = new(data.ToArray());
        using Svg.Skia.SKSvg document = svgs.Read(stream);
        SkiaSharp.SKPicture picture = document.Picture!;
        SkiaSharp.SKRect bounds = picture.CullRect;
        float longest = Math.Max(bounds.Width, bounds.Height);
        float scale = Math.Min(svgLargestSide / longest, Math.Max(svgSharpness, svgSharpSide / longest));
        SkiaSharp.SKBitmap bitmap = new(Info(Math.Max(1, (int)MathF.Ceiling(bounds.Width * scale)), Math.Max(1, (int)MathF.Ceiling(bounds.Height * scale))));

        using (SkiaSharp.SKCanvas canvas = new(bitmap))
        {
            canvas.Clear(SkiaSharp.SKColors.Transparent);
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);
        }

        return new StillImage(bitmap, Math.Max(1, (int)MathF.Round(bounds.Width)), Math.Max(1, (int)MathF.Round(bounds.Height)));
    }

    private IDecodedImage Raster(ReadOnlyMemory<byte> data)
    {
        SkiaSharp.SKData content = SkiaSharp.SKData.CreateCopy(data.Span);
        SkiaSharp.SKCodec? codec = SkiaSharp.SKCodec.Create(content);
        bool kept = false;

        try
        {
            if (codec is null || codec.Info.Width < 1 || codec.Info.Height < 1)
            {
                throw new InvalidDataException("The file is damaged or incomplete.");
            }

            if ((long)codec.Info.Width * codec.Info.Height > maxPixels)
            {
                throw new InvalidDataException($"It has {codec.Info.Width} × {codec.Info.Height} pixels, which is too many to show.");
            }

            if (codec.FrameCount > 1)
            {
                AnimatedImage animation = new(content, codec, Info(codec.Info.Width, codec.Info.Height));
                kept = true;
                return animation;
            }

            SkiaSharp.SKBitmap bitmap = new(Info(codec.Info.Width, codec.Info.Height));
            Check(codec.GetPixels(bitmap.Info, bitmap.GetPixels()), bitmap);
            SkiaSharp.SKBitmap upright = Upright(bitmap, codec.EncodedOrigin);
            return new StillImage(upright, upright.Width, upright.Height);
        }
        finally
        {
            if (!kept)
            {
                codec?.Dispose();
                content.Dispose();
            }
        }
    }

    private SkiaSharp.SKImageInfo Info(int width, int height) => new(width, height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul);

    // A file that was cut off still shows what there is of it.
    private void Check(SkiaSharp.SKCodecResult result, SkiaSharp.SKBitmap bitmap)
    {
        if (result is not (SkiaSharp.SKCodecResult.Success or SkiaSharp.SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new InvalidDataException("The file is damaged or incomplete.");
        }
    }

    // A camera stores a photo as its sensor saw it and says which way up it goes, which browsers follow.
    private SkiaSharp.SKBitmap Upright(SkiaSharp.SKBitmap stored, SkiaSharp.SKEncodedOrigin origin)
    {
        if (origin == SkiaSharp.SKEncodedOrigin.TopLeft)
        {
            return stored;
        }

        using (stored)
        {
            float width = stored.Width;
            float height = stored.Height;
            bool turned = origin is SkiaSharp.SKEncodedOrigin.LeftTop or SkiaSharp.SKEncodedOrigin.RightTop or SkiaSharp.SKEncodedOrigin.RightBottom or SkiaSharp.SKEncodedOrigin.LeftBottom;
            SkiaSharp.SKMatrix matrix = origin switch
            {
                SkiaSharp.SKEncodedOrigin.TopRight => new(-1, 0, width, 0, 1, 0, 0, 0, 1),
                SkiaSharp.SKEncodedOrigin.BottomRight => new(-1, 0, width, 0, -1, height, 0, 0, 1),
                SkiaSharp.SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, height, 0, 0, 1),
                SkiaSharp.SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
                SkiaSharp.SKEncodedOrigin.RightTop => new(0, -1, height, 1, 0, 0, 0, 0, 1),
                SkiaSharp.SKEncodedOrigin.RightBottom => new(0, -1, height, -1, 0, width, 0, 0, 1),
                _ => new(0, 1, 0, -1, 0, width, 0, 0, 1)
            };
            SkiaSharp.SKBitmap upright = new(Info(turned ? stored.Height : stored.Width, turned ? stored.Width : stored.Height));
            using SkiaSharp.SKCanvas canvas = new(upright);
            canvas.Clear(SkiaSharp.SKColors.Transparent);
            canvas.SetMatrix(matrix);
            canvas.DrawBitmap(stored, 0, 0);
            return upright;
        }
    }

    private sealed class StillImage(SkiaSharp.SKBitmap bitmap, int width, int height) : IDecodedImage
    {
        public int Width => width;

        public int Height => height;

        public IReadOnlyList<TimeSpan> Durations { get; } = [TimeSpan.Zero];

        public int Plays => 1;

        public SkiaSharp.SKBitmap Frame(int index) => bitmap;

        public void Dispose() => bitmap.Dispose();
    }

    private sealed class AnimatedImage : IDecodedImage
    {
        public AnimatedImage(SkiaSharp.SKData content, SkiaSharp.SKCodec codec, SkiaSharp.SKImageInfo info)
        {
            this.content = content;
            this.codec = codec;
            frames = codec.FrameInfo;
            canvas = new SkiaSharp.SKBitmap(info);
            canvas.Erase(SkiaSharp.SKColors.Transparent);

            // Browsers show a frame that asks for next to no time for a tenth of a second.
            Durations = [.. frames.Select(frame => TimeSpan.FromMilliseconds(frame.Duration <= 10 ? 100 : frame.Duration))];
        }

        private readonly SkiaSharp.SKData content;

        private readonly SkiaSharp.SKCodec codec;

        private readonly SkiaSharp.SKCodecFrameInfo[] frames;

        private readonly SkiaSharp.SKBitmap canvas;

        private int drawn = -1;

        public int Width => canvas.Width;

        public int Height => canvas.Height;

        public IReadOnlyList<TimeSpan> Durations { get; }

        public int Plays => codec.RepetitionCount < 0 ? 0 : codec.RepetitionCount + 1;

        public SkiaSharp.SKBitmap Frame(int index)
        {
            if (index == drawn)
            {
                return canvas;
            }

            // A frame that builds on the one drawn last only draws its own part; otherwise the decoder draws what it builds on too.
            bool onTop = drawn >= 0 && drawn == index - 1 && frames[index].RequiredFrame >= 0 && frames[index].RequiredFrame <= drawn && frames[drawn].DisposalMethod != SkiaSharp.SKCodecAnimationDisposalMethod.RestorePrevious;
            SkiaSharp.SKCodecResult result = codec.GetPixels(canvas.Info, canvas.GetPixels(), new SkiaSharp.SKCodecOptions(index, onTop ? drawn : -1));

            if (result is not (SkiaSharp.SKCodecResult.Success or SkiaSharp.SKCodecResult.IncompleteInput))
            {
                drawn = -1;
                throw new InvalidDataException("The file is damaged or incomplete.");
            }

            drawn = index;
            return canvas;
        }

        public void Dispose()
        {
            canvas.Dispose();
            codec.Dispose();
            content.Dispose();
        }
    }
}
