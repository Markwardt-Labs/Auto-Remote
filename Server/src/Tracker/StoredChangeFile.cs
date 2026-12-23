namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A file of a change as the tracker keeps track of it; its content is a file of its own named by its identifier.
/// </summary>
/// <param name="Id">The identifier.</param>
/// <param name="Name">The name it was attached with.</param>
/// <param name="Size">The size in bytes.</param>
internal sealed record StoredChangeFile(Guid Id, string Name, long Size);
