using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;

namespace AgentX.App.Views;

public sealed partial class InboxPage : Page
{
    public InboxViewModel ViewModel { get; }

    public InboxPage()
    {
        ViewModel = PageViewModelFactory.Create<InboxViewModel>();
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        InitializeComponent();

        Loaded += OnPageLoaded;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("InboxPage loaded");
        await ViewModel.InitializeAsync();
    }
}
