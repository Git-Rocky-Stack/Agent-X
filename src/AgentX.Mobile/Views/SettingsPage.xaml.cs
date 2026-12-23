using AgentX.Mobile.Controls;
using AgentX.Mobile.ViewModels;

namespace AgentX.Mobile.Views;

/// <summary>The connection to the desktop app.</summary>
public sealed partial class SettingsPage : PlatePage
{
    private readonly SettingsViewModel _viewModel;

    public SettingsPage(SettingsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.LoadAsync();
    }
}
