namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Remembers the servers the client keeps connections to and which one it showed last.
/// </summary>
internal interface ISettingsStore
{
    /// <summary>
    /// Reads the saved servers. A file written when the client knew a single server is read as a list of that one server.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The settings, with no servers if none were saved or the file is unreadable.</returns>
    Task<ClientSettings> Load(CancellationToken cancellation);

    /// <summary>
    /// Saves the servers and which one shows.
    /// </summary>
    /// <param name="settings">The settings to remember.</param>
    /// <param name="cancellation">Cancels the write.</param>
    Task Save(ClientSettings settings, CancellationToken cancellation);

    /// <summary>
    /// Reads when the downloads of an update were completed, which is how a client that its own update restarted knows that its server is probably still restarting.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The time in UTC, or <see langword="null" /> if no update is waiting for its server.</returns>
    Task<DateTime?> LoadUpdateStart(CancellationToken cancellation);

    /// <summary>
    /// Remembers when the downloads of an update were completed, or forgets it.
    /// </summary>
    /// <param name="start">The time in UTC, or <see langword="null" /> once the server answers again or the wait is over.</param>
    /// <param name="cancellation">Cancels the write.</param>
    Task SaveUpdateStart(DateTime? start, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class SettingsStore(string path) : ISettingsStore
{
    private readonly JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <inheritdoc />
    public async Task<ClientSettings> Load(CancellationToken cancellation)
    {
        if (!File.Exists(path))
        {
            return new ClientSettings();
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellation));

            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("host", out _))
            {
                ConnectionSettings? legacy = document.RootElement.Deserialize<ConnectionSettings>(options);

                if (legacy is null)
                {
                    return new ClientSettings();
                }

                SavedServer kept = new() { Id = new Guid(MD5.HashData(Encoding.UTF8.GetBytes($"{legacy.Host}:{legacy.Port}"))), Name = legacy.Local ? "Local Server" : legacy.Host, Connection = legacy };
                return new ClientSettings { Servers = [kept], Selected = kept.Id };
            }

            return document.RootElement.Deserialize<ClientSettings>(options) ?? new ClientSettings();
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            return new ClientSettings();
        }
    }

    /// <inheritdoc />
    public async Task Save(ClientSettings settings, CancellationToken cancellation)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(settings, options), cancellation);
    }

    /// <inheritdoc />
    public async Task<DateTime?> LoadUpdateStart(CancellationToken cancellation)
    {
        string file = path + ".update";

        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            return DateTime.TryParse(await File.ReadAllTextAsync(file, cancellation), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime start) ? start : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task SaveUpdateStart(DateTime? start, CancellationToken cancellation)
    {
        string file = path + ".update";

        if (start is not { } time)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        await File.WriteAllTextAsync(file, time.ToString("O", CultureInfo.InvariantCulture), cancellation);
    }
}
