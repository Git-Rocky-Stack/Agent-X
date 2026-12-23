using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.Core.Search.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Serilog;
using Windows.System;

namespace AgentX.App.Views;

/// <summary>
/// Search inside the documents: a question, its filters, the results and the questions asked
/// before.
/// </summary>
public sealed partial class SearchPage : Page
{
    public SearchViewModel ViewModel { get; }

    public SearchPage()
    {
        ViewModel = App.GetService<SearchViewModel>();
        ViewModel.NavigateRequested = NavigateToPage;
        InitializeComponent();

        Loaded += OnPageLoaded;
    }

    // =================================================================
    // LIFECYCLE
    // =================================================================

    /// <summary>
    /// Runs the query handed over by whatever navigated here (the dashboard search box,
    /// the command palette) instead of opening on an empty search page.
    /// </summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = ViewModel.ApplyNavigationParameterAsync(e.Parameter);
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("SearchPage loaded");

        await ViewModel.InitializeAsync();

        // Focus the search input for immediate typing
        SearchInputBox.Focus(FocusState.Programmatic);
    }

    private void NavigateToPage(string pageTag, object? parameter = null)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.NavigateToPage(pageTag, parameter);
        }
    }

    // =================================================================
    // KEYBOARD INPUT HANDLING
    // =================================================================

    /// <summary>
    /// Handles Enter key in the search TextBox to trigger search.
    /// </summary>
    private void SearchInputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;

            if (ViewModel.SearchCommand.CanExecute(null))
            {
                ViewModel.SearchCommand.Execute(null);
            }
        }
    }

    /// <summary>
    /// Puts the cursor back in the search field. Search switches itself off while it runs and Clear
    /// goes away once it has cleared, and either would pass the keyboard on to its neighbour.
    /// </summary>
    private void OnSearchOrClearClick(object sender, RoutedEventArgs e) =>
        SearchInputBox.Focus(FocusState.Programmatic);

    // =================================================================
    // FILE TYPE KEYS
    // =================================================================

    /// <summary>
    /// Filters by the key that was just latched. A key also reports in when the page lights it to
    /// match the filter, which needs no new search.
    /// </summary>
    private void OnFileTypeKeyChecked(object sender, RoutedEventArgs e)
    {
        var filter = FilterKey.ValueOf(sender);
        if (filter != ViewModel.SelectedFileTypeFilter)
        {
            ViewModel.FilterByFileTypeCommand.Execute(filter);
        }
    }

    // =================================================================
    // SEARCH MODE TOGGLE
    // =================================================================

    /// <summary>
    /// Handles the search mode RadioButton toggle. Parses the Tag string
    /// to a <see cref="SearchMode"/> enum value and updates the ViewModel.
    /// </summary>
    private void OnSearchModeChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string modeStr)
        {
            ViewModel.SearchMode = modeStr switch
            {
                "Keyword" => SearchMode.Keyword,
                "Hybrid" => SearchMode.Hybrid,
                _ => SearchMode.Semantic
            };

            Log.Debug("Search mode changed to {Mode}", ViewModel.SearchMode);
        }
    }

    // =================================================================
    // HISTORY ITEM CLICK
    // =================================================================

    /// <summary>
    /// Handles clicks on search history items to re-execute that query.
    /// </summary>
    private void OnHistoryItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SearchHistoryItem historyItem)
        {
            if (ViewModel.SelectHistoryItemCommand.CanExecute(historyItem.QueryText))
            {
                ViewModel.SelectHistoryItemCommand.Execute(historyItem.QueryText);
            }
        }
    }

    // =================================================================
    // RESULT ACTIONS
    // =================================================================

    /// <summary>
    /// Opens the document in Windows Explorer.
    /// </summary>
    private void OnOpenDocumentClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: long documentId })
        {
            if (ViewModel.OpenDocumentCommand.CanExecute(documentId))
            {
                ViewModel.OpenDocumentCommand.Execute(documentId);
            }
        }
    }

    private void OnLaunchResultInWorkflowClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: SearchResultItem result })
        {
            if (ViewModel.LaunchResultIntoWorkflowCommand.CanExecute(result))
            {
                ViewModel.LaunchResultIntoWorkflowCommand.Execute(result);
            }
        }
    }

    // =================================================================
    // SAVED FILTER ACTIONS
    // =================================================================

    private void OnApplySavedFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: SavedFilterItem filter })
        {
            if (ViewModel.ApplySavedFilterCommand.CanExecute(filter))
                ViewModel.ApplySavedFilterCommand.Execute(filter);
        }
    }

    private void OnRemoveSavedFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: long filterId })
        {
            if (ViewModel.RemoveSavedFilterCommand.CanExecute(filterId))
                ViewModel.RemoveSavedFilterCommand.Execute(filterId);
        }
    }

    // =================================================================
    // STATIC HELPERS for x:Bind in DataTemplate
    // =================================================================

    /// <summary>
    /// Formats a percentage for the relevance readout and the advanced filters.
    /// </summary>
    public static string FormatPercent(double value) => $"{value:F0}%";

    /// <summary>
    /// Returns Visibility.Visible if pageNumber is not null, else Collapsed.
    /// </summary>
    public static Visibility PageNumberToVisibility(int? pageNumber)
    {
        return pageNumber.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Determines whether the empty state should be shown.
    /// Visible only when: not searching, no results, and no "no results" state.
    /// </summary>
    public Visibility ShowEmptyState(bool hasResults, bool showNoResults, bool isSearching)
    {
        if (hasResults || showNoResults || isSearching)
            return Visibility.Collapsed;

        return Visibility.Visible;
    }
}
