namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class WebPageTests
{
    private readonly WebPage page = new(Mock.Of<IAppInfo>(info => info.Version == "1.2.3"));

    private (string Head, byte[] Body, string Description) Get(string path, string method = "GET", params (string Name, string Value)[] headers)
    {
        (ReadOnlyMemory<byte> response, string description) = page.Respond(new HttpRequestHead { Method = method, Path = path, Headers = headers.ToDictionary(header => header.Name, header => header.Value, StringComparer.OrdinalIgnoreCase) });
        int end = response.Span.IndexOf("\r\n\r\n"u8) + 4;
        return (Encoding.ASCII.GetString(response.Span[..end]), response[end..].ToArray(), description);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    public void TheRoot_IsTheWebClientMarkedWithTheServersVersion(string path)
    {
        (string head, byte[] body, string description) = Get(path);
        string html = Encoding.UTF8.GetString(body);

        Assert.StartsWith("HTTP/1.1 200 OK\r\n", head);
        Assert.Contains("Content-Type: text/html; charset=utf-8\r\n", head);
        Assert.Contains($"Content-Length: {body.Length}\r\n", head);
        Assert.Contains("<meta name=\"autoremote-server\" content=\"1.2.3\">", html);
        Assert.Contains("<link rel=\"manifest\" href=\"/manifest.webmanifest\">", html);
        Assert.Contains("class App {", html);
        Assert.Equal("sent the web client", description);
    }

    [Fact]
    public void EveryResponse_ForbidsFramingByOtherSites()
    {
        foreach (string head in new[] { Get("/").Head, Get("/missing.txt").Head, Get("/", "POST").Head })
        {
            Assert.Contains("X-Frame-Options: DENY\r\n", head);
            Assert.Contains("Content-Security-Policy: frame-ancestors 'none'\r\n", head);
        }
    }

    [Fact]
    public void ABrowserThatAcceptsGzip_GetsThePageCompressed()
    {
        byte[] plain = Get("/").Body;

        (string head, byte[] body, _) = Get("/", headers: ("Accept-Encoding", "gzip, deflate, br"));

        Assert.Contains("Content-Encoding: gzip\r\n", head);
        Assert.True(body.Length < plain.Length / 2);
        using GZipStream zip = new(new MemoryStream(body), CompressionMode.Decompress);
        using MemoryStream unpacked = new();
        zip.CopyTo(unpacked);
        Assert.Equal(plain, unpacked.ToArray());
    }

    [Fact]
    public void ACopyThatIsStillCurrent_IsNotSentAgain()
    {
        string tag = Get("/").Head.Split("\r\n").Single(line => line.StartsWith("ETag: ", StringComparison.Ordinal))["ETag: ".Length..];

        (string head, byte[] body, _) = Get("/", headers: ("If-None-Match", tag));

        Assert.StartsWith("HTTP/1.1 304 Not Modified\r\n", head);
        Assert.Empty(body);
    }

    [Fact]
    public void Head_SendsTheHeadersAlone()
    {
        (string head, byte[] body, _) = Get("/", "HEAD");

        Assert.Contains($"Content-Length: {Get("/").Body.Length}\r\n", head);
        Assert.Empty(body);
    }

    [Theory]
    [InlineData("/manifest.webmanifest", "application/manifest+json")]
    [InlineData("/sw.js", "text/javascript; charset=utf-8")]
    [InlineData("/icon.png", "image/png")]
    public void WhatBelongsToThePage_IsServedWithItsType(string path, string type)
    {
        (string head, byte[] body, _) = Get(path);

        Assert.Contains($"Content-Type: {type}\r\n", head);
        Assert.NotEmpty(body);
    }

    [Theory]
    [InlineData("/my-app")]
    [InlineData("/my-app/")]
    [InlineData("/app-2/changes")]
    [InlineData("/app/changes/3f8a2c1e9b474d0aa5e27c6b1f0d8e93")]
    [InlineData("/app/files/src/Program.cs")]
    [InlineData("/app/changes/3f8a2c1e9b474d0aa5e27c6b1f0d8e93/files/a%20folder/read.me")]
    public void AWorkspaceLink_IsTheWebClient(string path)
    {
        (string head, byte[] body, string description) = Get(path);

        Assert.StartsWith("HTTP/1.1 200 OK\r\n", head);
        Assert.Equal(Get("/").Body, body);
        Assert.Equal("sent the web client", description);
    }

    [Fact]
    public void AWorkspaceLink_HasAManifestThatStartsThere()
    {
        (string head, byte[] body, _) = Get("/my-app/manifest.webmanifest");

        Assert.Contains("Content-Type: application/manifest+json\r\n", head);
        Assert.Contains("\"start_url\":\"/my-app\"", Encoding.UTF8.GetString(body));
        Assert.Contains("\"start_url\":\"/\"", Encoding.UTF8.GetString(Get("/manifest.webmanifest").Body));
    }

    [Theory]
    [InlineData("/favicon.ico", "GET", "404 Not Found")]
    [InlineData("/My-App", "GET", "404 Not Found")]
    [InlineData("/../config.json", "GET", "404 Not Found")]
    [InlineData("/", "POST", "405 Method Not Allowed")]
    public void AnythingElse_IsRefused(string path, string method, string status) => Assert.StartsWith($"HTTP/1.1 {status}\r\n", Get(path, method).Head);

    [Fact]
    public void SomethingThatIsNotARequest_IsRefused() => Assert.Equal("405 Method Not Allowed", page.Respond(null).Description);
}
