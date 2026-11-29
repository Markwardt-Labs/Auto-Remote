namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Stacks its parts from the top, each as high as its content. When they do not all fit, none gets less than an equal share of the height unless it needs less, and what one does not need goes to the others, so a long part cannot push another one out of sight. Each part is expected to scroll what its share does not hold.
/// </summary>
public sealed class SharedHeightPanel : Panel
{
    static SharedHeightPanel() => AffectsMeasure<SharedHeightPanel>(SpacingProperty);

    /// <summary>
    /// The <see cref="Spacing" /> property.
    /// </summary>
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<SharedHeightPanel, double>(nameof(Spacing));

    /// <summary>
    /// Gets or sets the room between two parts that show.
    /// </summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        List<Control> shown = [.. Children.Where(child => child.IsVisible)];

        foreach (Control child in shown)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        double gaps = Spacing * Math.Max(0, shown.Count - 1);
        double room = Math.Max(0, availableSize.Height - gaps);
        int waiting = shown.Count;

        // The ones that need the least come first, so that what they leave goes to those after them.
        foreach (Control child in shown.OrderBy(child => child.DesiredSize.Height).ToList())
        {
            double share = room / waiting--;

            if (child.DesiredSize.Height > share)
            {
                child.Measure(new Size(availableSize.Width, share));
                room -= share;
            }
            else
            {
                room -= child.DesiredSize.Height;
            }
        }

        return new Size(shown.Select(child => child.DesiredSize.Width).DefaultIfEmpty().Max(), shown.Sum(child => child.DesiredSize.Height) + gaps);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;

        foreach (Control child in Children.Where(child => child.IsVisible))
        {
            child.Arrange(new Rect(0, top, finalSize.Width, child.DesiredSize.Height));
            top += child.DesiredSize.Height + Spacing;
        }

        return finalSize;
    }
}
