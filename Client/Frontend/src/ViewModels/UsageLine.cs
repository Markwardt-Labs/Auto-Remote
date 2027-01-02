namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One usage window of an AI service as the usage panel shows it.
/// </summary>
internal sealed record UsageLine
{
    /// <summary>
    /// Gets what the line is called: the name the service gives the window, or the models it is for when it is their only one.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether the window is for some models only.
    /// </summary>
    public required bool IsScoped { get; init; }

    /// <summary>
    /// Gets how much of the window is used, from 0 to 100, which the bar is filled to.
    /// </summary>
    public required double Used { get; init; }

    /// <summary>
    /// Gets how much of the window is used as text.
    /// </summary>
    public required string Percent { get; init; }

    /// <summary>
    /// Gets a value indicating whether so much is used that the bar warns of it.
    /// </summary>
    public required bool IsHigh { get; init; }

    /// <summary>
    /// Gets how far through its time the window is, from 0 to 100, which the bar is marked at, or <see langword="null" /> when unknown.
    /// </summary>
    public required int? Passed { get; init; }

    /// <summary>
    /// Gets what the bar says, in words.
    /// </summary>
    public required string Said { get; init; }

    /// <summary>
    /// Gets how long it is until the window resets, or an empty text when unknown.
    /// </summary>
    public required string Left { get; init; }

    /// <summary>
    /// Gets when the window resets as text, or <see langword="null" /> when unknown.
    /// </summary>
    public required string? Reset { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="Reset" /> is shown under the line.
    /// </summary>
    public required bool IsRevealed { get; init; }

    /// <summary>
    /// Gets the command that shows <see cref="Reset" /> under the line, or hides it again.
    /// </summary>
    public required ICommand Reveal { get; init; }
}
