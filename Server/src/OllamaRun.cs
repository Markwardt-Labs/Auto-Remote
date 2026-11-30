namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A running Ollama that Auto Remote started.
/// </summary>
internal interface IOllamaRun : IDisposable
{
    /// <summary>
    /// Gets a value indicating whether the process is still running.
    /// </summary>
    bool IsRunning { get; }
}
