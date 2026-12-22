namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Whoever a request of the tracker comes from.
/// </summary>
/// <param name="Level">What they may do.</param>
/// <param name="Name">The name they go by.</param>
/// <param name="KeyId">The guest key they connected with, or <see langword="null" />.</param>
/// <param name="Visitor">For public access, what tells them apart from others.</param>
/// <param name="Address">For public access, where they connect from, which limits how much they may write.</param>
internal sealed record BoardActor(GuestLevel Level, string Name, Guid? KeyId = null, string? Visitor = null, IPAddress? Address = null)
{
    /// <summary>
    /// Gets what they are known by in what is stored.
    /// </summary>
    public string Identity => Visitor is not null ? $"v:{Visitor}" : KeyId is { } key ? $"k:{key:N}" : "owner";
}
