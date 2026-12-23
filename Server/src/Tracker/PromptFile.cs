namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A file that goes to the AI with a prepared prompt.
/// </summary>
/// <param name="Name">The name it was attached with.</param>
/// <param name="Path">Where its content is kept.</param>
internal sealed record PromptFile(string Name, string Path);
