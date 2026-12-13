namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Publishes events with their senders named.
/// </summary>
/// <param name="events">Where the events go.</param>
/// <param name="names">How senders are named.</param>
internal sealed class NamedEventHub(IEventHub events, ISenderNames names) : IEventHub
{
    /// <inheritdoc />
    public IDisposable Subscribe(Action<RemoteEvent> handler) => events.Subscribe(handler);

    /// <inheritdoc />
    public void Publish(RemoteEvent remoteEvent) => events.Publish(names.Name(remoteEvent));
}
