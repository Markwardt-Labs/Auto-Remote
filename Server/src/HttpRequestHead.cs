namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The request line and headers of an HTTP request.
/// </summary>
internal sealed record HttpRequestHead
{
    /// <summary>
    /// Gets the method, such as <c>GET</c>.
    /// </summary>
    public required string Method { get; init; }

    /// <summary>
    /// Gets the requested path without its query.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the headers by name, which is compared without case.
    /// </summary>
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
}
