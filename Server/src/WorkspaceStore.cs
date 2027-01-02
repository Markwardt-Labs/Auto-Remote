namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Persists workspaces and the files attached to their prompts on disk.
/// </summary>
internal interface IWorkspaceStore
{
    /// <summary>
    /// Points the store at its files.
    /// </summary>
    /// <param name="path">The workspaces file; attachments are kept in an <c>attachments</c> folder beside it.</param>
    void Open(string path);

    /// <summary>
    /// Reads the stored groups and workspaces.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The catalog, empty if nothing was stored yet.</returns>
    /// <exception cref="InvalidDataException">The workspaces file is not valid.</exception>
    Task<StoredCatalog> Load(CancellationToken cancellation);

    /// <summary>
    /// Replaces the stored groups and workspaces.
    /// </summary>
    /// <param name="catalog">The catalog to store.</param>
    /// <param name="cancellation">Cancels the write.</param>
    Task Save(StoredCatalog catalog, CancellationToken cancellation);

    /// <summary>
    /// Stores a file attached to a prompt in the workspace's attachments folder beside the workspaces file.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The file name; any folders in it are dropped.</param>
    /// <param name="data">The file content.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The full path of the stored file.</returns>
    Task<string> SaveAttachment(Guid id, string name, ReadOnlyMemory<byte> data, CancellationToken cancellation);

    /// <summary>
    /// Gets where a workspace's attachments are stored; the folder only exists once something was attached.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>The full path of the folder.</returns>
    string AttachmentsFolder(Guid id);

    /// <summary>
    /// Sets when some of a workspace's attachments count as written, which is what tells how long one no work needs yet is kept.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="names">The file names as stored; those that are not there are passed over.</param>
    /// <param name="written">The time, in UTC.</param>
    void StampAttachments(Guid id, IReadOnlyList<string> names, DateTime written);

    /// <summary>
    /// Deletes a workspace's attachments.
    /// </summary>
    /// <param name="id">The workspace.</param>
    void DeleteAttachments(Guid id);

