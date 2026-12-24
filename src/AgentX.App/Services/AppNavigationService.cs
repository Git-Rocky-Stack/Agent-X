using System;
using System.Collections.Generic;
using AgentX.Core.Services.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Serilog;

namespace AgentX.App.Services;

/// <summary>
/// Orchestrates page navigation within the main window. Keeps the content frame
/// and NavigationView selection in sync. Exposes navigation for command palette,
/// keyboard shortcuts, and tray menu actions.
/// </summary>
public sealed class AppNavigationService : IAppNavigationService
{
    private Dictionary<string, Type> _pageMap = new();
    private Dictionary<string, NavigationViewItem> _navItemMap = new();
    private Frame _contentFrame = null!;
    private NavigationView _navView = null!;
    private bool _initialized;

    // True only while NavigateToPage moves the rail highlight to the page it already
    // navigated to, so the SelectionChanged that raises is not treated as a second
    // navigation. Deliberately separate from SuppressNavigation: that one belongs to
    // the onboarding flow, and saving and restoring it here used to write it back to
    // true after onboarding had been left, which left the rail dead for the session.
    private bool _syncingSelection;

    /// <inheritdoc />
    public bool SuppressNavigation { get; set; }

    /// <inheritdoc />
    public string? CurrentPage { get; private set; }

    /// <inheritdoc />
    public event EventHandler<string>? PageChanged;

    /// <inheritdoc />
    public void Initialize(
        Dictionary<string, Type> pageMap,
        Dictionary<string, NavigationViewItem> navItemMap,
        Frame contentFrame,
        NavigationView navView)
    {
        ArgumentNullException.ThrowIfNull(pageMap);
        ArgumentNullException.ThrowIfNull(navItemMap);
        ArgumentNullException.ThrowIfNull(contentFrame);
        ArgumentNullException.ThrowIfNull(navView);

        _pageMap = pageMap;
        _navItemMap = navItemMap;
        _contentFrame = contentFrame;
        _navView = navView;

        // Wire the NavigationView selection changed event
        _navView.SelectionChanged += OnSelectionChanged;

        // Surface page-realization failures: WinUI's Frame swallows exceptions
        // thrown during InitializeComponent / OnNavigatedTo / x:Bind realization
        // and silently leaves the previous page on screen. Logging the real
        // exception here turns a silent no-op into an actionable diagnostic.
        _contentFrame.NavigationFailed += OnNavigationFailed;

        _initialized = true;
        Log.Debug("AppNavigationService initialized with {Count} pages", pageMap.Count);
    }

    /// <inheritdoc />
    public void NavigateToPage(string pageKey, object? parameter = null)
    {
        ArgumentNullException.ThrowIfNull(pageKey);

        if (!_initialized)
        {
            Log.Warning("NavigationService not initialized; cannot navigate to {Page}", pageKey);
            return;
        }

        if (_pageMap.TryGetValue(pageKey, out var pageType))
        {
            var focused = FocusManager.GetFocusedElement(_contentFrame.XamlRoot);
            if (_contentFrame.Navigate(pageType, parameter) && focused is not Control { FocusState: FocusState.Pointer })
            {
                FocusOnceShown(_contentFrame.Content as FrameworkElement);
            }

            // Sync the NavigationView selection to reflect the new page
            if (_navItemMap.TryGetValue(pageKey, out var navItem))
            {
                _syncingSelection = true;
                try
                {
                    _navView.SelectedItem = navItem;
                }
                finally
                {
                    _syncingSelection = false;
                }
            }

            CurrentPage = pageKey;
            PageChanged?.Invoke(this, pageKey);
            Log.Debug("Navigated to {Page} via service", pageKey);
        }
        else
        {
            Log.Debug("Attempted to navigate to unknown page: {Page}", pageKey);
        }
    }

    /// <inheritdoc />
    public void EnsureNavPaneVisible()
    {
        if (!_initialized) return;

        _navView.IsPaneVisible = true;
        _navView.IsPaneOpen = true;
    }

    /// <inheritdoc />
    public void ExecuteAction(string actionId)
    {
        switch (actionId)
        {
            // The intents make the labels true: ChatViewModel starts a fresh thread,
            // KnowledgeVaultPage raises the import picker on arrival.
            case "NewConversation":
                NavigateToPage("Chat", NavigationIntents.NewConversation);
                break;

            case "ImportFiles":
                NavigateToPage("KnowledgeVault", NavigationIntents.ImportFiles);
                break;

            case "ToggleTheme":
                try
                {
                    var themeService = App.GetService<IThemeService>();
                    var newTheme = themeService.CurrentTheme == ElementTheme.Dark
                        ? ElementTheme.Light
                        : ElementTheme.Dark;
                    _ = themeService.SetThemeAsync(newTheme);
                    Log.Information("Theme toggled to {Theme} via command palette", newTheme);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to toggle theme");
                }
                break;

            default:
                Log.Warning("Unknown command palette action: {Action}", actionId);
                break;
        }
    }

    // -- Private --------------------------------------------------

    /// <summary>
    /// Moves the keyboard focus into a page when the key or the rail that opened it is gone by then.
    /// The focus would fall to the first key of the window.
    /// </summary>
    private static void FocusOnceShown(FrameworkElement? page)
    {
        if (page is null || page.IsLoaded)
        {
            return;
        }

        page.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            page.Loaded -= OnLoaded;
            if (!HoldsFocus(page) && FocusManager.FindFirstFocusableElement(page) is Control first)
            {
                first.Focus(FocusState.Programmatic);
            }
        }
    }

    private static bool HoldsFocus(FrameworkElement page)
    {
        var element = FocusManager.GetFocusedElement(page.XamlRoot) as DependencyObject;
        while (element is not null && !ReferenceEquals(element, page))
        {
            element = VisualTreeHelper.GetParent(element);
        }

        return element is not null;
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        // Guard: don't navigate while onboarding owns the shell, or when the change is
        // NavigateToPage syncing the highlight after it has already navigated.
        if (SuppressNavigation || _syncingSelection) return;

        if (args.SelectedItemContainer is NavigationViewItem selectedItem)
        {
            var tag = selectedItem.Tag?.ToString();
            if (tag != null && _pageMap.TryGetValue(tag, out var pageType))
            {
                // If page realization fails, WinUI's Frame raises NavigationFailed
                // (handled by OnNavigationFailed) and returns false without throwing
                // here, so guard the post-navigation state on the actual result.
                var navigated = _contentFrame.Navigate(pageType);
                if (navigated)
                {
                    // In a narrow window the rail folds once a page is chosen, and the focus with it.
                    if (!_navView.IsPaneVisible)
                    {
                        FocusOnceShown(_contentFrame.Content as FrameworkElement);
                    }

                    CurrentPage = tag;
                    PageChanged?.Invoke(this, tag);
                    Log.Debug("Navigated to {Page} via NavView selection", tag);
                }
            }
            else if (tag != null)
            {
                Log.Debug("Page not yet implemented: {Page}", tag);
            }
        }
    }

    private void OnNavigationFailed(object sender, Microsoft.UI.Xaml.Navigation.NavigationFailedEventArgs e)
    {
        Log.Error(
            e.Exception,
            "Frame navigation to {PageType} failed: {Message}",
            e.SourcePageType?.FullName,
            e.Exception?.Message);
    }
}
