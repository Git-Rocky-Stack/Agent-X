using System.Collections;
using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

public sealed partial class OperationsPage : Page
{
    public OperationsViewModel ViewModel { get; }

    public OperationsPage()
    {
        ViewModel = PageViewModelFactory.Create<OperationsViewModel>();
        ViewModel.NavigateRequested = NavigateToPage;
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
    }

    /// <summary>A list and its caption show only when the list has rows.</summary>
    public static Visibility WhenAny(object? rows) =>
        rows is ICollection { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The message area takes no room while there is no message.</summary>
    public Visibility AnyOf(bool loadError, bool actionError, bool actionMessage) =>
        loadError || actionError || actionMessage ? Visibility.Visible : Visibility.Collapsed;

    private void NavigateToPage(string pageTag, object? parameter = null)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.NavigateToPage(pageTag, parameter);
        }
    }
}
