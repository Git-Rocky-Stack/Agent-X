using System.Collections;
using System.Globalization;
using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

public sealed partial class QuickActionsPage : Page
{
    private const int SummarizeTab = 0;
    private const int KeyPointsTab = 1;

    public QuickActionsViewModel ViewModel { get; }

    public QuickActionsPage()
    {
        ViewModel = PageViewModelFactory.Create<QuickActionsViewModel>();
        ViewModel.NavigateRequested = NavigateToPage;
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    // -- What the open tab shows ------------------------------

    public static bool? IsTab(int open, int tab) => open == tab;

    public static Visibility WhenTab(int open, int tab) => Shown(open == tab);

    public static Visibility WhenDocumentTab(int open) => Shown(open is SummarizeTab or KeyPointsTab);

    public static Visibility WhenWritten(int open, int tab, string text) =>
        Shown(open == tab && !string.IsNullOrWhiteSpace(text));

    public static Visibility WhenListed(int open, int tab, object? rows) =>
        Shown(open == tab && rows is ICollection { Count: > 0 });

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tab })
        {
            ViewModel.SelectedTabIndex = int.Parse(tab, CultureInfo.InvariantCulture);
        }
    }

    // -- The way to the vault ---------------------------------

    private void OnOpenVault(object sender, RoutedEventArgs e) =>
        ViewModel.OpenInVault(ViewModel.SelectedDocument?.Id ?? 0);

    private void OnShowInVault(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long documentId })
        {
            ViewModel.OpenInVault(documentId);
        }
    }

    private void NavigateToPage(string pageTag, object? parameter = null)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.NavigateToPage(pageTag, parameter);
        }
    }
}
