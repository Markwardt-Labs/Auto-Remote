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

    /// <summary>
    /// Runs a program and writes a text to its standard input, which keeps what is secret in it off the command line that other users of the computer can read.
    /// </summary>
    /// <param name="file">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="input">What it reads from its standard input, which ends after it.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The exit code and what the program wrote.</returns>
    Task<(int ExitCode, string Output)> Feed(string file, IReadOnlyList<string> arguments, string input, CancellationToken cancellation);
}

/// <summary>
/// The default <see cref="ICommandRunner" />, which starts a process.
/// </summary>
internal sealed class CommandRunner : ICommandRunner
{
    /// <inheritdoc />
    public Task<(int ExitCode, string Output)> Run(string file, IReadOnlyList<string> arguments, CancellationToken cancellation) => Feed(file, arguments, string.Empty, cancellation);

    /// <inheritdoc />
    public async Task<(int ExitCode, string Output)> Feed(string file, IReadOnlyList<string> arguments, string input, CancellationToken cancellation)
    {
        ProcessStartInfo start = new(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new IOException($"{file} could not be started.");
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancellation);
        Task<string> errors = process.StandardError.ReadToEndAsync(cancellation);

        try
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), cancellation);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        await process.WaitForExitAsync(cancellation);
        return (process.ExitCode, await output + await errors);
    }
}
