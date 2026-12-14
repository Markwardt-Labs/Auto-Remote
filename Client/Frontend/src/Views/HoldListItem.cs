namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A list row that asks for a context menu on a right click, the keyboard's menu key or a finger held still on it, without being selected by any of them. A click and a tap select it as usual.
/// </summary>
public sealed class HoldListItem : ListBoxItem
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HoldListItem" /> class.
    /// </summary>
    public HoldListItem() => AddHandler(ContextRequestedEvent, OnMenuRequested);

    private readonly double slop = 10;

    private CancellationTokenSource? holding;

    private bool held;

    private bool asking;

    private Avalonia.Input.IPointer? touch;

    private Avalonia.Point start;

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ListBoxItem);

    /// <summary>
    /// Gets or sets how long a finger is held still on the row before it counts as held.
    /// </summary>
    internal TimeSpan HoldDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <inheritdoc />
    protected override void OnPointerPressed(Avalonia.Input.PointerPressedEventArgs e)
    {
        held = false;

        // A list selects on a right press, which would open the row the menu is only asked about.
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            return;
        }

        // A button in the row keeps what a finger on it does.
        if (e.Pointer.Type == Avalonia.Input.PointerType.Touch && (e.Source as Visual)?.FindAncestorOfType<Button>(true) is null)
        {
            touch = e.Pointer;
            start = e.GetPosition(this);
            CancellationTokenSource source = new();
            holding = source;
            _ = AskAfterHold(e.Source as Control ?? this, source.Token);
        }

        base.OnPointerPressed(e);
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(Avalonia.Input.PointerEventArgs e)
    {
        if (touch is not null && e.Pointer == touch && (Math.Abs(e.GetPosition(this).X - start.X) > slop || Math.Abs(e.GetPosition(this).Y - start.Y) > slop))
        {
            Release();
        }

        base.OnPointerMoved(e);
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(Avalonia.Input.PointerReleasedEventArgs e)
    {
        Release();

        // A list selects a touched row as the finger lifts, which one that was held has had its menu instead of.
        if (held)
        {
            held = false;
            e.Handled = true;
            return;
        }

        base.OnPointerReleased(e);
    }

    /// <inheritdoc />
    protected override void OnPointerCaptureLost(Avalonia.Input.PointerCaptureLostEventArgs e)
    {
        if (touch is not null && e.Pointer == touch)
        {
            Release();
        }

        base.OnPointerCaptureLost(e);
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Release();
        base.OnDetachedFromVisualTree(e);
    }

    private void Release()
    {
        holding?.Cancel();
        holding = null;
        touch = null;
    }

    private async Task AskAfterHold(Control pressed, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(HoldDelay, cancellation);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        holding = null;
        Avalonia.Input.ContextRequestedEventArgs request = new();
        asking = true;
        pressed.RaiseEvent(request);
        asking = false;
        held = request.Handled;
    }

    // While a finger is down this row times the hold itself, so the platform's own request is dropped.
    private void OnMenuRequested(object? sender, Avalonia.Input.ContextRequestedEventArgs e) => e.Handled |= !asking && touch is not null;
}
