namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class FilesImageTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Guid id = Guid.NewGuid();

    private readonly ConcurrentDictionary<string, (string Type, byte[] Data, string Version)> images = new()
    {
        ["a.png"] = ("image/png", TestImages.Png(2, 2), "1"),
        ["draw.svg"] = ("image/svg+xml", TestImages.Svg(10), "1")
    };

    private readonly ConcurrentQueue<string> reads = new();

    private FileContent Content(string path, string? known)
    {
        if (!images.TryGetValue(path, out (string Type, byte[] Data, string Version) image))
        {
            return new FileContent { Path = path, Text = "text of " + path };
        }

        return new FileContent { Path = path, Text = string.Empty, Image = new FileImage { MediaType = image.Type, Version = image.Version, Size = image.Data.Length, Data = known == image.Version ? default(ReadOnlyMemory<byte>?) : image.Data } };
    }

    private async Task<FilesViewModel> Create()
    {
        string[] names = ["a.png", "draw.svg", "notes.txt"];
        connection.Setup(x => x.GetGitStatus(id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetGitChanges(id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.ListFiles(id, string.Empty, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [.. names.Select(name => new FileEntry { Name = name, Path = name, IsFolder = false })] });
        connection.Setup(x => x.ReadFile(id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, string path, CancellationToken _) =>
        {
            reads.Enqueue($"read {path}");
            return Content(path, null);
        });
        connection.Setup(x => x.ReadFileAgain(id, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, string path, string known, CancellationToken _) =>
        {
            reads.Enqueue($"again {path} {known}");
            return Content(path, known);
        });
        FilesViewModel files = new(connection.Object, id, new GitViewModel(connection.Object, id), true, TimeSpan.FromMilliseconds(10));
        await files.Start();
        return files;
    }

    private Task Open(FilesViewModel files, string path) => files.Choose(files.Nodes.Single(node => node.Path == path));

    private void Changed() => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.FilesChanged, WorkspaceId = id, Path = string.Empty });

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private (bool Image, bool Text, bool Svg, bool Findable, bool Wraps) Shown(FilesViewModel files) => (files.IsImagePreview, files.IsTextPreview, files.IsSvgPreview, files.IsFindable, files.CanWrap);

    [Fact]
    public async Task AnImageFileShowsAsAPictureWithoutTheToolsForText()
    {
        FilesViewModel files = await Create();

        await Open(files, "a.png");

        Assert.Equal((true, false, false, false, false), Shown(files));
        Assert.Same(files.Preview, files.ImageFile);
        Assert.Null(files.SourceFile);
        Assert.Equal("a.png", files.PreviewTitle);
        Assert.True(files.IsPreviewing);

        await Open(files, "notes.txt");

        Assert.Equal((false, true, false, true, true), Shown(files));
        Assert.Null(files.ImageFile);
        Assert.Same(files.Preview, files.SourceFile);
    }

    [Fact]
    public async Task OpeningAnImageClosesTheFindBarOfTheTextBeforeIt()
    {
        FilesViewModel files = await Create();
        await Open(files, "notes.txt");
        files.Find.IsOpen = true;
        files.Find.Query = "text";
        Assert.NotEmpty(files.Find.Matches!.Starts);

        await Open(files, "a.png");

        Assert.False(files.Find.IsOpen);
    }

    [Fact]
    public async Task AnSvgShowsItsPictureAndItsSourceOnRequestWithEveryFileStartingAsItsPicture()
    {
        FilesViewModel files = await Create();
        await Open(files, "draw.svg");
        Assert.Equal((true, false, true, false, false), Shown(files));
        List<string?> raised = [];
        files.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        files.ShowImageSource = true;

        Assert.Equal((false, true, true, true, true), Shown(files));
        Assert.Null(files.ImageFile);
        Assert.Equal(Encoding.UTF8.GetString(TestImages.Svg(10)), files.SourceFile!.Text);
        Assert.Equal("draw.svg", files.SourceFile.Path);
        Assert.All(new[] { nameof(files.SourceFile), nameof(files.ImageFile), nameof(files.IsImagePreview), nameof(files.IsTextPreview), nameof(files.IsFindable), nameof(files.CanWrap) }, name => Assert.Contains(name, raised));
        files.Find.IsOpen = true;
        files.Find.Query = "rect";
        Assert.Single(files.Find.Matches!.Starts);

        files.ShowImageSource = false;

        Assert.Equal((true, false, true, false, false), Shown(files));
        Assert.False(files.Find.IsOpen);

        files.ShowImageSource = true;
        await Open(files, "a.png");
        await Open(files, "draw.svg");

        Assert.False(files.ShowImageSource);
        Assert.True(files.IsImagePreview);
    }

    [Fact]
    public async Task TheSourceOfALargeSvgIsCutShortAndSaysSo()
    {
        images["draw.svg"] = ("image/svg+xml", Encoding.UTF8.GetBytes("<svg>" + new string('a', 300 * 1024)), "1");
        FilesViewModel files = await Create();
        await Open(files, "draw.svg");
        Assert.Equal("draw.svg", files.PreviewTitle);

        files.ShowImageSource = true;

        Assert.Equal((256 * 1024, true), (files.SourceFile!.Text.Length, files.SourceFile.Truncated));
        Assert.Equal("draw.svg (first part only)", files.PreviewTitle);
    }

    [Fact]
    public async Task ALineFoundInAnSvgShowsItsSource()
    {
        FilesViewModel files = await Create();
        connection.Setup(x => x.SearchFiles(id, "rect", true, false, It.IsAny<CancellationToken>())).ReturnsAsync([new FileSearchResult { Path = "draw.svg", Line = 2, Text = "<rect" }]);
        files.Search.IsOpen = true;
        files.Search.SearchContent = true;
        files.Search.Query = "rect";
        await Until(() => files.Search.Results.Count == 1);

        files.Search.ChooseCommand.Execute(files.Search.Results[0]);
        await Until(() => files.Preview is not null);

        Assert.True(files.ShowImageSource);
        Assert.True(files.IsTextPreview);
        Assert.True(files.Find.IsOpen);
        Assert.Single(files.Find.Matches!.Starts);
    }

    [Fact]
    public async Task AnImageThatIsReadAgainStaysUntilItsContentChanges()
    {
        FilesViewModel files = await Create();
        await Open(files, "a.png");
        FileContent opened = files.Preview!;

        Changed();
        await Until(() => reads.Contains("again a.png 1"));
        await Task.Delay(50);

        Assert.Same(opened, files.Preview);

        images["a.png"] = ("image/png", TestImages.Png(3, 3), "2");
        Changed();
        await Until(() => files.Preview?.Image?.Version == "2");

        Assert.NotNull(files.Preview!.Image!.Data);
        Assert.Equal(["read a.png"], reads.Where(read => read.StartsWith("read ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnSvgThatChangesKeepsShowingItsSource()
    {
        FilesViewModel files = await Create();
        await Open(files, "draw.svg");
        files.ShowImageSource = true;

        images["draw.svg"] = ("image/svg+xml", TestImages.Svg(20), "2");
        Changed();
        await Until(() => files.Preview?.Image?.Version == "2");

        Assert.True(files.ShowImageSource);
        Assert.Equal(Encoding.UTF8.GetString(TestImages.Svg(20)), files.SourceFile!.Text);
    }

    [Fact]
    public async Task AFileThatStopsBeingAnImageShowsAsText()
    {
        FilesViewModel files = await Create();
        await Open(files, "a.png");

        images.TryRemove("a.png", out _);
        Changed();
        await Until(() => files.IsTextPreview);

        Assert.Equal("text of a.png", files.SourceFile!.Text);
        Assert.Null(files.ImageFile);
    }
}
