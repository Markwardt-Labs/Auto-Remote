namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The parts of a prompt by name, each of which shows its whole text in a tooltip, with the button that edits them.
/// </summary>
public sealed partial class PromptLabelsView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptLabelsView" /> class.
    /// </summary>
    public PromptLabelsView() => InitializeComponent();

    private void OnLabelClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Control label && ToolTip.GetServiceEnabled(label))
        {
            ToolTip.SetIsOpen(label, true);
        }
    }

    // A tooltip stays open by itself when it was opened by a tap, and when what it is about is hidden under it, so each is watched while it is open.
    private void OnLabelLoaded(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is not Control label)
        {
            return;
        }

        Action? unwatch = null;
        label.PropertyChanged += (_, changed) =>
        {
            if (changed.Property != ToolTip.IsOpenProperty)
            {
                return;
            }

            unwatch?.Invoke();
            unwatch = ToolTip.GetIsOpen(label) ? Watch(label) : null;
        };
    }

    // Closes the tooltip of a label at the next press anywhere, and once the label is gone from the screen. Returns what ends the watching.
    private Action Watch(Control label)
    {
        TopLevel? top = TopLevel.GetTopLevel(label);

        void Close() => ToolTip.SetIsOpen(label, false);

        void OnPressed(object? sender, Avalonia.Input.PointerPressedEventArgs args) => Close();

        void OnLayout(object? sender, EventArgs args)
        {
            if (!label.IsEffectivelyVisible)
            {
                Close();
            }
        }

        void OnDetached(object? sender, VisualTreeAttachmentEventArgs args) => Close();

        top?.AddHandler(PointerPressedEvent, OnPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        label.LayoutUpdated += OnLayout;
        label.DetachedFromVisualTree += OnDetached;
        return () =>
        {
            top?.RemoveHandler(PointerPressedEvent, OnPressed);
            label.LayoutUpdated -= OnLayout;
            label.DetachedFromVisualTree -= OnDetached;
        };
    }
}
