namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Reads which version of an AI tool is installed.
/// </summary>
internal interface IToolVersions
{
    /// <summary>
    /// Asks a tool its version.
    /// </summary>
    /// <param name="command">The command that starts the tool.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The version number, or <see langword="null" /> when the tool is not there or does not say.</returns>
    Task<string?> Read(string command, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class ToolVersions : IToolVersions
{
    private readonly Regex number = new(@"\d+\.\d+(\.\d+)*(-[0-9A-Za-z.]+)?", RegexOptions.CultureInvariant);

    /// <summary>
    /// Gets how long a tool has to say its version.
    /// </summary>
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public async Task<string?> Read(string command, CancellationToken cancellation)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(Timeout);
        ProcessStartInfo start = new(command, ["--version"]) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = Path.GetTempPath() };

        try
        {
            using Process process = Process.Start(start)!;
            process.StandardInput.Close();

            try
            {
                Task<string> errors = process.StandardError.ReadToEndAsync(limit.Token);
                string output = await process.StandardOutput.ReadToEndAsync(limit.Token);
                await errors;
                await process.WaitForExitAsync(limit.Token);
                return process.ExitCode == 0 && number.Match(output) is { Success: true } found ? found.Value : null;
            }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                cancellation.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
