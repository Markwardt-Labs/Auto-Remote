namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The list of the stored inputs of a chat, which covers it: what is queued, then the drafts.
/// </summary>
public sealed partial class StoredInputsView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="StoredInputsView" /> class.
    /// </summary>
    public StoredInputsView()
    {
        InitializeComponent();
        AddHandler(ContextRequestedEvent, OnCardOptionsRequested);
    }

    private ChatViewModel? followed;

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (followed is not null)
        {
            followed.DictationStored -= ShowDrafts;
        }

        followed = DataContext as ChatViewModel;

        if (followed is not null)
        {
            followed.DictationStored += ShowDrafts;
        }
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // The list opens at its top, not where it was left.
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>() && this.FindControl<ScrollViewer>("StoredInputsScroller") is { } scroller)
        {
            scroller.Offset = default;
        }
    }

    // The part of a card that takes its input offers the options itself; a right click anywhere else on the card asks the same of it.
    private void OnCardOptionsRequested(object? sender, Avalonia.Input.ContextRequestedEventArgs e)
    {
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(border => border.Name == "StoredInput") is { } card
            && card.GetVisualDescendants().OfType<TouchButton>().FirstOrDefault(button => button.Name == "LoadStoredInputButton") is { IsEffectivelyEnabled: true, OptionsCommand: { } options } load
            && options.CanExecute(load.OptionsParameter))
        {
            e.Handled = true;
            options.Execute(load.OptionsParameter);
        }
    }

    // Posted, so the list is laid out with the new draft in it by then.
    private void ShowDrafts() => Dispatcher.UIThread.Post(() =>
    {
        if (this.FindControl<ScrollViewer>("StoredInputsScroller") is not { } scroller || this.FindControl<Control>("DraftsHeading") is not { } heading || heading.Parent is not Visual content)
        {
            return;
        }

        scroller.UpdateLayout();

        if (heading.TranslatePoint(default, content) is { } place)
        {
            scroller.Offset = new Vector(0, place.Y - heading.Margin.Top);
        }
    }, DispatcherPriority.Loaded);
}
