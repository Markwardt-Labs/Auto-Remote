namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The listing from which the parts of a prompt are chosen: the saved prompts and one of the user's own.
/// </summary>
public sealed partial class PromptListingView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptListingView" /> class.
    /// </summary>
    public PromptListingView() => InitializeComponent();

    // Choosing a prompt of one's own is the start of typing it.
    private void OnCustomClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is CheckBox { IsChecked: true } && this.FindControl<TextBox>("ListedCustomPrompt") is { } box)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => box.Focus(), Avalonia.Threading.DispatcherPriority.Background);
        }
    }
}
