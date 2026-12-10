namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Gives read-only access to the files inside a workspace's folder.
/// </summary>
internal interface IWorkspaceFileBrowser
{
    /// <summary>
    /// Lists a folder inside the workspace folder.
    /// </summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="path">The folder, relative to the workspace folder; empty for the workspace folder.</param>
    /// <param name="showHidden">Whether to include the entries that a <c>.filehide</c> file hides.</param>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The folder's entries.</returns>
    /// <exception cref="RequestException">The path leaves the workspace folder, is missing, or cannot be read.</exception>
    Task<WorkspaceFiles> List(WorkspaceInfo workspace, string path, bool showHidden, CancellationToken cancellation);

    /// <summary>
    /// Searches the files inside the workspace folder, skipping the <c>.git</c> folder.
    /// </summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="query">The text to find.</param>
    /// <param name="content">Whether to search the contents of text files for lines containing the query, instead of matching file names fuzzily.</param>
    /// <param name="showHidden">Whether to include the files that a <c>.filehide</c> file hides.</param>
    /// <param name="cancellation">Cancels the search.</param>
    /// <returns>At most 50 files by name, best first, or at most 200 matching lines.</returns>
    Task<IReadOnlyList<FileSearchResult>> Search(WorkspaceInfo workspace, string query, bool content, bool showHidden, CancellationToken cancellation);

