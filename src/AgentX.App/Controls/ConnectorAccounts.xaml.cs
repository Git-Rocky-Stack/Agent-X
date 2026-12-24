using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// The accounts of the Calendar and Email pages: what each waits for, the key for it, and the
/// form for the credentials it signs in with.
/// </summary>
public sealed partial class ConnectorAccounts : UserControl
{
    public ConnectorAccounts() => InitializeComponent();

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(ConnectorSettingsViewModel), typeof(ConnectorAccounts), new PropertyMetadata(null));

    public ConnectorSettingsViewModel ViewModel
    {
        get => (ConnectorSettingsViewModel)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public static Visibility IsConnectShown(bool isConnected, bool isConnecting) =>
        isConnected || isConnecting ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility IsDisconnectShown(bool isConnected, bool isConnecting) =>
        isConnected && !isConnecting ? Visibility.Visible : Visibility.Collapsed;
}
