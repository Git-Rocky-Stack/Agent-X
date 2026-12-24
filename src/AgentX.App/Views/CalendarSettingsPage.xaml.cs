using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

/// <summary>The Calendar page: its accounts, what is brought in from them, and when.</summary>
public sealed partial class CalendarSettingsPage : Page
{
    public CalendarSettingsViewModel ViewModel { get; }

    public CalendarSettingsPage()
    {
        ViewModel = PageViewModelFactory.Create<CalendarSettingsViewModel>();
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }
}
