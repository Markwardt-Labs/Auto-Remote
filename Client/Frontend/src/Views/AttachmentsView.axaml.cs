namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The files attached to what a panel holds, each with a button to remove it, and the button that attaches more. It shows the <c>Files</c> and <c>RemoveFileCommand</c> of its data context.
/// </summary>
public sealed partial class AttachmentsView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AttachmentsView" /> class.
    /// </summary>
    public AttachmentsView() => InitializeComponent();

    /// <summary>
    /// Occurs when the user wants to choose files to attach.
    /// </summary>
    public event EventHandler? AttachRequested;

    private void OnAttachClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => AttachRequested?.Invoke(this, EventArgs.Empty);
}
