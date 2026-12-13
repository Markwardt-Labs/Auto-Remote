namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A file waiting in the message box to be sent with the next prompt.
/// </summary>
internal sealed record ChatAttachment
{
    /// <summary>
    /// Gets the file name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the file content.
    /// </summary>
    public required ReadOnlyMemory<byte> Data { get; init; }

    /// <summary>
    /// Gets where the server already has the file, for one that was uploaded for work that waited and was cancelled, so it is not uploaded again; <see langword="null" /> for a file of this client, whose content is <see cref="Data" />.
    /// </summary>
    public string? ServerPath { get; init; }
}

/// <summary>
/// Sends attached files on their way.
/// </summary>
internal static class ChatAttachmentExtensions
{
    extension(ObservableCollection<ChatAttachment> files)
    {
        /// <summary>
        /// Puts the files that are not on the server yet there, and keeps where each is now.
        /// </summary>
        /// <param name="connection">The server connection.</param>
        /// <param name="workspaceId">The workspace the files are for.</param>
        /// <returns>A task that completes once all are uploaded.</returns>
        public async Task Upload(IServerConnection connection, Guid workspaceId)
        {
            foreach (ChatAttachment file in files.Where(file => file.ServerPath is null).ToList())
            {
                string path = await connection.UploadAttachment(workspaceId, file.Name, file.Data, CancellationToken.None);

                if (files.IndexOf(file) is int index and >= 0)
                {
                    files[index] = file with { ServerPath = path };
                }
            }
        }
    }
}
