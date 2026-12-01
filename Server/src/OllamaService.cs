namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Starts the Ollama the local models run on when the model server is on this machine and nothing answers there, so the models work without the user starting it first. Ollama reads how long a model load may stall from a variable when it starts, so Auto Remote starts it itself, with no limit, as a child process that ends with the server. Nothing else about how Ollama runs is set here: an Ollama that already runs (a system service, for instance) is left alone, and its settings, such as the size of the context window, are configured on the system.
/// </summary>
internal interface IOllamaService : IAsyncDisposable
{
    /// <summary>
    /// Gets what is worth telling the user about the Ollama of the local models, or <see langword="null" /> when there is nothing.
    /// </summary>
    string? Note { get; }

    /// <summary>
    /// Makes sure the Ollama of the environment runs, as far as Auto Remote can: nothing happens for a model server that is not on this machine or that already answers, and a failure is reported as the note, never thrown.
    /// </summary>
    /// <param name="environment">The environment whose model server applies.</param>
    /// <param name="cancellation">Cancels the wait for Ollama to answer.</param>
    /// <returns>A task that completes when Ollama answers, or when it is clear that it will not.</returns>
    Task Ensure(AiEnvironment environment, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="reachable">Tells whether a model server answers, or <see langword="null" /> to ask its version over HTTP.</param>
/// <param name="launch">Starts Ollama with a command and variables, or <see langword="null" /> to start the process; it gives <see langword="null" /> when it could not be started.</param>
internal sealed class OllamaService(Func<Uri, CancellationToken, Task<bool>>? reachable = null, Func<string, IReadOnlyDictionary<string, string>, IOllamaRun?>? launch = null) : IOllamaService
{
    private static async Task<bool> Answers(Uri server, CancellationToken cancellation)
    {
        try
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(2) };
            using HttpResponseMessage response = await client.GetAsync(new Uri(server, "/api/version"), cancellation);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellation.IsCancellationRequested)
        {
            return false;
        }
    }

    private static IOllamaRun? Launch(string command, IReadOnlyDictionary<string, string> variables)
    {
        ProcessStartInfo info = new(command) { UseShellExecute = false };
        info.ArgumentList.Add("serve");

        foreach ((string name, string value) in variables)
        {
            info.Environment[name] = value;
        }

        try
        {
            return Process.Start(info) is { } process ? new OllamaProcess(process) : null;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    private readonly Func<Uri, CancellationToken, Task<bool>> answers = reachable ?? Answers;

    private readonly Func<string, IReadOnlyDictionary<string, string>, IOllamaRun?> start = launch ?? Launch;

    private readonly SemaphoreSlim working = new(1, 1);

    private IOllamaRun? run;

    private string? note;

    /// <summary>
    /// Gets how long a started Ollama has to answer.
    /// </summary>
    internal TimeSpan StartWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets how long a stopped Ollama has to stop answering.
    /// </summary>
    internal TimeSpan StopWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets how often the wait for Ollama to answer or stop asks.
    /// </summary>
    internal TimeSpan Poll { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <inheritdoc />
    public string? Note => note;

    private string Started { get; } = "Auto Remote started Ollama with no limit on how long a model load may stall.";

    /// <inheritdoc />
    public async Task Ensure(AiEnvironment environment, CancellationToken cancellation = default)
    {
        await working.WaitAsync(cancellation);

        try
        {
            await Apply(environment, cancellation);
        }
        finally
        {
            working.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        run?.Dispose();
        run = null;
        return ValueTask.CompletedTask;
    }

    private async Task Apply(AiEnvironment environment, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(environment.LocalServer, UriKind.Absolute, out Uri? address) || address.Scheme is not ("http" or "https"))
        {
            note = null;
            return;
        }

        if (!address.IsLoopback)
        {
            await Stop(address, cancellation);
            note = null;
            return;
        }

        bool up = await answers(address, cancellation);

        if (run is { IsRunning: false })
        {
            run = null;
        }

        if (run is not null && !up)
        {
            await Stop(address, cancellation);
            up = await answers(address, cancellation);
        }

        if (run is not null)
        {
            note = Started;
            return;
        }

        if (up)
        {
            note = null;
            return;
        }

        await Begin(environment, address, cancellation);
    }

    private async Task Begin(AiEnvironment environment, Uri address, CancellationToken cancellation)
    {
        Dictionary<string, string> variables = new() { ["OLLAMA_HOST"] = $"{address.Host}:{address.Port}", ["OLLAMA_LOAD_TIMEOUT"] = "0" };
        IOllamaRun? started = start(string.IsNullOrWhiteSpace(environment.OllamaCommand) ? "ollama" : environment.OllamaCommand, variables);

        if (started is null)
        {
            note = $"Ollama could not be started with the command '{environment.OllamaCommand}'.";
            return;
        }

        DateTime until = DateTime.UtcNow + StartWait;

        while (started.IsRunning && DateTime.UtcNow < until && !await answers(address, cancellation))
        {
            await Task.Delay(Poll, cancellation);
        }

        if (!started.IsRunning || !await answers(address, cancellation))
        {
            started.Dispose();
            note = "Ollama was started but did not answer.";
            return;
        }

        run = started;
        note = Started;
    }

    private async Task Stop(Uri address, CancellationToken cancellation)
    {
        if (run is null)
        {
            return;
        }

        run.Dispose();
        run = null;
        DateTime until = DateTime.UtcNow + StopWait;

        while (DateTime.UtcNow < until && await answers(address, cancellation))
        {
            await Task.Delay(Poll, cancellation);
        }
    }

    private sealed class OllamaProcess(Process process) : IOllamaRun
    {
        public bool IsRunning
        {
            get
            {
                try
                {
                    return !process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }
        }

        public void Dispose()
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                    process.WaitForExit(5000);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
            }

            process.Dispose();
        }
    }
}
