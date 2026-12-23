using System.Collections;
using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AgentX.App.Views;

public sealed partial class AnalyticsPage : Page
{
    public AnalyticsViewModel ViewModel { get; }

    public AnalyticsPage()
    {
        ViewModel = PageViewModelFactory.Create<AnalyticsViewModel>();
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.LoadDataAsync();
    }

    /// <summary>A list and its caption show only when the list has rows.</summary>
    public static Visibility WhenAny(object? rows) =>
        rows is ICollection { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Two lists side by side take no room while both are empty.</summary>
    public static Visibility WhenEither(object? left, object? right) =>
        WhenAny(left) == Visibility.Visible ? Visibility.Visible : WhenAny(right);

    private void OnOpenChat(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long conversationId } && App.MainWindow is MainWindow window)
        {
            window.NavigateToPage("Chat", conversationId);
        }
    }

    private void OnRecallQueryKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !ViewModel.RunConversationRecallCommand.CanExecute(null)) return;

        e.Handled = true;
        ViewModel.RunConversationRecallCommand.Execute(null);
    }
}
