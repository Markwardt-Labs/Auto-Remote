namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ImageDecoderTests
{
    private readonly ImageDecoder decoder = new();

    private (int Red, int Green, int Blue, int Alpha) Pixel(SkiaSharp.SKBitmap bitmap, int x, int y)
    {
        SkiaSharp.SKColor color = bitmap.GetPixel(x, y);
        return (color.Red > 200 ? 1 : 0, color.Green > 200 ? 1 : 0, color.Blue > 200 ? 1 : 0, color.Alpha > 200 ? 1 : 0);
    }

    [Fact]
    public void Decode_DrawsAStillImageAsItIs()
    {
        using IDecodedImage image = decoder.Decode(TestImages.Png(30, 12), "image/png");

        Assert.Equal((30, 12), (image.Width, image.Height));
        Assert.Single(image.Durations);
        Assert.Equal((1, 0, 0, 1), Pixel(image.Frame(0), 29, 11));
        Assert.Equal(SkiaSharp.SKColorType.Bgra8888, image.Frame(0).ColorType);
    }

    // Where the red half, left as stored, ends up for each way a camera says to turn its photo.
    [Theory]
    [InlineData(1, 40, 20, 5, 10, 35, 10)]
    [InlineData(2, 40, 20, 35, 10, 5, 10)]
    [InlineData(3, 40, 20, 35, 10, 5, 10)]
    [InlineData(4, 40, 20, 5, 10, 35, 10)]
    [InlineData(5, 20, 40, 10, 5, 10, 35)]
    [InlineData(6, 20, 40, 10, 5, 10, 35)]
    [InlineData(7, 20, 40, 10, 35, 10, 5)]
    [InlineData(8, 20, 40, 10, 35, 10, 5)]
    public void Decode_TurnsAPhotoTheWayItsCameraSaysAsBrowsersDo(byte orientation, int width, int height, int redX, int redY, int blueX, int blueY)
    {
        using IDecodedImage image = decoder.Decode(TestImages.Photo(orientation), "image/jpeg");

        Assert.Equal((width, height), (image.Width, image.Height));
        Assert.Equal((1, 0, 0, 1), Pixel(image.Frame(0), redX, redY));
        Assert.Equal((0, 0, 1, 1), Pixel(image.Frame(0), blueX, blueY));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 3)]
    public void Decode_HasEveryFrameOfAnAnimationInAnyOrder(byte repeats, int plays)
    {
        using IDecodedImage image = decoder.Decode(TestImages.AnimatedGif(repeats), "image/gif");

        Assert.Equal([TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50)], image.Durations);
        Assert.Equal(plays, image.Plays);
        Assert.Equal((1, 0, 0, 1), Pixel(image.Frame(0), 0, 0));
        Assert.Equal((0, 0, 1, 1), Pixel(image.Frame(1), 0, 0));
        Assert.Equal((1, 0, 0, 1), Pixel(image.Frame(0), 0, 0));
        Assert.Equal((0, 0, 1, 1), Pixel(image.Frame(1), 0, 0));
    }

    [Theory]
    [InlineData(24, 2048)]
    [InlineData(900, 2700)]
    [InlineData(3000, 4096)]
    public void Decode_DrawsAnSvgWithEnoughPixelsToStaySharpWhenEnlarged(int side, int pixels)
    {
        using IDecodedImage image = decoder.Decode(TestImages.Svg(side), "image/svg+xml");

        Assert.Equal((side, side), (image.Width, image.Height));
        Assert.InRange(image.Frame(0).Width, pixels - 1, pixels + 1);
        Assert.Equal((0, 1, 0, 1), Pixel(image.Frame(0), image.Frame(0).Width / 2, image.Frame(0).Height / 2));
    }

    [Fact]
    public async Task Decode_LetsAnSvgLoadNothingFromOutsideItselfButKeepsWhatItEmbeds()
    {
        using TempFolder temp = new();
        string secret = temp.Combine("secret.png");
        File.WriteAllBytes(secret, TestImages.Png(10, 10));
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task<TcpClient> asked = listener.AcceptTcpClientAsync();
        string embedded = $"data:image/png;base64,{Convert.ToBase64String(TestImages.Png(10, 10, SkiaSharp.SKColors.Blue))}";
        string svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="30" height="10">
              <image href="file://{secret}" width="10" height="10"/>
              <image href="http://127.0.0.1:{port}/a.png" x="10" width="10" height="10"/>
              <use href="http://127.0.0.1:{port}/b.svg#shape"/>
              <image href="{embedded}" x="20" width="10" height="10"/>
            </svg>
            """;

        using IDecodedImage image = decoder.Decode(Encoding.UTF8.GetBytes(svg), "image/svg+xml");

        int scale = image.Frame(0).Width / 30;
        // The library draws a grey box, or nothing, for what it did not load.
        Assert.NotEqual((1, 0, 0, 1), Pixel(image.Frame(0), 5 * scale, 5 * scale));
        Assert.Equal((0, 0, 1, 1), Pixel(image.Frame(0), 25 * scale, 5 * scale));
        Assert.NotSame(asked, await Task.WhenAny(asked, Task.Delay(500)));
        listener.Stop();
    }

    [Theory]
    [InlineData("image/png", "not an image")]
    [InlineData("image/gif", "")]
    [InlineData("image/svg+xml", "<svg xmlns='http://www.w3.org/2000/svg' width='10'><rect")]
    [InlineData("image/svg+xml", "<html><body>hello</body></html>")]
    [InlineData("image/svg+xml", "<?xml version='1.0'?><!DOCTYPE svg [<!ENTITY a 'aaaaaaaaaa'><!ENTITY b '&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;'><!ENTITY c '&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;'><!ENTITY d '&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;'><!ENTITY e '&d;&d;&d;&d;&d;&d;&d;&d;&d;&d;'><!ENTITY f '&e;&e;&e;&e;&e;&e;&e;&e;&e;&e;'><!ENTITY g '&f;&f;&f;&f;&f;&f;&f;&f;&f;&f;'><!ENTITY h '&g;&g;&g;&g;&g;&g;&g;&g;&g;&g;'>]><svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><text>&h;</text></svg>")]
    public void Decode_SaysWhenAFileCannotBeShown(string mediaType, string content)
    {
        Assert.Throws<InvalidDataException>(() => decoder.Decode(Encoding.UTF8.GetBytes(content), mediaType));
    }

    [Fact]
    public void Decode_RefusesAnImageWithTooManyPixelsWithoutDecodingIt()
    {
        // The header alone says how large it is, so a file of a few bytes can ask for gigabytes.
        byte[] huge = [.. "GIF89a"u8, 0x60, 0xEA, 0x60, 0xEA, 0x80, 0, 0, 255, 0, 0, 0, 0, 255, 0x2C, 0, 0, 0, 0, 0x60, 0xEA, 0x60, 0xEA, 0, 2, 2, 0x44, 1, 0, 0x3B];

        InvalidDataException refused = Assert.Throws<InvalidDataException>(() => decoder.Decode(huge, "image/gif"));

        Assert.Equal("It has 60000 × 60000 pixels, which is too many to show.", refused.Message);
    }
}
