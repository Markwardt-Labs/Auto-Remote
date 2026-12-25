namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Lays its shown parts side by side in equal shares, as many to a row as can each be at least <see cref="MinItemWidth" /> wide, with the rest on further rows, which they share the same way.
/// </summary>
public sealed class EvenRowsPanel : Panel
{
    static EvenRowsPanel() => AffectsMeasure<EvenRowsPanel>(MinItemWidthProperty, SpacingProperty);

    /// <summary>
    /// The <see cref="MinItemWidth" /> property.
    /// </summary>
    public static readonly StyledProperty<double> MinItemWidthProperty = AvaloniaProperty.Register<EvenRowsPanel, double>(nameof(MinItemWidth));

    /// <summary>
    /// The <see cref="Spacing" /> property.
    /// </summary>
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<EvenRowsPanel, double>(nameof(Spacing));

    /// <summary>
    /// Gets or sets the least width a part is given while it shares a row.
    /// </summary>
    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    /// <summary>
    /// Gets or sets the room between two parts and between two rows.
    /// </summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0;
        double widest = 0;

        foreach (Control[] row in Rows(availableSize.Width))
        {
            double share = Share(availableSize.Width, row.Length);

            foreach (Control child in row)
            {
                child.Measure(new Size(share, double.PositiveInfinity));
            }

            height += (height > 0 ? Spacing : 0) + row.Max(child => child.DesiredSize.Height);
            widest = Math.Max(widest, row.Sum(child => child.DesiredSize.Width) + Spacing * (row.Length - 1));
        }

        return new Size(double.IsPositiveInfinity(availableSize.Width) ? widest : availableSize.Width, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;

        foreach (Control[] row in Rows(finalSize.Width))
        {
            double share = Share(finalSize.Width, row.Length);
            double height = row.Max(child => child.DesiredSize.Height);

            for (int index = 0; index < row.Length; index++)
            {
                row[index].Arrange(new Rect(index * (share + Spacing), top, share, height));
            }

            top += height + Spacing;
        }

        return finalSize;
    }

    private IEnumerable<Control[]> Rows(double width)
    {
        Control[] shown = [.. Children.Where(child => child.IsVisible)];
        int fit = double.IsPositiveInfinity(width) ? shown.Length : (int)((width + Spacing) / (MinItemWidth + Spacing));
        return shown.Chunk(Math.Max(1, fit));
    }

    // Whole units, so that rounding to pixels cannot push the last part of a row past the edge.
    private double Share(double width, int count) => double.IsPositiveInfinity(width) ? double.PositiveInfinity : Math.Max(0, Math.Floor((width - Spacing * (count - 1)) / count));
}
