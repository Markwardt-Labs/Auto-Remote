namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Who does something in the tracker.
/// </summary>
/// <param name="Level">What they may do.</param>
/// <param name="Name">The name they go by.</param>
/// <param name="AccountId">The account they signed in to, or <see langword="null" />.</param>
/// <param name="Visitor">For one without an account, what tells them apart from others.</param>
/// <param name="Address">For one without an account, where they connect from.</param>
internal sealed record BoardActor(GuestLevel Level, string Name, Guid? AccountId = null, string? Visitor = null, IPAddress? Address = null)
{
    /// <summary>
    /// Gets what the tracker stores to know them again.
    /// </summary>
    public string Identity => Visitor is not null ? $"v:{Visitor}" : AccountId is { } account ? $"a:{account:N}" : "owner";
}
