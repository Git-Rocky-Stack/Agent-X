using AgentX.Mobile.Controls;
using AgentX.Mobile.ViewModels;

namespace AgentX.Mobile.Views;

/// <summary>The conversations of the desktop app. They are only listed here; chatting happens on the computer.</summary>
public sealed partial class ChatsPage : PlatePage
{
    private readonly ChatsViewModel _viewModel;

    public ChatsPage(ChatsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.LoadIfNeededAsync();
    }
}
