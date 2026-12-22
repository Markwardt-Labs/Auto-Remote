namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Answers the requests of browsers that are not WebSocket upgrades with the web client and what belongs to it.
/// </summary>
internal interface IWebPage
{
    /// <summary>
    /// Builds the response to a plain HTTP request.
    /// </summary>
    /// <param name="request">What the browser asked for, or <see langword="null" /> when it sent something that is not a request.</param>
    /// <returns>The whole response, and a description of it for the log that holds nothing the browser sent.</returns>
    (ReadOnlyMemory<byte> Response, string Description) Respond(HttpRequestHead? request);
}

/// <inheritdoc />
internal sealed class WebPage : IWebPage
{
    private readonly IAppInfo info;

    private readonly Lazy<Dictionary<string, Asset>> assets;

    private readonly string background = "#1E1E1E";

    private readonly string worker = """
        self.addEventListener("notificationclick", event => {
          event.notification.close();
          event.waitUntil(self.clients.matchAll({ type: "window" }).then(windows => {
            if (windows.length === 0) {
              return self.clients.openWindow("/");
            }

            windows[0].postMessage(event.notification.data);
            return windows[0].focus();
          }));
        });
        """;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebPage" /> class.
    /// </summary>
    /// <param name="info">Provides the version the page is served as.</param>
    public WebPage(IAppInfo info)
    {
        this.info = info;
        assets = new(Load);
    }

    /// <inheritdoc />
    public (ReadOnlyMemory<byte> Response, string Description) Respond(HttpRequestHead? request)
    {
        if (request is null || request.Method is not ("GET" or "HEAD"))
        {
            return (Build("405 Method Not Allowed", [("Allow", "GET, HEAD")], []), "405 Method Not Allowed");
        }

        if (!assets.Value.TryGetValue(request.Path == "/index.html" ? "/" : request.Path, out Asset? asset))
        {
            return (Build("404 Not Found", [], []), "404 Not Found");
        }

        List<(string Name, string Value)> headers = [("Cache-Control", "no-cache"), ("ETag", asset.Tag), ("Vary", "Accept-Encoding")];
        string name = request.Path is "/" or "/index.html" ? "the web client" : request.Path;

        if (request.Headers.TryGetValue("If-None-Match", out string? known) && known == asset.Tag)
        {
            return (Build("304 Not Modified", headers, null), $"{name} is unchanged");
        }

        bool compressed = asset.Compressed is not null && request.Headers.TryGetValue("Accept-Encoding", out string? accepted) && accepted.Contains("gzip", StringComparison.OrdinalIgnoreCase);
        headers.Add(("Content-Type", asset.Type));

        if (compressed)
        {
            headers.Add(("Content-Encoding", "gzip"));
        }

        byte[] body = compressed ? asset.Compressed! : asset.Content;
        return (Build("200 OK", headers, body, request.Method == "GET"), $"sent {name}");
    }

    private byte[] Build(string status, IReadOnlyList<(string Name, string Value)> headers, byte[]? body, bool withBody = true)
    {
        StringBuilder head = new($"HTTP/1.1 {status}\r\nConnection: close\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: frame-ancestors 'none'\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n");

        foreach ((string name, string value) in headers)
        {
            head.Append(CultureInfo.InvariantCulture, $"{name}: {value}\r\n");
        }

        if (body is not null)
        {
            head.Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n");
        }

        byte[] start = Encoding.ASCII.GetBytes(head.Append("\r\n").ToString());
        return body is null || !withBody ? start : [.. start, .. body];
    }

    private Dictionary<string, Asset> Load()
    {
        string marker = "<meta charset=\"utf-8\">";
        string head = $"""
            {marker}
            <meta name="autoremote-server" content="{info.Version}">
            <meta name="theme-color" content="{background}">
            <meta name="mobile-web-app-capable" content="yes">
            <meta name="apple-mobile-web-app-capable" content="yes">
            <link rel="manifest" href="/manifest.webmanifest">
            <link rel="apple-touch-icon" href="/icon.png">
            """;
        string page = Encoding.UTF8.GetString(Resource("web/index.html")).Replace(marker, head, StringComparison.Ordinal);
        JsonObject manifest = new()
        {
            ["name"] = "Auto Remote",
            ["short_name"] = "Auto Remote",
            ["start_url"] = "/",
            ["scope"] = "/",
            ["display"] = "standalone",
            ["background_color"] = background,
            ["theme_color"] = background,
            ["icons"] = new JsonArray(new JsonObject { ["src"] = "/icon.png", ["sizes"] = "192x192", ["type"] = "image/png" })
        };

        return new()
        {
            ["/"] = Text("text/html; charset=utf-8", page),
            ["/manifest.webmanifest"] = Text("application/manifest+json", manifest.ToJsonString()),
            ["/sw.js"] = Text("text/javascript; charset=utf-8", worker),
            ["/icon.png"] = Create("image/png", Resource("web/icon.png"), false)
        };
    }

    private Asset Text(string type, string text) => Create(type, Encoding.UTF8.GetBytes(text), true);

    private Asset Create(string type, byte[] content, bool compress)
    {
        byte[]? compressed = null;

        if (compress)
        {
            using MemoryStream output = new();

            using (GZipStream zip = new(output, CompressionLevel.SmallestSize))
            {
                zip.Write(content);
            }

            compressed = output.ToArray();
        }

        return new Asset { Type = type, Content = content, Compressed = compressed, Tag = $"W/\"{Convert.ToHexString(SHA256.HashData(content))[..16]}\"" };
    }

    private byte[] Resource(string name)
    {
        using Stream stream = typeof(WebPage).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The server was built without '{name}'.");
        using MemoryStream content = new();
        stream.CopyTo(content);
        return content.ToArray();
    }

    private sealed record Asset
    {
        public required string Type { get; init; }

        public required byte[] Content { get; init; }

        public required byte[]? Compressed { get; init; }

        public required string Tag { get; init; }
    }
}
