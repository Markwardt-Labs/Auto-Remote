namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The text of a box of several lines, which sets the lines that Enter starts a little apart, so they are told from the lines of wrapping. Drawing, selecting and moving the caret all go by the heights of the lines, so a line that ends in a new line is made taller by the space after it.
/// </summary>
public sealed class SpacedTextPresenter : TextPresenter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SpacedTextPresenter" /> class.
    /// </summary>
    public SpacedTextPresenter() => CaretBoundsChanged += (_, _) => ShortenCaret();

    private readonly double spacing = 6;

    /// <inheritdoc />
    protected override TextLayout CreateTextLayout()
    {
        TextLayout layout = base.CreateTextLayout();

        // The list is the layout's own array, which has no other way in.
        TextLine[] lines = (TextLine[])layout.TextLines;

        for (int index = 0; index < lines.Length; index++)
        {
            if (lines[index].NewLineLength > 0)
            {
                lines[index] = new SpacedTextLine(lines[index], spacing);
            }
        }

        return layout;
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        Size size = base.MeasureOverride(availableSize);

        // The height of the layout was added up before the space was.
        return size.WithHeight(size.Height + (spacing * TextLayout.TextLines.Count(line => line is SpacedTextLine)));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_caretBounds")]
    private static extern ref Rect CaretBounds(TextPresenter presenter);

    // The caret is made as high as its line, which would have it reach into the space after the line.
    private void ShortenCaret()
    {
        Rect caret = CaretBounds(this);
        double top = 0;

        foreach (TextLine line in TextLayout.TextLines)
        {
            if (Math.Abs(top - caret.Y) < 0.01)
            {
                if (line is SpacedTextLine)
                {
                    CaretBounds(this) = caret.WithHeight(line.Height - spacing);
                }

                return;
            }

            top += line.Height;
        }
    }
}
