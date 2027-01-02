namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Turns recorded speech into text with the speech command from the server config, for the voice input of the clients.
/// </summary>
internal interface ISpeechService
{
    /// <summary>
    /// Takes up the server settings.
    /// </summary>
    /// <param name="config">The server settings.</param>
    void Configure(ServerConfig config);

    /// <summary>
    /// Transcribes recorded speech.
    /// </summary>
    /// <param name="data">The base64 WAV audio.</param>
    /// <param name="cancellation">Cancels the transcription, which ends the speech command.</param>
    /// <returns>The text the speech command printed, trimmed; empty when nothing was heard.</returns>
    /// <exception cref="RequestException">The server has no speech command, the audio is not base64 or it is empty or larger than the limit, or the command failed or ran too long.</exception>
    Task<string> Transcribe(string data, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class SpeechService(IWhisperRuntime runtime, Func<string, SpeechModel, ISpeechReader>? create = null) : ISpeechService
{
    private readonly Func<string, SpeechModel, ISpeechReader> create = create ?? ((folder, model) => new SpeechReader(folder, model));

    private readonly int maxAudio = 4 * 1024 * 1024;

    private readonly TimeSpan timeout = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim opening = new(1, 1);

    private ServerConfig config = new() { Port = 0, Key = string.Empty };

    private ISpeechReader? reader;

    /// <inheritdoc />
    public void Configure(ServerConfig config)
    {
        this.config = config;
        reader = null;

        if (string.IsNullOrWhiteSpace(config.SpeechCommand) && !string.IsNullOrWhiteSpace(config.SpeechModel))
        {
            _ = Prefetch();
        }
    }

    /// <inheritdoc />
    public async Task<string> Transcribe(string data, CancellationToken cancellation)
    {
        byte[] bytes = new byte[data.Length / 4 * 3 + 3];

        if (!Convert.TryFromBase64String(data, bytes, out int length) || length == 0)
        {
            throw new RequestException("The recording is empty or not valid base64.");
        }

        if (length > maxAudio)
        {
            throw new RequestException($"The recording is larger than {maxAudio / 1024 / 1024} MB.");
        }

        if (string.IsNullOrWhiteSpace(config.SpeechCommand))
        {
            return await Read(bytes.AsMemory(0, length), cancellation);
        }

        string folder = Path.Combine(Path.GetTempPath(), "auto-remote-speech-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            string file = Path.Combine(folder, "speech.wav");
            await File.WriteAllBytesAsync(file, bytes.AsMemory(0, length), cancellation);
            return await Run(file, cancellation);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private async Task<string> Read(ReadOnlyMemory<byte> recording, CancellationToken cancellation)
    {
        (ISpeechReader speech, string? language) = await Open(cancellation);

        try
        {
            return (await speech.Transcribe(recording, language, cancellation)).Trim();
        }
        catch (InvalidDataException exception)
        {
            throw new RequestException($"The recording could not be read: {exception.Message}");
        }
        catch (HttpRequestException exception)
        {
            throw new RequestException($"The speech model could not be downloaded: {exception.Message}");
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not RequestException and not OutOfMemoryException)
        {
            throw new RequestException($"The speech could not be turned into text: {exception.Message}");
        }
    }

    private async Task<(ISpeechReader Reader, string? Language)> Open(CancellationToken cancellation)
    {
        string name = config.SpeechModel?.Trim() ?? string.Empty;

        if (name.Length == 0)
        {
            throw new RequestException("Voice input is turned off on the server: set speechModel or speechCommand in its config.");
        }

        bool english = name.EndsWith(".en", StringComparison.OrdinalIgnoreCase);
        string size = english ? name[..^3] : name;

        if (!Enum.GetNames<SpeechModel>().Contains(size, StringComparer.OrdinalIgnoreCase))
        {
            throw new RequestException($"The speech model {name} is none of {string.Join(", ", Enum.GetNames<SpeechModel>()).ToLowerInvariant()}. Set speechCommand in the server's config to use another one.");
        }

        await opening.WaitAsync(cancellation);

        try
        {
            if (reader is null)
            {
                await runtime.Install(Path.Combine(config.DataFolder, "native"), cancellation);
                reader = create(Path.Combine(config.DataFolder, "models"), Enum.Parse<SpeechModel>(size, true));
            }

            return (reader, english ? "en" : null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new RequestException($"The speech libraries could not be written: {exception.Message}");
        }
        finally
        {
            opening.Release();
        }
    }

    private async Task Prefetch()
    {
        try
        {
            await (await Open(CancellationToken.None)).Reader.Prepare(CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Voice input is optional: whatever goes wrong while fetching the model must leave the server running, and the next transcription reports it.
        }
    }

    private async Task<string> Run(string file, CancellationToken cancellation)
    {
        ProcessStartInfo start = new(config.SpeechCommand!) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };

        foreach (string argument in config.SpeechArguments)
        {
            start.ArgumentList.Add(argument.Replace("{file}", file, StringComparison.Ordinal));
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);
        Process process;

        try
        {
            process = Process.Start(start.Apart()) ?? throw new RequestException("The speech command could not be started.");
        }
        catch (Win32Exception exception)
        {
            throw new RequestException($"The speech command could not be started: {exception.Message}");
        }

        using (process)
        {
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(limit.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(limit.Token);

            try
            {
                await process.WaitForExitAsync(limit.Token);
                string text = await output;
                string error = await errors;

                if (process.ExitCode != 0)
                {
                    string reason = error.Trim().Split('\n').LastOrDefault(line => line.Length > 0) ?? $"exit code {process.ExitCode}";
                    throw new RequestException($"The speech command failed: {reason}");
                }

                return text.Trim();
            }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                cancellation.ThrowIfCancellationRequested();
                throw new RequestException("The speech command took too long.");
            }
        }
    }
}
