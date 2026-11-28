namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The client's root view; shows whichever screen the view model selects.
/// </summary>
public sealed partial class MainView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MainView" /> class.
    /// </summary>
    public MainView() => InitializeComponent();

    private IInputPane? inputPane;

    private Window? window;

    /// <summary>
    /// Brings a workspace to the front, as opening its notification does; it waits for the connection when the app is still starting.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>A task that completes once the workspace is shown.</returns>
    public Task Open(Guid workspaceId) => DataContext is MainViewModel model ? model.Focus(workspaceId) : Task.CompletedTask;

    /// <summary>
    /// Builds the screen that shows again. A screen that was made while the app was out of sight, as the one a restarted server moves it to, comes out with the text of its buttons missing on Android, and one made while the app is in front does not.
    /// </summary>
    public void Redraw()
    {
        if (this.FindControl<Border>("Root")?.Child is ContentControl host && host.Content is { } shown)
        {
            host.SetCurrentValue(ContentControl.ContentProperty, null);
            host.SetCurrentValue(ContentControl.ContentProperty, shown);
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // On a computer the window says whether the app is the one the user looks at; a phone's app says it itself.
        window = TopLevel.GetTopLevel(this) as Window;

        if (window is not null)
        {
            window.Activated += OnWindowActivated;
            window.Deactivated += OnWindowDeactivated;
        }

        inputPane = TopLevel.GetTopLevel(this)?.InputPane;

        if (inputPane is not null)
        {
            inputPane.StateChanged += Resize;
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (window is not null)
        {
            window.Activated -= OnWindowActivated;
            window.Deactivated -= OnWindowDeactivated;
            window = null;
        }

        if (inputPane is not null)
        {
            inputPane.StateChanged -= Resize;
            inputPane = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowActivated(object? sender, EventArgs e) => (DataContext as MainViewModel)?.IsInFront = true;

    private void OnWindowDeactivated(object? sender, EventArgs e) => (DataContext as MainViewModel)?.IsInFront = false;

    private void Resize(object? sender, InputPaneStateEventArgs e) => this.FindControl<Border>("Root")!.Padding = new Thickness(0, 0, 0, e.NewState == InputPaneState.Open ? e.EndRect.Height : 0);
}
