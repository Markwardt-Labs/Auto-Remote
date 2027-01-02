namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The bar of one usage window: how much of it is used, and a tick for how far through its time it is. The tick reaches past the bar above and below.
/// </summary>
public sealed class UsageBar : Control
{
    static UsageBar() => AffectsRender<UsageBar>(UsedProperty, PassedProperty, TrackProperty, FillProperty, TickProperty);

    /// <summary>
    /// The <see cref="Used" /> property.
    /// </summary>
    public static readonly StyledProperty<double> UsedProperty = AvaloniaProperty.Register<UsageBar, double>(nameof(Used));

    /// <summary>
    /// The <see cref="Passed" /> property.
    /// </summary>
    public static readonly StyledProperty<int?> PassedProperty = AvaloniaProperty.Register<UsageBar, int?>(nameof(Passed));

    /// <summary>
    /// The <see cref="Track" /> property.
    /// </summary>
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<UsageBar, IBrush?>(nameof(Track));

    /// <summary>
    /// The <see cref="Fill" /> property.
    /// </summary>
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<UsageBar, IBrush?>(nameof(Fill));

    /// <summary>
    /// The <see cref="Tick" /> property.
    /// </summary>
    public static readonly StyledProperty<IBrush?> TickProperty = AvaloniaProperty.Register<UsageBar, IBrush?>(nameof(Tick));

    private readonly double thickness = 6.4;

    private readonly double tickHeight = 12.8;

    /// <summary>
    /// Gets or sets how much is used, from 0 to 100.
    /// </summary>
    public double Used
    {
        get => GetValue(UsedProperty);
        set => SetValue(UsedProperty, value);
    }

    /// <summary>
    /// Gets or sets how much of the time has passed, from 0 to 100, or <see langword="null" /> for no tick.
    /// </summary>
    public int? Passed
    {
        get => GetValue(PassedProperty);
        set => SetValue(PassedProperty, value);
    }

    /// <summary>
    /// Gets or sets the color of the whole bar.
    /// </summary>
    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    /// <summary>
    /// Gets or sets the color of the used part.
    /// </summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>
    /// Gets or sets the color of the tick.
    /// </summary>
    public IBrush? Tick
    {
        get => GetValue(TickProperty);
        set => SetValue(TickProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width;
        double top = (Bounds.Height - thickness) / 2;
        // Only what is drawn takes the pointer, and the tooltip is for all of it.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        context.DrawRectangle(Track, null, new Rect(0, top, width, thickness), thickness / 2, thickness / 2);
        double filled = width * Math.Clamp(Used, 0, 100) / 100;

        if (filled > 0)
        {
            double radius = Math.Min(thickness, filled) / 2;
            context.DrawRectangle(Fill, null, new Rect(0, top, filled, thickness), radius, radius);
        }

        if (Passed is { } passed)
        {
            using (context.PushOpacity(0.65))
            {
                context.DrawRectangle(Tick, null, new Rect((width * passed / 100) - 1, (Bounds.Height - tickHeight) / 2, 2, tickHeight), 1, 1);
            }
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(0, tickHeight);
}
