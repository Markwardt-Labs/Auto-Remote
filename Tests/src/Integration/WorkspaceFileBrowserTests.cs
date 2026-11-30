namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class WorkspaceFileBrowserTests
{
    private readonly WorkspaceFileBrowser browser = new();

    private static WorkspaceInfo Workspace(TempFolder temp) => new() { Id = Guid.NewGuid(), Folder = temp.Path };

    [Fact]
    public async Task List_ShowsFoldersBeforeFilesWithRelativePaths()
    {
        using TempFolder temp = new();
        Directory.CreateDirectory(temp.Combine("zdir"));
        File.WriteAllText(temp.Combine("a.txt"), "abc");

        WorkspaceFiles root = await browser.List(Workspace(temp), string.Empty, false, CancellationToken.None);

        Assert.Equal(["zdir", "a.txt"], root.Entries.Select(entry => entry.Name));
        Assert.Equal(3, root.Entries[1].Size);
        Assert.Null(root.Parent);

        File.WriteAllText(temp.Combine("zdir/inner.txt"), "x");
        WorkspaceFiles inner = await browser.List(Workspace(temp), "zdir", false, CancellationToken.None);

        Assert.Equal("zdir", inner.Path);
        Assert.Equal(string.Empty, inner.Parent);
        Assert.Equal("zdir/inner.txt", inner.Entries[0].Path);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../")]
    [InlineData("sub/../..")]
    public async Task List_RejectsEscapingTheWorkspaceFolder(string path)
    {
        using TempFolder temp = new();
        Directory.CreateDirectory(temp.Combine("sub"));

        await Assert.ThrowsAsync<RequestException>(() => browser.List(Workspace(temp), path, false, CancellationToken.None));
    }

    [Fact]
    public async Task List_RejectsSiblingFolderWithSamePrefix()
    {
        using TempFolder temp = new();
        string sibling = temp.Path + "-other";
        Directory.CreateDirectory(sibling);

        try
        {
            await Assert.ThrowsAsync<RequestException>(() => browser.List(Workspace(temp), "../" + Path.GetFileName(sibling), false, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(sibling);
        }
    }

    [Fact]
    public async Task Read_ReturnsText()
    {
        using TempFolder temp = new();
        File.WriteAllText(temp.Combine("a.txt"), "héllo");

        FileContent content = await browser.Read(Workspace(temp), "a.txt", null, CancellationToken.None);

        Assert.Equal("héllo", content.Text);
        Assert.False(content.Truncated);
    }

    [Fact]
    public async Task Read_TruncatesLargeFiles()
    {
        using TempFolder temp = new();
        File.WriteAllText(temp.Combine("big.txt"), new string('a', 300 * 1024));

        FileContent content = await browser.Read(Workspace(temp), "big.txt", null, CancellationToken.None);

        Assert.True(content.Truncated);
        Assert.Equal(256 * 1024, content.Text.Length);
    }

    [Fact]
    public async Task Read_RejectsBinaryAndEscapingAndMissing()
    {
        using TempFolder temp = new();
        File.WriteAllBytes(temp.Combine("b.bin"), [1, 0, 2]);

        await Assert.ThrowsAsync<RequestException>(() => browser.Read(Workspace(temp), "b.bin", null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => browser.Read(Workspace(temp), "../etc/passwd", null, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => browser.Read(Workspace(temp), "missing.txt", null, CancellationToken.None));
    }

    public static TheoryData<string, byte[], string> Images => new()
    {
        { "picture.png", TestImages.Png(3, 2), "image/png" },
        { "photo.jpg", TestImages.Photo(1), "image/jpeg" },
        { "move.gif", TestImages.AnimatedGif(), "image/gif" },
        { "old.gif", [.. "GIF87a"u8, 1, 0, 1, 0, 0, 0, 0, 0x3B], "image/gif" },
        { "modern.webp", [.. "RIFF"u8, 20, 0, 0, 0, .. "WEBPVP8 "u8, 0, 0, 0, 0], "image/webp" },
        { "flat.bmp", [.. "BM"u8, 70, 0, 0, 0, 0, 0, 0, 0, 54, 0, 0, 0], "image/bmp" },
        { "app.ico", [0, 0, 1, 0, 1, 0, 16, 16], "image/x-icon" },
        { "Drawing.SVG", TestImages.Svg(10), "image/svg+xml" },
        { "no-extension", TestImages.Png(1, 1), "image/png" },
        { "wrongly-named.txt", TestImages.AnimatedGif(), "image/gif" }
    };

    [Theory]
    [MemberData(nameof(Images))]
    public async Task Read_ReturnsTheWholeOfAnImageToldByItsContent(string name, byte[] data, string type)
    {
        using TempFolder temp = new();
        File.WriteAllBytes(temp.Combine(name), data);

        FileContent content = await browser.Read(Workspace(temp), name, null, CancellationToken.None);

        Assert.Equal((name, string.Empty, false), (content.Path, content.Text, content.Truncated));
        Assert.Equal((type, (long)data.Length), (content.Image!.MediaType, content.Image.Size));
        Assert.Equal(data, content.Image.Data!.Value.ToArray());
    }

    [Theory]
    [InlineData("cars.txt", "BMW and other cars")]
    [InlineData("notes.txt", "RIFF is a container format")]
    [InlineData("code.cs", "<svg> is drawn here")]
    [InlineData("empty.svg", "")]
    public async Task Read_LeavesTextThatOnlyLooksALittleLikeAnImageAsText(string name, string text)
    {
        using TempFolder temp = new();
        File.WriteAllText(temp.Combine(name), text);

        FileContent content = await browser.Read(Workspace(temp), name, null, CancellationToken.None);

        Assert.Equal((text, (FileImage?)null), (content.Text, content.Image));
    }

    [Fact]
    public async Task Read_LeavesOutTheBytesOfAnImageThatTheClientAlreadyHas()
    {
        using TempFolder temp = new();
        File.WriteAllBytes(temp.Combine("a.png"), TestImages.Png(4, 4));
        FileContent first = await browser.Read(Workspace(temp), "a.png", null, CancellationToken.None);

        FileContent same = await browser.Read(Workspace(temp), "a.png", first.Image!.Version, CancellationToken.None);
        File.WriteAllBytes(temp.Combine("a.png"), TestImages.Png(4, 4, SkiaSharp.SKColors.Blue));
        FileContent changed = await browser.Read(Workspace(temp), "a.png", first.Image.Version, CancellationToken.None);

        Assert.Null(same.Image!.Data);
        Assert.Equal((first.Image.Version, first.Image.Size), (same.Image.Version, same.Image.Size));
        Assert.NotEqual(first.Image.Version, changed.Image!.Version);
        Assert.NotNull(changed.Image.Data);
    }

    [Fact]
    public async Task Read_RefusesAnImageTooLargeToShowButReadsALargeSvgAsText()
    {
        using TempFolder temp = new();
        byte[] large = new byte[20 * 1024 * 1024 + 1];
        TestImages.Png(1, 1).CopyTo(large, 0);
        File.WriteAllBytes(temp.Combine("large.png"), large);
        File.WriteAllBytes(temp.Combine("limit.png"), large[..^1]);
        File.WriteAllText(temp.Combine("large.svg"), "<svg>" + new string(' ', 20 * 1024 * 1024) + "</svg>");

        RequestException refused = await Assert.ThrowsAsync<RequestException>(() => browser.Read(Workspace(temp), "large.png", null, CancellationToken.None));
        FileContent atLimit = await browser.Read(Workspace(temp), "limit.png", null, CancellationToken.None);
        FileContent svg = await browser.Read(Workspace(temp), "large.svg", null, CancellationToken.None);

        Assert.Equal("This image is larger than 20 MB, which is too large to show.", refused.Message);
        Assert.Equal(20 * 1024 * 1024, atLimit.Image!.Data!.Value.Length);
        Assert.Null(svg.Image);
        Assert.Equal((true, 256 * 1024), (svg.Truncated, svg.Text.Length));
    }

    private static async Task Until(Func<bool> condition, object gate)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            lock (gate)
            {
                if (condition())
                {
                    return;
                }
            }

            await Task.Delay(50);
        }

        Assert.Fail("Timed out.");
    }

    [Fact]
    public async Task List_HidesWhatAFileHideMatchesUnlessShowingHidden()
    {
        using TempFolder temp = new();
        Directory.CreateDirectory(temp.Combine("bin"));
        Directory.CreateDirectory(temp.Combine("src/gen"));
        File.WriteAllText(temp.Combine(".filehide"), "# comment\nbin/\n*.log\n");
        File.WriteAllText(temp.Combine("src/.filehide"), "gen/\n!keep.log\n");
        File.WriteAllText(temp.Combine("a.log"), "x");
        File.WriteAllText(temp.Combine("b.txt"), "x");
        File.WriteAllText(temp.Combine("src/keep.log"), "x");
        File.WriteAllText(temp.Combine("src/c.cs"), "x");

        Assert.Equal(["src", ".filehide", "b.txt"], (await browser.List(Workspace(temp), string.Empty, false, CancellationToken.None)).Entries.Select(entry => entry.Name));
        Assert.Equal([".filehide", "c.cs", "keep.log"], (await browser.List(Workspace(temp), "src", false, CancellationToken.None)).Entries.Select(entry => entry.Name));
        Assert.Equal(["bin", "src", ".filehide", "a.log", "b.txt"], (await browser.List(Workspace(temp), string.Empty, true, CancellationToken.None)).Entries.Select(entry => entry.Name));
        Assert.Empty((await browser.List(Workspace(temp), "bin", false, CancellationToken.None)).Entries);
    }

    [Fact]
    public async Task Search_FindsFilesByFuzzyNameBestFirstAndSkipsGitAndHiddenFiles()
    {
        using TempFolder temp = new();
        Directory.CreateDirectory(temp.Combine(".git"));
        Directory.CreateDirectory(temp.Combine("src"));
        Directory.CreateDirectory(temp.Combine("gen"));
        File.WriteAllText(temp.Combine(".git/config"), "x");
        File.WriteAllText(temp.Combine(".filehide"), "gen/\n");
        File.WriteAllText(temp.Combine("gen/config.cs"), "x");
        File.WriteAllText(temp.Combine("src/config.cs"), "x");
        File.WriteAllText(temp.Combine("src/readme.md"), "x");
        File.WriteAllText(temp.Combine("cfg.txt"), "x");

        IReadOnlyList<FileSearchResult> found = await browser.Search(Workspace(temp), "cfg", false, false, CancellationToken.None);
        Assert.Equal(["cfg.txt", "src/config.cs"], found.Select(result => result.Path));
        Assert.All(found, result => Assert.Equal(0, result.Line));

        IReadOnlyList<FileSearchResult> all = await browser.Search(Workspace(temp), "config", false, true, CancellationToken.None);
        Assert.Equal(["gen/config.cs", "src/config.cs"], all.Select(result => result.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Search_ContentFindsMatchingLinesIgnoringCaseAndBinaryFiles()
    {
        using TempFolder temp = new();
        File.WriteAllText(temp.Combine("a.txt"), "one\n  Needle here  \nthree");
        File.WriteAllBytes(temp.Combine("b.bin"), [110, 101, 101, 100, 108, 101, 0, 1]);
        File.WriteAllText(temp.Combine("c.txt"), "nothing");

        IReadOnlyList<FileSearchResult> found = await browser.Search(Workspace(temp), "needle", true, false, CancellationToken.None);

        FileSearchResult hit = Assert.Single(found);
        Assert.Equal("a.txt", hit.Path);
        Assert.Equal(2, hit.Line);
        Assert.Equal("Needle here", hit.Text);
    }
}
