namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The program of Live AI that looks through and moves files where they are, which the server carries for the machines of isolated workspaces.
/// </summary>
internal interface IFilesProgram
{
    /// <summary>
    /// Gets the version of the program, which is that of Live AI.
    /// </summary>
    string Version { get; }

    /// <summary>
    /// Writes the program to a folder named after its version, unless it is there already.
    /// </summary>
    /// <param name="folder">The folder to make it in, where other versions are removed.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The folder of the program.</returns>
    Task<string> Extract(string folder, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class FilesProgram : IFilesProgram
{
    private readonly string prefix = "liveai-files/";

    /// <inheritdoc />
    public string Version { get; } = typeof(Prompter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <inheritdoc />
    public async Task<string> Extract(string folder, CancellationToken cancellation)
    {
        string target = Path.Combine(folder, Version);

        if (Directory.Exists(target))
        {
            return target;
        }

        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        // Written aside first, so an unfinished copy is never taken for the program.
        string partial = Path.Combine(folder, "partial");
        Directory.CreateDirectory(partial);
        Assembly assembly = typeof(FilesProgram).Assembly;

        foreach (string name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            await using Stream content = assembly.GetManifestResourceStream(name)!;
            await using FileStream file = File.Create(Path.Combine(partial, name[prefix.Length..]));
            await content.CopyToAsync(file, cancellation);
        }

        Directory.Move(partial, target);
        return target;
    }
}
