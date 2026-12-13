namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Where a chosen or pasted file is attached to.
/// </summary>
/// <param name="Max">The largest file, in bytes, that is read in full.</param>
/// <param name="Attach">Attaches a file by its name and content.</param>
/// <param name="Fail">Shows why a file could not be read.</param>
internal sealed record AttachmentTarget(int Max, Action<string, ReadOnlyMemory<byte>> Attach, Action<string> Fail);
