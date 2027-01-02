namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The tool and accounts of a provider in the server settings.
/// </summary>
public sealed partial class ProviderAccountView : UserControl
{
    /// <summary>
    /// Builds the view.
    /// </summary>
    public ProviderAccountView() => InitializeComponent();

    private void OpenPage(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProviderAccountViewModel { SignInAddress: { } address } && Uri.TryCreate(address, UriKind.Absolute, out Uri? page) && page.Scheme == Uri.UriSchemeHttps && TopLevel.GetTopLevel(this) is { } window)
        {
            _ = window.Launcher.LaunchUriAsync(page);
        }
    }
}
