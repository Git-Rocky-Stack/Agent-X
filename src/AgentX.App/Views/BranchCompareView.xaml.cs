using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace AgentX.App.Views;

/// <summary>What the branch comparison window shows.</summary>
public sealed partial class BranchCompareView : UserControl
{
    public BranchCompareView(BranchComparisonViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
    }

    public BranchComparisonViewModel ViewModel { get; }

    /// <summary>The strip above the plates that the window is dragged by.</summary>
    public UIElement CaptionStrip => Caption;

    /// <summary>The reader is done with the window.</summary>
    public event EventHandler? CloseRequested;

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
