namespace Markwardt.AutoRemote;

/// <summary>
/// One edit of a text: a stretch of it replaced by another text. Positions count UTF-16 code units.
/// </summary>
public sealed record TextSplice
{
    /// <summary>
    /// Gets where the replaced stretch starts.
    /// </summary>
    public required int Start { get; init; }

    /// <summary>
    /// Gets how much is replaced.
    /// </summary>
    public required int Length { get; init; }

    /// <summary>
    /// Gets what takes its place.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Tells whether the replaced stretch lies within a text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true" /> when the splice can be applied to it.</returns>
    public bool Fits(string text) => Start >= 0 && Length >= 0 && (long)Start + Length <= text.Length;

    /// <summary>
    /// Makes the edit.
    /// </summary>
    /// <param name="text">The text the splice was made on.</param>
    /// <returns>The edited text.</returns>
    public string Apply(string text) => string.Concat(text.AsSpan(0, Start), Text, text.AsSpan(Start + Length));

    /// <summary>
    /// Restates the edit for a text that another edit of the same original was made to first. Nothing either of the two wrote is lost.
    /// </summary>
    /// <param name="first">The edit that was made first.</param>
    /// <returns>This edit, on the text the first one made.</returns>
    public TextSplice After(TextSplice first)
    {
        int end = Start + Length;
        int firstEnd = first.Start + first.Length;
        int shift = first.Text.Length - first.Length;

        if (end <= first.Start)
        {
            return this;
        }

        if (Start >= firstEnd)
        {
            return this with { Start = Start + shift };
        }

        int start = Math.Min(Start, first.Start);
        return new() { Start = start, Length = Math.Max(end, firstEnd) + shift - start, Text = Start < first.Start ? Text + first.Text : first.Text + Text };
    }
}
