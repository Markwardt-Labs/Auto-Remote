namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What a change of the Ollama service came to.
/// </summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Message">The reason for an outcome that is not <see cref="RootOutcome.Done" />, or <see langword="null" />.</param>
internal sealed record RootResult(RootOutcome Outcome, string? Message = null);
