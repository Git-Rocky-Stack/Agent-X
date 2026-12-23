using AgentX.Mobile.Controls;
using AgentX.Mobile.ViewModels;

namespace AgentX.Mobile.Views;

/// <summary>The documents in the knowledge vault.</summary>
public sealed partial class DocumentsPage : PlatePage
{
    private readonly DocumentsViewModel _viewModel;

    public DocumentsPage(DocumentsViewModel viewModel)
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
