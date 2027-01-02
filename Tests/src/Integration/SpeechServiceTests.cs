namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class SpeechServiceTests
{
    private readonly Mock<ISpeechReader> reader = new();

    private readonly Mock<IWhisperRuntime> runtime = new();

    private readonly ConcurrentQueue<(string Folder, SpeechModel Model)> opened = new();

    private readonly SpeechService service;

    public SpeechServiceTests()
    {
        service = new SpeechService(runtime.Object, (folder, model) =>
        {
            opened.Enqueue((folder, model));
            return reader.Object;
        });
    }

    private ServerConfig Config(string? model = "small.en") => new() { Port = 1, Key = "k", DataFolder = "/data", SpeechModel = model };

    private void Hear(string text, Action<ReadOnlyMemory<byte>, string?>? heard = null)
        => reader.Setup(x => x.Transcribe(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Callback((ReadOnlyMemory<byte> wav, string? language, CancellationToken _) => heard?.Invoke(wav, language)).ReturnsAsync(text);

    private string Audio(int bytes = 4) => Convert.ToBase64String(new byte[bytes].Select((_, i) => (byte)(i + 1)).ToArray());

    private void Use(string script) => service.Configure(new ServerConfig { Port = 1, Key = "k", SpeechCommand = "sh", SpeechArguments = ["-c", script, "speech", "{file}"] });

    [Fact]
    public async Task Transcribe_RunsTheSpeechCommandOnTheRecordingAndAnswersItsTrimmedOutput()
    {
        Use("echo \"  heard $(wc -c < \"$1\") bytes  \"");

        string text = await service.Transcribe(Audio(10), CancellationToken.None);

        Assert.Equal("heard 10 bytes", text);
    }

    [Theory]
    [InlineData("small.en", SpeechModel.Small, "en")]
    [InlineData("tiny", SpeechModel.Tiny, null)]
    [InlineData(" Base.EN ", SpeechModel.Base, "en")]
    [InlineData("medium", SpeechModel.Medium, null)]
    [InlineData("LARGE", SpeechModel.Large, null)]
    public async Task Transcribe_WithoutASpeechCommandReadsWithTheNamedModelInEnglishWhenItsNameSaysSoAndTrimsTheText(string name, SpeechModel model, string? language)
    {
        byte[] recording = [];
        string? asked = "none";
        Hear(" built in ", (wav, given) => (recording, asked) = (wav.ToArray(), given));
        service.Configure(Config(name));

        string text = await service.Transcribe(Audio(6), CancellationToken.None);
        await service.Transcribe(Audio(6), CancellationToken.None);

        Assert.Equal("built in", text);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, recording);
        Assert.Equal(language, asked);
        Assert.Equal((Path.Combine("/data", "models"), model), Assert.Single(opened));
        runtime.Verify(x => x.Install(Path.Combine("/data", "native"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("huge")]
    [InlineData("1")]
    [InlineData(".en")]
    [InlineData("/models/ggml-small.bin")]
    public async Task Transcribe_NamesTheModelsThereAreWhenTheSetOneIsUnknown(string name)
    {
        service.Configure(Config(name));

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(), CancellationToken.None));

        Assert.StartsWith($"The speech model {name} is none of tiny, base, small, medium, large.", exception.Message);
        Assert.Empty(opened);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task Transcribe_SaysThatVoiceInputIsOffWithoutAModelAndACommand(string? name)
    {
        service.Configure(Config(name));

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(), CancellationToken.None));

        Assert.Contains("turned off", exception.Message);
    }

    [Fact]
    public async Task Configure_WithAnotherModelOpensThatOne()
    {
        Hear("x");
        service.Configure(Config("tiny"));
        await service.Transcribe(Audio(), CancellationToken.None);

        service.Configure(Config("base"));
        await service.Transcribe(Audio(), CancellationToken.None);

        Assert.Equal([SpeechModel.Tiny, SpeechModel.Base], opened.Select(item => item.Model));
    }

    [Fact]
    public async Task Transcribe_WithASpeechCommandLeavesTheBuiltInModelAlone()
    {
        Use("echo command");

        string text = await service.Transcribe(Audio(), CancellationToken.None);

        Assert.Equal("command", text);
        Assert.Empty(opened);
        runtime.Verify(x => x.Install(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(typeof(InvalidDataException), "The recording could not be read: reason")]
    [InlineData(typeof(HttpRequestException), "The speech model could not be downloaded: reason")]
    [InlineData(typeof(InvalidOperationException), "The speech could not be turned into text: reason")]
    public async Task Transcribe_SaysWhyTheBuiltInModelCannotTranscribe(Type failure, string expected)
    {
        reader.Setup(x => x.Transcribe(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync((Exception)Activator.CreateInstance(failure, "reason")!);
        service.Configure(Config());

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(), CancellationToken.None));

        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task Transcribe_SaysThatTheLibrariesCouldNotBeWrittenAndTriesAgainTheNextTime()
    {
        Hear("heard");
        bool isFull = true;
        runtime.Setup(x => x.Install(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => isFull ? Task.FromException(new IOException("No space left")) : Task.CompletedTask);
        service.Configure(Config());

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(), CancellationToken.None));
        isFull = false;

        Assert.Equal("The speech libraries could not be written: No space left", exception.Message);
        Assert.Equal("heard", await service.Transcribe(Audio(), CancellationToken.None));
    }

    [Fact]
    public async Task Configure_StartsDownloadingTheModelOnlyWhenTheBuiltInOneIsUsed()
    {
        TaskCompletionSource prepared = new();
        reader.Setup(x => x.Prepare(It.IsAny<CancellationToken>())).Callback(prepared.SetResult).Returns(Task.CompletedTask);

        service.Configure(Config(""));
        service.Configure(Config() with { SpeechCommand = "sh" });
        await Task.Delay(50);
        Assert.Empty(opened);

        service.Configure(Config());
        await prepared.Task.WaitAsync(TimeSpan.FromSeconds(5));

        reader.Verify(x => x.Prepare(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task Configure_SwallowsAnyFailureOfTheDownloadSoTheServerKeepsRunningWithoutVoiceInput(Type failure)
    {
        List<Exception> unobserved = [];
        void Watch(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            lock (unobserved)
            {
                unobserved.AddRange(args.Exception.InnerExceptions.Where(item => item.Message == "speech-probe"));
            }
        }

        TaskScheduler.UnobservedTaskException += Watch;

        try
        {
            TaskCompletionSource prepared = new();
            reader.Setup(x => x.Prepare(It.IsAny<CancellationToken>())).Returns(() =>
            {
                prepared.SetResult();
                return Task.FromException((Exception)Activator.CreateInstance(failure, "speech-probe")!);
            });
            reader.Setup(x => x.Transcribe(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("offline"));

            service.Configure(Config());
            await prepared.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(100);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            RequestException refused = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(), CancellationToken.None));

            Assert.Empty(unobserved);
            Assert.Contains("could not be downloaded", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Watch;
        }
    }

    [Fact]
    public async Task Transcribe_ReportsWhyTheCommandFailed()
    {
        Use("echo nope >&2; exit 3");

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(), CancellationToken.None));

        Assert.Contains("nope", exception.Message);
    }

    [Fact]
    public async Task Transcribe_NamesACommandThatCannotBeStarted()
    {
        service.Configure(new ServerConfig { Port = 1, Key = "k", SpeechCommand = "/no/such/speech-command" });

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(), CancellationToken.None));

        Assert.Contains("/no/such/speech-command", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    public async Task Transcribe_RejectsARecordingThatIsEmptyOrNotBase64(string data)
    {
        Use("echo hi");

        await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(data, CancellationToken.None));
    }

    [Fact]
    public async Task Transcribe_RejectsARecordingAboveTheLimit()
    {
        Use("echo hi");

        RequestException exception = await Assert.ThrowsAsync<RequestException>(() => service.Transcribe(Audio(5 * 1024 * 1024), CancellationToken.None));

        Assert.Contains("larger", exception.Message);
    }

    [Fact]
    public async Task Transcribe_EndsTheCommandAndLeavesNoFileBehindWhenCancelled()
    {
        using TempFolder temp = new();
        service.Configure(new ServerConfig { Port = 1, Key = "k", SpeechCommand = "sh", SpeechArguments = ["-c", "echo \"$1\" > \"$2\"; sleep 30", "speech", "{file}", temp.Combine("path")] });
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(700));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.Transcribe(Audio(), cancel.Token));

        string recording = (await File.ReadAllTextAsync(temp.Combine("path"))).Trim();
        Assert.False(File.Exists(recording));
    }

    [Fact]
    public async Task Install_WritesTheLibrariesWhisperLoadsOnceAndMakesADamagedOneAnew()
    {
        using TempFolder temp = new();
        WhisperRuntime libraries = new();

        await libraries.Install(temp.Path, CancellationToken.None);

        string[] files = Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        Assert.DoesNotContain(files, file => file.EndsWith(".partial", StringComparison.Ordinal));
        Assert.All(files, file => Assert.Contains(OperatingSystem.IsWindows() ? "win-x64" : Path.Combine("runtimes", "vulkan", "linux-x64"), file));
        Dictionary<string, long> sizes = files.ToDictionary(file => file, file => new FileInfo(file).Length);
        await File.WriteAllTextAsync(files[0], "cut off");

        await libraries.Install(temp.Path, CancellationToken.None);

        Assert.Equal(sizes, files.ToDictionary(file => file, file => new FileInfo(file).Length));
    }
}
