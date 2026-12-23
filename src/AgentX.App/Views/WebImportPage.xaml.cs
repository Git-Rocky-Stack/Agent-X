using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;

namespace AgentX.App.Views;

public sealed partial class WebImportPage : Page
{
    public WebImportViewModel ViewModel { get; }

    public WebImportPage()
    {
        ViewModel = App.GetService<WebImportViewModel>();
        InitializeComponent();

        Loaded += OnPageLoaded;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("WebImportPage loaded");
        await ViewModel.InitializeAsync();
    }
}