    /// <summary>
    /// Reads a text or image file inside the workspace folder. Images are told by how their content starts, except SVG, which is text and goes by its name.
    /// </summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="path">The file, relative to the workspace folder.</param>
    /// <param name="knownVersion">The <see cref="FileImage.Version" /> of the image the client has of this file, whose bytes are then left out when they are still the same.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The file text, truncated when large, or the whole of an image. An SVG too large to be shown as an image is read as text.</returns>
    /// <exception cref="RequestException">The path leaves the workspace folder, is missing, is neither a text nor an image file, or is an image too large to be shown.</exception>
    Task<FileContent> Read(WorkspaceInfo workspace, string path, string? knownVersion, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class WorkspaceFileBrowser : IWorkspaceFileBrowser
{
    private readonly IFileHide hide = new FileHide();

    private readonly int maxBytes = 256 * 1024;

    private readonly int maxSearchBytes = 1024 * 1024;

    private readonly int maxImageBytes = 20 * 1024 * 1024;

    private readonly string svgType = "image/svg+xml";

    private readonly int maxNameResults = 50;

    private readonly int maxContentResults = 200;

    private readonly StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <inheritdoc />
    public Task<WorkspaceFiles> List(WorkspaceInfo workspace, string path, bool showHidden, CancellationToken cancellation) => Task.Run(
        () =>
        {
            string root = Path.TrimEndingDirectorySeparator(workspace.Folder);
            string full = Resolve(root, path, workspace.IsIsolated);

            if (!Directory.Exists(full))
            {
                throw new RequestException($"The folder '{path}' does not exist.");
            }

            try
            {
                List<FileEntry> entries = [.. new DirectoryInfo(full).EnumerateFileSystemInfos()
                    .Select(info => (info, folder: info.Attributes.HasFlag(FileAttributes.Directory)))
                    .OrderByDescending(item => item.folder)
                    .ThenBy(item => item.info.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(item => new FileEntry { Name = item.info.Name, Path = Relative(root, item.info.FullName), IsFolder = item.folder, Size = item.info is FileInfo file ? file.Length : 0 })];

                string relative = Relative(root, full);
                return new WorkspaceFiles { Path = relative, Parent = relative.Length == 0 ? null : Relative(root, Path.GetDirectoryName(full)!), Entries = showHidden ? entries : hide.Apply(root, relative, entries) };
            }
            catch (UnauthorizedAccessException)
            {
                throw new RequestException($"Access to '{path}' is denied.");
            }
        },
        cancellation);

    /// <inheritdoc />
    public Task<IReadOnlyList<FileSearchResult>> Search(WorkspaceInfo workspace, string query, bool content, bool showHidden, CancellationToken cancellation) => Task.Run(
        () =>
        {
            string root = Path.TrimEndingDirectorySeparator(workspace.Folder);
            List<string> files = [];
            Walk(root, string.Empty, showHidden, files, cancellation);

            if (!content)
            {
                return (IReadOnlyList<FileSearchResult>)[.. files
                    .Select(path => (path, score: Score(path, query)))
                    .Where(item => item.score > 0)
                    .OrderByDescending(item => item.score)
                    .ThenBy(item => item.path, StringComparer.OrdinalIgnoreCase)
                    .Take(maxNameResults)
                    .Select(item => new FileSearchResult { Path = item.path })];
            }

            List<FileSearchResult> found = [];

            foreach (string path in files)
            {
                cancellation.ThrowIfCancellationRequested();

                if (found.Count >= maxContentResults)
                {
                    break;
                }

                string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));

                try
                {
                    if (new FileInfo(full).Length > maxSearchBytes || IsBinary(full))
                    {
                        continue;
                    }

                    int number = 0;

                    foreach (string line in File.ReadLines(full))
                    {
                        number++;

                        if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
                        {
                            found.Add(new FileSearchResult { Path = path, Line = number, Text = line.Trim() });

                            if (found.Count >= maxContentResults)
                            {
                                break;
                            }
                        }
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
                {
                }
            }

            return found;
        },
        cancellation);

    /// <inheritdoc />
    public async Task<FileContent> Read(WorkspaceInfo workspace, string path, string? knownVersion, CancellationToken cancellation)
    {
        string root = Path.TrimEndingDirectorySeparator(workspace.Folder);
        string full = Resolve(root, path, workspace.IsIsolated);

        if (!File.Exists(full))
        {
            throw new RequestException($"The file '{path}' does not exist.");
        }

        try
        {
            await using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, true);
            byte[] buffer = new byte[maxBytes + 1];
            int read = 0;

            while (read < buffer.Length && await stream.ReadAsync(buffer.AsMemory(read), cancellation) is > 0 and int count)
            {
                read += count;
            }

            if (ImageType(buffer.AsSpan(0, read), full) is { } type)
            {
                if (stream.Length <= maxImageBytes)
                {
                    return new FileContent { Path = Relative(root, full), Text = string.Empty, Image = await ReadImage(stream, buffer.AsMemory(0, read), type, knownVersion, cancellation) };
                }

                if (type != svgType)
                {
                    throw TooLarge();
                }
            }

            if (HoldsZero(buffer.AsSpan(0, read)))
            {
                throw new RequestException("This file is not a text or image file.");
            }

            bool truncated = read > maxBytes;
            return new FileContent { Path = Relative(root, full), Text = Encoding.UTF8.GetString(buffer, 0, Math.Min(read, maxBytes)), Truncated = truncated };
        }
        catch (UnauthorizedAccessException)
        {
            throw new RequestException($"Access to '{path}' is denied.");
        }
    }

    private bool HoldsZero(ReadOnlySpan<byte> start) => start[..Math.Min(start.Length, 8192)].Contains((byte)0);

    private RequestException TooLarge() => new($"This image is larger than {maxImageBytes / (1024 * 1024)} MB, which is too large to show.");

    private string? ImageType(ReadOnlySpan<byte> start, string path)
    {
        if (start.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        if (start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (start.StartsWith("GIF87a"u8) || start.StartsWith("GIF89a"u8))
        {
            return "image/gif";
        }

        if (start.Length >= 12 && start.StartsWith("RIFF"u8) && start[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        // Two letters alone could start a text, which does not have the four zero bytes a bitmap keeps free.
        if (start.Length >= 10 && start.StartsWith("BM"u8) && start[6..10].SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 0]))
        {
            return "image/bmp";
        }

        if (start.Length >= 6 && start.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0]) && start[4] > 0 && start[5] == 0)
        {
            return "image/x-icon";
        }

        return start.Length > 0 && path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && !HoldsZero(start) ? svgType : null;
    }

    private async Task<FileImage> ReadImage(Stream stream, ReadOnlyMemory<byte> start, string type, string? knownVersion, CancellationToken cancellation)
    {
        using MemoryStream whole = new();
        whole.Write(start.Span);
        byte[] chunk = new byte[81920];

        // The file may grow while it is read.
        while (await stream.ReadAsync(chunk, cancellation) is > 0 and int count)
        {
            whole.Write(chunk, 0, count);

            if (whole.Length > maxImageBytes)
            {
                throw TooLarge();
            }
        }

        ReadOnlyMemory<byte> data = whole.GetBuffer().AsMemory(0, (int)whole.Length);
        string version = Convert.ToHexString(SHA256.HashData(data.Span));
        // A plain null here would become empty bytes rather than none.
        return new FileImage { MediaType = type, Version = version, Size = data.Length, Data = version == knownVersion ? default(ReadOnlyMemory<byte>?) : data };
    }

    private void Walk(string root, string folder, bool showHidden, List<string> files, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        List<FileEntry> entries;

        try
        {
            entries = [.. new DirectoryInfo(Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar))).EnumerateFileSystemInfos()
                .Where(info => !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && !(info.Name == ".git" && info.Attributes.HasFlag(FileAttributes.Directory)))
                .Select(info => new FileEntry { Name = info.Name, Path = folder.Length == 0 ? info.Name : folder + "/" + info.Name, IsFolder = info.Attributes.HasFlag(FileAttributes.Directory) })];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (FileEntry entry in showHidden ? entries : hide.Apply(root, folder, entries))
        {
            if (entry.IsFolder)
            {
                Walk(root, entry.Path, showHidden, files, cancellation);
            }
            else
            {
                files.Add(entry.Path);
            }
        }
    }

    private bool IsBinary(string full)
    {
        using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        byte[] buffer = new byte[8192];
        return buffer.AsSpan(0, stream.Read(buffer)).Contains((byte)0);
    }

    private int Score(string path, string query)
    {
        if (query.Length == 0)
        {
            return 1;
        }

        int pathScore = Fuzzy(path, query);
        return pathScore == 0 ? 0 : pathScore + Fuzzy(path[(path.LastIndexOf('/') + 1)..], query) * 3;
    }

    private int Fuzzy(string text, string query)
    {
        int at = 0;
        int matched = 0;
        int run = 0;
        int score = 0;

        while (at < text.Length && matched < query.Length)
        {
            if (char.ToLowerInvariant(text[at]) == char.ToLowerInvariant(query[matched]))
            {
                run++;
                score += 1 + run;
                matched++;
            }
            else
            {
                run = 0;
            }

            at++;
        }

        return matched == query.Length ? score : 0;
    }

    private string Resolve(string root, string path, bool isolated)
    {
        string full = Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar)));

        if (!string.Equals(full, root, comparison) && !full.StartsWith(root + Path.DirectorySeparatorChar, comparison))
        {
            throw new RequestException("That path is outside the workspace folder.");
        }

        // The mount of an isolated workspace shows what the machine's own AI wrote, and a link it made would resolve on the host.
        if (isolated && HasLink(root, full))
        {
            throw new RequestException("That path goes through a symbolic link, which an isolated workspace does not follow.");
        }

        return full;
    }

    private bool HasLink(string root, string full)
    {
        string current = root;

        foreach (string part in Path.GetRelativePath(root, full).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);

            if (part != "." && new FileInfo(current).LinkTarget is not null)
            {
                return true;
            }
        }

        return false;
    }

    private string Relative(string root, string full) => Path.GetRelativePath(root, full) switch
    {
        "." => string.Empty,
        string relative => relative.Replace(Path.DirectorySeparatorChar, '/')
    };
}
