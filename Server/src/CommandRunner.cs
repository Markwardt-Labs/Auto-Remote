namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Runs an external command to completion.
/// </summary>
internal interface ICommandRunner
{
    /// <summary>
    /// Runs a command.
    /// </summary>
    /// <param name="file">The executable.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="cancellation">Cancels the command.</param>
    /// <returns>The exit code and what the command printed.</returns>
    Task<(int ExitCode, string Output)> Run(string file, IReadOnlyList<string> arguments, CancellationToken cancellation);
}

/// <summary>
/// The default <see cref="ICommandRunner" />, which starts a process.
/// </summary>
internal sealed class CommandRunner : ICommandRunner
{
    /// <inheritdoc />
    public async Task<(int ExitCode, string Output)> Run(string file, IReadOnlyList<string> arguments, CancellationToken cancellation)
    {
        ProcessStartInfo start = new(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new IOException($"{file} could not be started.");
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancellation);
        Task<string> errors = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        return (process.ExitCode, await output + await errors);
    }
}
