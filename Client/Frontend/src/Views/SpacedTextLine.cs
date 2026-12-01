namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A line of text with empty space after it: everything is the line it stands for, which is only higher.
/// </summary>
/// <param name="line">The line.</param>
/// <param name="space">The height of the space after it.</param>
internal sealed class SpacedTextLine(TextLine line, double space) : TextLine
{
    /// <inheritdoc />
    public override IReadOnlyList<TextRun> TextRuns => line.TextRuns;

    /// <inheritdoc />
    public override int FirstTextSourceIndex => line.FirstTextSourceIndex;

    /// <inheritdoc />
    public override int Length => line.Length;

    /// <inheritdoc />
    public override TextLineBreak? TextLineBreak => line.TextLineBreak;

    /// <inheritdoc />
    public override double Baseline => line.Baseline;

    /// <inheritdoc />
    public override double Extent => line.Extent;

    /// <inheritdoc />
    public override bool HasCollapsed => line.HasCollapsed;

    /// <inheritdoc />
    public override bool HasOverflowed => line.HasOverflowed;

    /// <inheritdoc />
    public override double Height => line.Height + space;

    /// <inheritdoc />
    public override int NewLineLength => line.NewLineLength;

    /// <inheritdoc />
    public override double OverhangAfter => line.OverhangAfter;

    /// <inheritdoc />
    public override double OverhangLeading => line.OverhangLeading;

    /// <inheritdoc />
    public override double OverhangTrailing => line.OverhangTrailing;

    /// <inheritdoc />
    public override double Start => line.Start;

    /// <inheritdoc />
    public override int TrailingWhitespaceLength => line.TrailingWhitespaceLength;

    /// <inheritdoc />
    public override double Width => line.Width;

    /// <inheritdoc />
    public override double WidthIncludingTrailingWhitespace => line.WidthIncludingTrailingWhitespace;

    /// <inheritdoc />
    public override void Draw(DrawingContext drawingContext, Point lineOrigin) => line.Draw(drawingContext, lineOrigin);

    /// <inheritdoc />
    public override TextLine Collapse(params TextCollapsingProperties?[] collapsingPropertiesList) => new SpacedTextLine(line.Collapse(collapsingPropertiesList), space);

    /// <inheritdoc />
    public override void Justify(JustificationProperties justificationProperties) => line.Justify(justificationProperties);

    /// <inheritdoc />
    public override CharacterHit GetCharacterHitFromDistance(double distance) => line.GetCharacterHitFromDistance(distance);

    /// <inheritdoc />
    public override double GetDistanceFromCharacterHit(CharacterHit characterHit) => line.GetDistanceFromCharacterHit(characterHit);

    /// <inheritdoc />
    public override CharacterHit GetNextCaretCharacterHit(CharacterHit characterHit) => line.GetNextCaretCharacterHit(characterHit);

    /// <inheritdoc />
    public override CharacterHit GetPreviousCaretCharacterHit(CharacterHit characterHit) => line.GetPreviousCaretCharacterHit(characterHit);

    /// <inheritdoc />
    public override CharacterHit GetBackspaceCaretCharacterHit(CharacterHit characterHit) => line.GetBackspaceCaretCharacterHit(characterHit);

    /// <inheritdoc />
    public override IReadOnlyList<TextBounds> GetTextBounds(int firstTextSourceCharacterIndex, int textLength) => line.GetTextBounds(firstTextSourceCharacterIndex, textLength);

    /// <inheritdoc />
    public override void Dispose() => line.Dispose();
}
