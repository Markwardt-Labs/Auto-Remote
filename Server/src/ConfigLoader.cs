namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Reads and validates the server's JSON config file.
/// </summary>
internal interface IConfigLoader
{
    /// <summary>
    /// Loads the config file at the given path.
    /// </summary>
    /// <param name="path">The path of the JSON config file.</param>
    /// <param name="cancellation">Cancels the load.</param>
    /// <returns>The validated config.</returns>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidDataException">The file is not valid JSON, or a setting is missing or out of range.</exception>
    Task<ServerConfig> Load(string path, CancellationToken cancellation);
}

/// <inheritdoc />
internal sealed class ConfigLoader : IConfigLoader
{
    private readonly JsonSerializerOptions options = new() { PropertyNameCaseInsensitive = true };

    /// <inheritdoc />
    public async Task<ServerConfig> Load(string path, CancellationToken cancellation)
    {
        ServerConfig? config;

        try
        {
            await using FileStream stream = File.OpenRead(path);
            config = await JsonSerializer.DeserializeAsync<ServerConfig>(stream, options, cancellation);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Config file '{path}' is invalid: {exception.Message}", exception);
        }

        if (config is null)
        {
            throw new InvalidDataException($"Config file '{path}' is empty.");
        }

        if (config.Port is < 1 or > 65535)
        {
            throw new InvalidDataException("Config 'port' must be between 1 and 65535.");
        }

        if (config.HistoryDays < 1)
        {
            throw new InvalidDataException("Config 'historyDays' must be at least 1.");
        }

        if (string.IsNullOrEmpty(config.Key))
        {
            throw new InvalidDataException("Config 'key' must not be empty.");
        }

        if (config.LocalUsers is { } users && users.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException("Config 'localUsers' must not contain an empty name.");
        }

        if (!Directory.Exists(config.DefaultFolder))
        {
            throw new InvalidDataException($"Config 'defaultFolder' '{config.DefaultFolder}' is not an existing folder.");
        }

        return string.IsNullOrWhiteSpace(config.PublicAddress) ? config with { PublicAddress = null } : config with { PublicAddress = HostAndPort(config.PublicAddress.Trim(), config.Port) };
    }

    private string HostAndPort(string address, int port)
    {
        string secure = "https://";
        bool web = address.StartsWith(secure, StringComparison.OrdinalIgnoreCase);
        string bare = (web ? address[secure.Length..] : address).TrimEnd('/');

        // A scheme of its own, so that a port that was not written is told apart from one that was.
        if (!Uri.TryCreate($"autoremote://{bare}", UriKind.Absolute, out Uri? parsed) || parsed.Host.Length == 0 || parsed.UserInfo.Length > 0 || parsed.PathAndQuery.Trim('/').Length > 0 || parsed.Fragment.Length > 0 || parsed.Port == 0)
        {
            throw new InvalidDataException("Config 'publicAddress' must be a host or host:port.");
        }

        return $"{parsed.Host}:{(parsed.Port > 0 ? parsed.Port : web ? 443 : port)}";
    }
}
