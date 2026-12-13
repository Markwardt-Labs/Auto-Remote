namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A settings field of a label and its control: beside each other where there is room, so that the labels line up and a setting takes one line, and the control below the label on a narrow screen.
/// </summary>
public sealed class FieldRow : Panel
{
    private readonly double labelWidth = 190;

    private readonly double besideWidth = 440;

    private readonly double columnGap = 12;

    private readonly double lineGap = 4;

    private bool IsBeside(double width) => width >= besideWidth;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2)
        {
            return base.MeasureOverride(availableSize);
        }

        Control label = Children[0];
        Control field = Children[1];
        double width = double.IsPositiveInfinity(availableSize.Width) ? besideWidth : availableSize.Width;

        if (IsBeside(width))
        {
            label.Measure(new Size(labelWidth, availableSize.Height));
            field.Measure(new Size(width - labelWidth - columnGap, availableSize.Height));
            return new Size(width, Math.Max(label.DesiredSize.Height, field.DesiredSize.Height));
        }

        label.Measure(new Size(width, availableSize.Height));
        field.Measure(new Size(width, availableSize.Height));
        return new Size(width, label.DesiredSize.Height + field.DesiredSize.Height + (label.IsVisible && field.IsVisible ? lineGap : 0));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 2)
        {
            return base.ArrangeOverride(finalSize);
        }

        Control label = Children[0];
        Control field = Children[1];

        if (IsBeside(finalSize.Width))
        {
            label.Arrange(new Rect(0, 0, labelWidth, finalSize.Height));
            field.Arrange(new Rect(labelWidth + columnGap, 0, finalSize.Width - labelWidth - columnGap, finalSize.Height));
        }
        else
        {
            double labelHeight = label.DesiredSize.Height + (label.IsVisible ? lineGap : 0);
            label.Arrange(new Rect(0, 0, finalSize.Width, label.DesiredSize.Height));
            field.Arrange(new Rect(0, labelHeight, finalSize.Width, Math.Max(0, finalSize.Height - labelHeight)));
        }

        return finalSize;
    }
}
