using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

/// <summary>The Workspace Profiles page: the list on the left plate, the open profile on the right.</summary>
public sealed partial class WorkspaceProfilePage : Page
{
    public WorkspaceProfilePage()
    {
        ViewModel = PageViewModelFactory.Create<WorkspaceProfileViewModel>();
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        InitializeComponent();
        Loaded += OnPageLoaded;
    }

    public WorkspaceProfileViewModel ViewModel { get; }

    private async void OnPageLoaded(object sender, RoutedEventArgs e) => await ViewModel.InitializeAsync();

    /// <summary>Whether to say that there are no profiles: not while they are read, nor when that failed.</summary>
    private static Visibility WhenNone(int count, bool isLoading, string error) =>
        count == 0 && !isLoading && error.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
}