    /// <summary>
    /// Reads the chat of a workspace, which Auto Remote keeps itself beside the workspaces file.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The messages, oldest first, or <see langword="null" /> when the workspace has no chat record yet.</returns>
    Task<IReadOnlyList<ChatMessage>?> LoadMessages(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Adds a message to the end of a workspace's chat, making the record when there is none.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="message">The message.</param>
    /// <param name="cancellation">Cancels the write.</param>
    Task AppendMessage(Guid id, ChatMessage message, CancellationToken cancellation);

    /// <summary>
    /// Replaces a workspace's whole chat.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="messages">The messages, oldest first.</param>
    /// <param name="cancellation">Cancels the write.</param>
    Task SaveMessages(Guid id, IReadOnlyList<ChatMessage> messages, CancellationToken cancellation);

    /// <summary>
    /// Removes the messages of every chat that are older than a time. A chat that loses all of them stays as an empty one, so it is not filled again from what its AI remembers.
    /// </summary>
    /// <param name="before">The time.</param>
    /// <param name="cancellation">Cancels the removal.</param>
    Task PurgeMessages(DateTimeOffset before, CancellationToken cancellation);

    /// <summary>
    /// Deletes a workspace's chat.
    /// </summary>
    /// <param name="id">The workspace.</param>
    void DeleteMessages(Guid id);

    /// <summary>
    /// Reads the chat inputs saved in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The saved inputs in the order they were stored, empty when there are none.</returns>
    Task<IReadOnlyList<SavedInput>> LoadInputs(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Replaces the chat inputs saved in a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="inputs">The saved inputs.</param>
    /// <param name="cancellation">Cancels the write.</param>
    Task SaveInputs(Guid id, IReadOnlyList<SavedInput> inputs, CancellationToken cancellation);

    /// <summary>
    /// Deletes the chat inputs saved in a workspace.
    /// </summary>
    /// <param name="id">The workspace.</param>
    void DeleteInputs(Guid id);

    /// <summary>
    /// Reads the errors recorded for a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The errors in the order they were stored, empty when there are none.</returns>
    Task<IReadOnlyList<ErrorEntry>> LoadErrors(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Replaces the errors recorded for a workspace.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="errors">The errors.</param>
    /// <param name="cancellation">Cancels the write.</param>
    Task SaveErrors(Guid id, IReadOnlyList<ErrorEntry> errors, CancellationToken cancellation);

    /// <summary>
    /// Deletes the errors recorded for a workspace.
    /// </summary>
    /// <param name="id">The workspace.</param>
    void DeleteErrors(Guid id);
}

/// <inheritdoc />
internal sealed class WorkspaceStore : IWorkspaceStore
{
    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceStore" /> class.
    /// </summary>
    /// <param name="maxMessages">The most messages a workspace's chat keeps; the oldest are purged beyond it.</param>
    /// <param name="maxBytes">The most bytes a workspace's chat file keeps; the oldest messages are purged beyond it.</param>
    public WorkspaceStore(int maxMessages = 5000, long maxBytes = 16 * 1024 * 1024)
    {
        this.maxMessages = maxMessages;
        this.maxBytes = maxBytes;
        file = new StoredFile([UpgradeToTwo, UpgradeToThree, UpgradeToFour, UpgradeToFive, UpgradeToSix]);
    }

    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly JsonSerializerOptions lines = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly SemaphoreSlim gate = new(1, 1);

    private readonly SemaphoreSlim chats = new(1, 1);

    private readonly SemaphoreSlim inputGate = new(1, 1);

    private readonly SemaphoreSlim errorGate = new(1, 1);

    private readonly ConcurrentDictionary<Guid, int> counts = new();

    // The chats read last, parsed, so that opening one and scrolling up in it does not read its whole file each time.
    private readonly Dictionary<Guid, Parsed> parsed = [];

    private readonly int keptChats = 8;

    private long reads;

    private readonly int maxMessages;

    private readonly long maxBytes;

    private readonly IStoredFile file;

    private string path = "workspaces.json";

    /// <inheritdoc />
    public void Open(string path) => this.path = Path.GetFullPath(path);

    /// <inheritdoc />
    public async Task<StoredCatalog> Load(CancellationToken cancellation)
    {
        if (!File.Exists(path))
        {
            return new StoredCatalog();
        }

        JsonObject? content = await file.Read(path, cancellation);

        try
        {
            return content?.Deserialize<StoredCatalog>(options) ?? new StoredCatalog();
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Workspaces file '{path}' is invalid: {exception.Message}", exception);
        }
    }

    /// <inheritdoc />
    public async Task Save(StoredCatalog catalog, CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);

        try
        {
            await file.Write(path, JsonSerializer.SerializeToNode(catalog, options)!.AsObject(), cancellation);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<string> SaveAttachment(Guid id, string name, ReadOnlyMemory<byte> data, CancellationToken cancellation)
    {
        string clean = string.Concat(name.Split(['/', '\\']).Last().Where(character => !Path.GetInvalidFileNameChars().Contains(character)));
        string folder = AttachmentsFolder(id);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"{Guid.NewGuid():N}"[..8] + "-" + (clean.Length == 0 ? "file" : clean));
        await File.WriteAllBytesAsync(file, data, cancellation);
        return file;
    }

    /// <inheritdoc />
    public string AttachmentsFolder(Guid id) => Path.Combine(Path.GetDirectoryName(path)!, "attachments", id.ToString("N"));

    /// <inheritdoc />
    public void StampAttachments(Guid id, IReadOnlyList<string> names, DateTime written)
    {
        foreach (string file in names.Select(name => Path.Combine(AttachmentsFolder(id), name)).Where(File.Exists))
        {
            try
            {
                File.SetLastWriteTimeUtc(file, written);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <inheritdoc />
    public void DeleteAttachments(Guid id)
    {
        if (Directory.Exists(AttachmentsFolder(id)))
        {
            Directory.Delete(AttachmentsFolder(id), true);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChatMessage>?> LoadMessages(Guid id, CancellationToken cancellation)
    {
        await chats.WaitAsync(cancellation);

        try
        {
            FileInfo chat = new(ChatPath(id));

            if (!chat.Exists)
            {
                return null;
            }

            if (parsed.TryGetValue(id, out Parsed? known) && known.Matches(chat))
            {
                known.Read = ++reads;
                return [.. known.Messages];
            }

            List<ChatMessage> messages = [];

            foreach (string line in await File.ReadAllLinesAsync(ChatPath(id), cancellation))
            {
                try
                {
                    if (line.Length > 0 && JsonSerializer.Deserialize<ChatMessage>(line, options) is { } message)
                    {
                        messages.Add(message);
                    }
                }
                catch (JsonException)
                {
                }
            }

            parsed[id] = new Parsed(messages) { Length = chat.Length, Written = chat.LastWriteTimeUtc, Read = ++reads };

            if (parsed.Count > keptChats)
            {
                parsed.Remove(parsed.MinBy(pair => pair.Value.Read).Key);
            }

            return [.. messages];
        }
        finally
        {
            chats.Release();
        }
    }

    /// <inheritdoc />
    public async Task AppendMessage(Guid id, ChatMessage message, CancellationToken cancellation)
    {
        await chats.WaitAsync(cancellation);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ChatPath(id))!);
            int before = counts.TryGetValue(id, out int known) ? known : File.Exists(ChatPath(id)) ? File.ReadLines(ChatPath(id)).Count() : 0;
            Parsed? current = parsed.TryGetValue(id, out Parsed? held) && held.Matches(new FileInfo(ChatPath(id))) ? held : null;
            // Dropped until the message is written, so a write that fails part way leaves the file to be read again.
            parsed.Remove(id);
            await File.AppendAllTextAsync(ChatPath(id), JsonSerializer.Serialize(message, lines) + "\n", cancellation);
            counts[id] = before + 1;

            if (current is not null)
            {
                FileInfo chat = new(ChatPath(id));
                current.Messages.Add(message);
                (current.Length, current.Written) = (chat.Length, chat.LastWriteTimeUtc);
                parsed[id] = current;
            }

            if (before + 1 > maxMessages + maxMessages / 5 || new FileInfo(ChatPath(id)).Length > maxBytes + maxBytes / 5)
            {
                await Rewrite(id, await File.ReadAllLinesAsync(ChatPath(id), cancellation), cancellation);
            }
        }
        finally
        {
            chats.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveMessages(Guid id, IReadOnlyList<ChatMessage> messages, CancellationToken cancellation)
    {
        await chats.WaitAsync(cancellation);

        try
        {
            await Rewrite(id, [.. messages.Select(message => JsonSerializer.Serialize(message, lines))], cancellation);
        }
        finally
        {
            chats.Release();
        }
    }

    /// <inheritdoc />
    public async Task PurgeMessages(DateTimeOffset before, CancellationToken cancellation)
    {
        string folder = Path.GetDirectoryName(ChatPath(Guid.Empty))!;

        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(folder, "*.jsonl"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out Guid id))
            {
                continue;
            }

            await chats.WaitAsync(cancellation);

            try
            {
                if (!File.Exists(file))
                {
                    continue;
                }

                string[] all = await File.ReadAllLinesAsync(file, cancellation);
                string[] left = [.. all.Where(line => !IsOlder(line, before))];

                if (left.Length < all.Length)
                {
                    await Rewrite(id, left, cancellation);
                }
            }
            finally
            {
                chats.Release();
            }
        }
    }

    /// <inheritdoc />
    public void DeleteMessages(Guid id)
    {
        counts.TryRemove(id, out _);
        chats.Wait();

        try
        {
            parsed.Remove(id);
        }
        finally
        {
            chats.Release();
        }

        if (File.Exists(ChatPath(id)))
        {
            File.Delete(ChatPath(id));
        }
    }

    // A line that cannot be read says nothing about its age and is dropped with the old ones.
    private bool IsOlder(string line, DateTimeOffset before)
    {
        try
        {
            return line.Length == 0 || JsonSerializer.Deserialize<ChatMessage>(line, options) is not { } message || message.Time < before;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private async Task Rewrite(Guid id, IReadOnlyList<string> all, CancellationToken cancellation)
    {
        bool[] dropped = new bool[all.Count];
        int count = all.Count;
        long size = all.Sum(line => Encoding.UTF8.GetByteCount(line) + 1L);

        foreach (bool work in (bool[])[true, false])
        {
            for (int index = 0; index < all.Count && count > 1 && (count > maxMessages || size > maxBytes); index++)
            {
                if (!dropped[index] && (!work || all[index].Contains("\"isWork\":true", StringComparison.Ordinal)))
                {
                    dropped[index] = true;
                    count--;
                    size -= Encoding.UTF8.GetByteCount(all[index]) + 1;
                }
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(ChatPath(id))!);
        string temporary = ChatPath(id) + ".tmp";
        await File.WriteAllLinesAsync(temporary, all.Where((_, index) => !dropped[index]), cancellation);
        parsed.Remove(id);
        File.Move(temporary, ChatPath(id), true);
        counts[id] = count;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SavedInput>> LoadInputs(Guid id, CancellationToken cancellation)
    {
        await inputGate.WaitAsync(cancellation);

        try
        {
            if (!File.Exists(InputsPath(id)))
            {
                return [];
            }

            try
            {
                return JsonSerializer.Deserialize<List<SavedInput>>(await File.ReadAllTextAsync(InputsPath(id), cancellation), lines) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }
        finally
        {
            inputGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveInputs(Guid id, IReadOnlyList<SavedInput> inputs, CancellationToken cancellation)
    {
        await inputGate.WaitAsync(cancellation);

        try
        {
            if (inputs.Count == 0)
            {
                if (File.Exists(InputsPath(id)))
                {
                    File.Delete(InputsPath(id));
                }

                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(InputsPath(id))!);
            string temporary = InputsPath(id) + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(inputs, lines), cancellation);
            File.Move(temporary, InputsPath(id), true);
        }
        finally
        {
            inputGate.Release();
        }
    }

    /// <inheritdoc />
    public void DeleteInputs(Guid id)
    {
        if (File.Exists(InputsPath(id)))
        {
            File.Delete(InputsPath(id));
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ErrorEntry>> LoadErrors(Guid id, CancellationToken cancellation)
    {
        await errorGate.WaitAsync(cancellation);

        try
        {
            if (!File.Exists(ErrorsPath(id)))
            {
                return [];
            }

            try
            {
                return JsonSerializer.Deserialize<List<ErrorEntry>>(await File.ReadAllTextAsync(ErrorsPath(id), cancellation), lines) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }
        finally
        {
            errorGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveErrors(Guid id, IReadOnlyList<ErrorEntry> errors, CancellationToken cancellation)
    {
        await errorGate.WaitAsync(cancellation);

        try
        {
            if (errors.Count == 0)
            {
                if (File.Exists(ErrorsPath(id)))
                {
                    File.Delete(ErrorsPath(id));
                }

                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ErrorsPath(id))!);
            string temporary = ErrorsPath(id) + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(errors, lines), cancellation);
            File.Move(temporary, ErrorsPath(id), true);
        }
        finally
        {
            errorGate.Release();
        }
    }

    /// <inheritdoc />
    public void DeleteErrors(Guid id)
    {
        if (File.Exists(ErrorsPath(id)))
        {
            File.Delete(ErrorsPath(id));
        }
    }

    private string ErrorsPath(Guid id) => Path.Combine(Path.GetDirectoryName(path)!, "errors", id.ToString("N") + ".json");

    private string InputsPath(Guid id) => Path.Combine(Path.GetDirectoryName(path)!, "inputs", id.ToString("N") + ".json");

    private string ChatPath(Guid id) => Path.Combine(Path.GetDirectoryName(path)!, "chats", id.ToString("N") + ".jsonl");

    private void UpgradeToTwo(JsonObject content)
    {
        foreach (JsonObject workspace in (content["workspaces"] as JsonArray ?? []).OfType<JsonObject>())
        {
            workspace.Remove("model");
            workspace.Remove("effort");

            if (workspace["service"]?.GetValue<string>() == "OpenCode")
            {
                workspace["service"] = "Local";
            }
        }
    }

    private void UpgradeToThree(JsonObject content)
    {
        foreach (JsonObject workspace in (content["workspaces"] as JsonArray ?? []).OfType<JsonObject>())
        {
            string? session = workspace["aiSessionId"]?.GetValue<string>();
            bool usable = session is { Length: 32 } && !session.Contains('-', StringComparison.Ordinal);
            workspace.Remove("aiSessionId");
            workspace["sessionId"] = usable ? session : null;

            if (usable)
            {
                workspace.Remove("folder");
                workspace.Remove("service");
                workspace["adopt"] = true;
            }
        }
    }

    // A review or expand prompt of its own becomes a saved prompt, which takes the place of the one of that name from the environment, so the workspace offers what it did.
    private void UpgradeToFour(JsonObject content)
    {
        foreach (JsonObject workspace in (content["workspaces"] as JsonArray ?? []).OfType<JsonObject>())
        {
            JsonArray own = [];
            JsonArray disabled = [];

            foreach ((string field, SavedPrompt replaced) in new[] { ("reviewPrompt", SavedPrompt.DefaultReview), ("expandPrompt", SavedPrompt.DefaultExpand) })
            {
                string? prompt = workspace[field] is JsonValue value && value.TryGetValue(out string? text) ? text?.Trim() : null;
                workspace.Remove(field);

                if (!string.IsNullOrEmpty(prompt))
                {
                    own.Add(new JsonObject { ["id"] = Guid.NewGuid(), ["name"] = replaced.Name, ["prompt"] = prompt });
                    disabled.Add(replaced.Id);
                }
            }

            if (own.Count > 0)
            {
                workspace["savedPrompts"] = own;
                workspace["disabledPrompts"] = disabled;
            }
        }
    }

    // The managed tracking mode was saved as Simple.
    private void UpgradeToFive(JsonObject content)
    {
        foreach (JsonObject workspace in (content["workspaces"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (workspace["tracking"]?.GetValue<string>() == "Simple")
            {
                workspace["tracking"] = "Managed";
            }
        }
    }

    // Tracking became on or off, and the changes of the tracker became ordinary side sessions.
    private void UpgradeToSix(JsonObject content)
    {
        List<JsonObject> workspaces = [.. (content["workspaces"] as JsonArray ?? []).OfType<JsonObject>()];

        foreach (JsonObject workspace in workspaces)
        {
            workspace["isTracked"] = Text(workspace["tracking"]) != "None";

            foreach (string name in new[] { "tracking", "autoMerge", "credit", "cycles" })
            {
                workspace.Remove(name);
            }

            if (workspace["side"] is JsonObject side)
            {
                if (Text(side["title"]) is { } title)
                {
                    side["name"] = ChangeName(title, side, [.. workspaces.Select(other => other["side"]).OfType<JsonObject>().Where(other => other != side && Text(other["parentId"]) == Text(side["parentId"])).Select(other => Text(other["name"]) ?? string.Empty)]);

                    // Without a task that was never sent, the error was about merging.
                    if (side["unsentTask"] is null)
                    {
                        side.Remove("error");
                    }
                }

                foreach (string name in new[] { "title", "isComplete", "isMerging", "isClosed", "autoComplete", "autoCompleteByOwner", "completionDue", "autoMerge", "cycleId", "mergeTarget" })
                {
                    side.Remove(name);
                }

                (side["integration"] as JsonObject)?.Remove("senders");
            }
        }
    }

    private string ChangeName(string title, JsonObject side, IReadOnlyList<string> taken)
    {
        int limit = 60;
        string name = Fit(string.Concat(title.Select(character => char.IsControl(character) ? ' ' : character)).Trim(), limit);

        if (name.Length == 0 || name.Equals("main", StringComparison.OrdinalIgnoreCase))
        {
            return Text(side["name"]) ?? string.Empty;
        }

        string free = name;

        for (int number = 2; taken.Contains(free, StringComparer.OrdinalIgnoreCase); number++)
        {
            string suffix = $" ({number})";
            free = Fit(name, limit - suffix.Length) + suffix;
        }

        return free;
    }

    private string Fit(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)].TrimEnd();

    private string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private sealed class Parsed(List<ChatMessage> messages)
    {
        public List<ChatMessage> Messages { get; } = messages;

        public required long Length { get; set; }

        public required DateTime Written { get; set; }

        public required long Read { get; set; }

        public bool Matches(FileInfo chat) => chat.Exists && chat.Length == Length && chat.LastWriteTimeUtc == Written;
    }
}
