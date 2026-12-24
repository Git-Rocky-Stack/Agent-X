using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

/// <summary>The Email page: its accounts, what is brought in from them, and when.</summary>
public sealed partial class EmailSettingsPage : Page
{
    public EmailSettingsViewModel ViewModel { get; }

    public EmailSettingsPage()
    {
        ViewModel = PageViewModelFactory.Create<EmailSettingsViewModel>();
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }
}
