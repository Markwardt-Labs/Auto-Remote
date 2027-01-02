namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Makes the native libraries Whisper runs on, which the server executable holds, available to it.
/// </summary>
internal interface IWhisperRuntime
{
    /// <summary>
    /// Writes the libraries below a folder, where they are not there yet, and has Whisper load them from there.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once Whisper can load them.</returns>
    Task Install(string folder, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class WhisperRuntime : IWhisperRuntime
{
    private readonly string prefix = "whisper-native/";

    /// <inheritdoc />
    public async Task Install(string folder, CancellationToken cancellation)
    {
        string root = Path.Combine(folder, typeof(RuntimeOptions).Assembly.GetName().Version!.ToString());
        string libraries = Path.Combine(root, "runtimes", "vulkan", OperatingSystem.IsWindows() ? "win-x64" : "linux-x64");
        Directory.CreateDirectory(libraries);
        Assembly assembly = typeof(WhisperRuntime).Assembly;

        foreach (string resource in assembly.GetManifestResourceNames().Where(item => item.StartsWith(prefix, StringComparison.Ordinal)))
        {
            string file = Path.Combine(libraries, resource[prefix.Length..]);
            await using Stream embedded = assembly.GetManifestResourceStream(resource)!;

            if (File.Exists(file) && new FileInfo(file).Length == embedded.Length)
            {
                continue;
            }

            string partial = file + ".partial";

            await using (FileStream target = File.Create(partial))
            {
                await embedded.CopyToAsync(target, cancellation);
            }

            File.Move(partial, file, true);
        }

        // Whisper.net looks for the libraries beside this, which names no file of its own.
        RuntimeOptions.LibraryPath = Path.Combine(root, "whisper");
    }
}
