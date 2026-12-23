using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>Shows a <see cref="ModelDownload"/>: its progress with a key to stop it, then how it ended.</summary>
public sealed partial class ModelDownloadPanel : UserControl
{
    public ModelDownloadPanel() => InitializeComponent();

    public static readonly DependencyProperty DownloadProperty = DependencyProperty.Register(
        nameof(Download), typeof(ModelDownload), typeof(ModelDownloadPanel), new PropertyMetadata(null));

    public ModelDownload? Download
    {
        get => (ModelDownload?)GetValue(DownloadProperty);
        set => SetValue(DownloadProperty, value);
    }

    private void OnCancelLoaded(object sender, RoutedEventArgs e) => FocusReturn.OfferStandIn((Control)sender);
}
