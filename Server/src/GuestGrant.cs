namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a connection that is not the owner's reaches: by a guest key, an account or without either.
/// </summary>
/// <param name="KeyId">The identifier of the key or account.</param>
/// <param name="WorkspaceId">The one workspace it reaches.</param>
/// <param name="Label">The label of the key, the name of the account, or "Anonymous".</param>
/// <param name="Email">The email that commits of the guest\'s work are made with.</param>
/// <param name="Visitor">For access without an account, what tells the person apart from others; otherwise <see langword="null" />.</param>
/// <param name="Address">For access without an account, where the person connects from.</param>
internal sealed record GuestGrant(Guid KeyId, Guid WorkspaceId, string Label, string Email, string? Visitor = null, IPAddress? Address = null)
{
    /// <summary>
    /// Gets what names the session of an account that signed in, whose identifier <see cref="KeyId" /> then is, or <see langword="null" />.
    /// </summary>
    public string? Session { get; init; }

    /// <summary>
    /// Gets a value indicating whether someone without an account may report and comment.
    /// </summary>
    public bool CanWrite { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether this is an account that can be used.
    /// </summary>
    public bool IsAccount => Session is not null && Visitor is null;
}
