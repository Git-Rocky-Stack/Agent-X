using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

public sealed partial class HardwareAdvisorPage : Page
{
    public HardwareAdvisorViewModel ViewModel { get; }

    public HardwareAdvisorPage()
    {
        ViewModel = PageViewModelFactory.Create<HardwareAdvisorViewModel>();
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.ScanCommand.ExecuteAsync(null);
    }
}
