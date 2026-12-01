namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class OllamaServiceTests
{
    private readonly List<(string Command, Dictionary<string, string> Variables)> launched = [];

    private readonly List<Fake> runs = [];

    private bool up;

    private bool launching = true;

    private bool answers = true;

    private bool outsideRunning;

    private sealed class Fake(Action stopped) : IOllamaRun
    {
        public bool IsRunning { get; set; } = true;

        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            IsRunning = false;
            stopped();
        }
    }

    private OllamaService Service() => new((_, _) => Task.FromResult(up || outsideRunning), (command, variables) =>
    {
        launched.Add((command, new Dictionary<string, string>(variables)));

        if (!launching)
        {
            return null;
        }

        Fake run = new(() => up = false);
        runs.Add(run);
        up = answers;
        return run;
    })
    {
        StartWait = TimeSpan.FromMilliseconds(100),
        StopWait = TimeSpan.FromMilliseconds(100),
        Poll = TimeSpan.FromMilliseconds(5)
    };

    private AiEnvironment Environment(string server = "http://localhost:11434/v1") => new() { LocalServer = server, OllamaCommand = "/opt/ollama" };

    [Fact]
    public async Task Ensure_StartsOllamaThatIsNotRunningWithNoLoadTimeAndNothingElseSet()
    {
        OllamaService service = Service();

        await service.Ensure(Environment("http://127.0.0.1:11500/v1"));

        (string command, Dictionary<string, string> variables) = Assert.Single(launched);
        Assert.Equal("/opt/ollama", command);
        Assert.Equal(new Dictionary<string, string> { ["OLLAMA_HOST"] = "127.0.0.1:11500", ["OLLAMA_LOAD_TIMEOUT"] = "0" }, variables);
        Assert.Contains("no limit on how long a model load may stall", service.Note);
    }

    [Fact]
    public async Task Ensure_StartsOllamaOnlyOnceWhileItRuns()
    {
        OllamaService service = Service();

        await service.Ensure(Environment());
        await service.Ensure(Environment());

        Assert.Single(launched);
        Assert.False(runs[0].Disposed);
        Assert.Contains("Auto Remote started Ollama", service.Note);
    }

    [Fact]
    public async Task Ensure_StartsItAgainWhenTheOneItStartedStoppedOnItsOwn()
    {
        OllamaService service = Service();
        await service.Ensure(Environment());
        runs[0].IsRunning = false;
        up = false;

        await service.Ensure(Environment());

        Assert.Equal(2, launched.Count);
    }

    [Fact]
    public async Task Ensure_LeavesAnOllamaThatRunsOutsideAutoRemoteAloneAndSaysNothingAboutIt()
    {
        outsideRunning = true;
        OllamaService service = Service();

        await service.Ensure(Environment());

        Assert.Empty(launched);
        Assert.Null(service.Note);
    }

    [Fact]
    public async Task Ensure_DoesNothingForAModelServerThatIsNotOnThisMachine()
    {
        OllamaService service = Service();

        await service.Ensure(Environment("http://gpu-box:11434/v1"));

        Assert.Empty(launched);
        Assert.Null(service.Note);
    }

    [Fact]
    public async Task Ensure_StopsTheOllamaItStartedOnceTheModelServerIsOneOnAnotherMachine()
    {
        OllamaService service = Service();
        await service.Ensure(Environment());

        await service.Ensure(Environment("http://gpu-box:11434/v1"));

        Assert.True(runs[0].Disposed);
        Assert.Null(service.Note);
    }

    [Fact]
    public async Task Ensure_DoesNothingForAnAddressThatIsNotAServer()
    {
        OllamaService service = Service();

        await service.Ensure(Environment("not a url"));

        Assert.Empty(launched);
        Assert.Null(service.Note);
    }

    [Fact]
    public async Task Ensure_ReportsAnOllamaThatCannotBeStartedOrDoesNotAnswerAsANoteAndNeverThrows()
    {
        launching = false;
        OllamaService missing = Service();
        await missing.Ensure(Environment());
        Assert.Contains("could not be started with the command '/opt/ollama'", missing.Note);

        launching = true;
        answers = false;
        OllamaService silent = Service();
        await silent.Ensure(Environment());

        Assert.Contains("did not answer", silent.Note);
        Assert.True(runs[0].Disposed);
    }

    [Fact]
    public async Task Ensure_UsesTheOllamaCommandByDefaultWhenTheEnvironmentHasNone()
    {
        OllamaService service = Service();

        await service.Ensure(Environment() with { OllamaCommand = " " });

        Assert.Equal("ollama", launched[0].Command);
    }

    [Fact]
    public async Task DisposeAsync_StopsTheOllamaItStarted()
    {
        OllamaService service = Service();
        await service.Ensure(Environment());

        await service.DisposeAsync();

        Assert.True(runs[0].Disposed);
    }
}
