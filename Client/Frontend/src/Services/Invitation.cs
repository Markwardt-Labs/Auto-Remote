namespace Markwardt.AutoRemote.Client;

/// <summary>
/// What an owner hands to a guest: the address of the server and the guest key, written as one text of the form <c>arguest://host:port/key</c> or as a link that opens the web client.
/// </summary>
/// <param name="Host">The server's host name or address.</param>
/// <param name="Port">The server's TCP port.</param>
/// <param name="Key">The guest key.</param>
internal sealed record Invitation(string Host, int Port, string Key)
{
    /// <summary>
    /// Gets the link that opens the web client at the workspace with the key, which stands after the # so that it is never sent with the request for the page.
    /// </summary>
    /// <param name="linkName">The link name of the workspace the key opens.</param>
    /// <returns>The link.</returns>
    public string LinkTo(string? linkName) => $"https://{Bracketed}{(Port == 443 ? string.Empty : $":{Port}")}/{linkName}#{Key}";

    private string Bracketed => Host.Contains(':') && !Host.StartsWith('[') ? $"[{Host}]" : Host;

    /// <summary>
    /// Reads an invitation or a link.
    /// </summary>
    /// <param name="text">The text the guest pasted.</param>
    /// <returns>The invitation, or <see langword="null" /> when the text is not one.</returns>
    public static Invitation? Parse(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? address) || address.Scheme is not ("arguest" or "https") || address.Host.Length == 0 || address.Port is < 1 or > 65535)
        {
            return null;
        }

        string key = address.Scheme == "https" ? address.Fragment.TrimStart('#') : address.AbsolutePath.Trim('/');
        return key.StartsWith("ar1.", StringComparison.Ordinal) ? new Invitation(address.Host, address.Port, key) : null;
    }

    /// <inheritdoc />
    public override string ToString() => $"arguest://{Bracketed}:{Port}/{Key}";
}
