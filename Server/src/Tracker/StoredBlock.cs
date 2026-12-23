namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Someone without an account who was stopped from writing, as it is kept on disk.
/// </summary>
/// <param name="Id">The identifier.</param>
/// <param name="Identity">What they are known by, as <see cref="BoardActor.Identity" />.</param>
/// <param name="Address">Where they wrote from, which is stopped too, or <see langword="null" /> when it is not known.</param>
/// <param name="Time">When they were blocked.</param>
internal sealed record StoredBlock(Guid Id, string Identity, string? Address, DateTimeOffset Time);
