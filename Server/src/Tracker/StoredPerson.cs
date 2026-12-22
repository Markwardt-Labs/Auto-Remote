namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Someone as the tracker keeps them.
/// </summary>
/// <param name="Identity">What they are known by, as <see cref="BoardActor.Identity" />.</param>
/// <param name="Name">The name they went by then.</param>
internal sealed record StoredPerson(string Identity, string Name);
