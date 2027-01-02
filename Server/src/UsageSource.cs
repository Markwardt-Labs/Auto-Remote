namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Whose usage limits are meant: those of one account of a provider.
/// </summary>
/// <param name="Service">The provider.</param>
/// <param name="Account">The account, or <see langword="null" /> for the sign-in of the server's computer.</param>
internal readonly record struct UsageSource(AiService Service, string? Account = null)
{
    /// <summary>
    /// Gets the limits of the sign-in of the server's computer.
    /// </summary>
    /// <param name="service">The provider.</param>
    /// <returns>The source.</returns>
    public static implicit operator UsageSource(AiService service) => new(service);
}
