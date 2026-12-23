using AgentX.App.Controls;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.App.Views;
using AgentX.App.Views.Dialogs;
using AgentX.Core.Services.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Serilog;
using Windows.System;

namespace AgentX.App;

public sealed partial class MainWindow : Window
{
    private readonly IAppNavigationService _navigationService;
    private readonly IStatusBarService _statusBarService;
    private readonly IAnnunciatorService _annunciatorService;
    private readonly AgentX.Core.Services.Privacy.IPrivacyStatusService _privacyStatusService;
    private readonly IOnboardingService _onboardingService;
    private readonly IChromeService _chromeService;
    private readonly SystemTrayService _systemTrayService;
    private readonly IShortcutRegistry _shortcutRegistry;
    private ShortcutInputRouter _shortcutInputRouter = null!;
    private QuickChatWindow? _quickChatWindow;

    private static readonly Dictionary<string, Type> PageMap = new()
    {
        ["Dashboard"] = typeof(Views.DashboardPage),
        ["Operations"] = typeof(Views.OperationsPage),
        ["Digest"] = typeof(Views.DigestPage),
        ["Settings"] = typeof(Views.SettingsPage),
        ["Chat"] = typeof(Views.ChatPage),
        ["AskFiles"] = typeof(Views.AskFilesPage),
        ["QuickActions"] = typeof(Views.QuickActionsPage),
        ["Workflows"] = typeof(Views.WorkflowBuilderPage),
        ["KnowledgeVault"] = typeof(Views.KnowledgeVaultPage),
        ["WebImport"] = typeof(Views.WebImportPage),
        ["Collections"] = typeof(Views.CollectionManagerPage),
        ["Search"] = typeof(Views.SearchPage),
        ["KnowledgeGraph"] = typeof(Views.KnowledgeGraphPage),
        ["ModelManager"] = typeof(Views.ModelManagerPage),
        ["HardwareAdvisor"] = typeof(Views.HardwareAdvisorPage),
        ["BackupRestore"] = typeof(Views.BackupRestorePage),
        ["Annotations"] = typeof(Views.AnnotationsPage),
        ["Inbox"] = typeof(Views.InboxPage),
        ["Comparison"] = typeof(Views.ComparisonPage),
        ["WorkspaceProfiles"] = typeof(Views.WorkspaceProfilePage),
        ["PluginManager"] = typeof(Views.PluginManagerPage),
        ["SyncSettings"] = typeof(Views.SyncSettingsPage),
        ["CalendarSettings"] = typeof(Views.CalendarSettingsPage),
        ["EmailSettings"] = typeof(Views.EmailSettingsPage),
        ["Analytics"] = typeof(Views.AnalyticsPage),
        ["PastSelf"] = typeof(Views.PastSelfPage),
        ["Onboarding"] = typeof(Views.OnboardingPage),
        ["UserGuide"] = typeof(Views.UserGuidePage),
        ["PrivacyPolicy"] = typeof(Views.PrivacyPolicyPage),
        ["TermsOfService"] = typeof(Views.TermsOfServicePage),
    };

    private readonly Dictionary<string, NavigationViewItem> _navItemMap;

    public MainWindow()
    {
        InitializeComponent();

        // Footer version label - single source (assembly version via AppVersionInfo) so it
        // never drifts from the shipped build (AX-QA-014).
        AppVersionText.Text = $"v{AgentX.Core.AppVersionInfo.Display}";

        // A1 - Bind root FlowDirection to the current UI culture
        RootGrid.FlowDirection = FlowDirectionHelper.Current();

        // Resolve services from DI
        _navigationService = App.GetService<IAppNavigationService>();
        _statusBarService = App.GetService<IStatusBarService>();
        _annunciatorService = App.GetService<IAnnunciatorService>();
        _privacyStatusService = App.GetService<AgentX.Core.Services.Privacy.IPrivacyStatusService>();
        _onboardingService = App.GetService<IOnboardingService>();
        _onboardingService.OnboardingCompleted += () => _navigationService.NavigateToPage("Dashboard");
        _chromeService = App.GetService<IChromeService>();
        _systemTrayService = App.GetService<SystemTrayService>();
        _shortcutRegistry = App.GetService<IShortcutRegistry>();

        _navItemMap = BuildNavItemMap();

        // A failed navigation leaves the previous page on screen and the app running, so
        // it is an error, not a shutdown: never CloseAndFlush here. That call disposes the
        // logger DI captured at startup and silences logging for the rest of the session.
        // The logger is flushed once, at real shutdown (App.ShutdownCoreServicesAsync).
        ContentFrame.NavigationFailed += (_, args) =>
        {
            Log.Error(args.Exception, "Navigation failed for source page {SourcePageType}", args.SourcePageType);
            args.Handled = true;
        };

        // Every route off the onboarding wizard (shortcut, palette, Jump-To, tray, lamp)
        // ends up here, so this is the one place that hands the shell back to the rail.
        ContentFrame.Navigated += (_, args) =>
            _ = _onboardingService.OnNavigatedAsync(args.Content is OnboardingPage);

        // Initialize navigation service with XAML control references
        _navigationService.Initialize(PageMap, _navItemMap, ContentFrame, NavView);

        // Configure keyboard shortcuts
        ConfigureShortcuts();

        // The palette lists what the rail lists: register its pages from the rail.
        ConfigureCommandPalette();

        // Attach keyboard handler
        RootGrid.PreviewKeyDown += RootGrid_PreviewKeyDown;
        _shortcutInputRouter.Attach(RootGrid);

        // Configure window chrome and status bar. Tray/window lifecycle hooks are
        // attached after the first activation so they cannot intercept WinUI's
        // startup show messages.
        _chromeService.ConfigureWindow(this);
        _chromeService.ConfigureTitleBar(this);
        _chromeService.ConfigureBackdrop(this);

        // Register the reserved caption strip as the draggable title-bar region.
        // ConfigureTitleBar sets ExtendsContentIntoTitleBar; without a SetTitleBar
        // call the whole client area becomes drag-dead and page headers render
        // under the caption buttons. AppTitleBar reserves that strip.
        SetTitleBar(AppTitleBar);

        ConfigureStatusBar();
        ConfigureRail();

        QueueInitialNavigation();
    }

    // ===================================================================
    //  KEYBOARD SHORTCUTS
    // ===================================================================

    /// <summary>
    /// Clips the content host to its own bounds. WinUI panels do not clip
    /// children by default, so a cached page (NavigationCacheMode="Enabled")
    /// can momentarily paint past the row boundary and bleed under the status
    /// bar during navigation transitions. Tracking the clip to the host size
    /// keeps cached content confined to the content row.
    /// </summary>
    private void ContentHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ContentHost.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height)
        };
    }

    private void RootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && CommandPalette.IsOpen)
        {
            if (FocusManager.GetFocusedElement(Content.XamlRoot) is not TextBox)
            {
                CommandPalette.Hide();
                e.Handled = true;
            }
        }
    }

    private void ConfigureShortcuts()
    {
        App.GetService<ShortcutCatalog>().SeedDefaults(new ShortcutCatalogActions(
            (pageTag, parameter, _) => { _navigationService.NavigateToPage(pageTag, parameter); return Task.CompletedTask; },
            _ => ShowCommandPaletteAsync(),
            _ => ShowJumpToDialogAsync(),
            _ => ShowCheatsheetDialogAsync()));

        _shortcutInputRouter = new ShortcutInputRouter(
            _shortcutRegistry,
            App.GetService<ChordStateMachine>(),
            () => ContentFrame.CurrentSourcePageType?.Name,
            ShowCommandPaletteAsync,
            ShowJumpToDialogAsync,
            ShowCheatsheetDialogAsync);
    }

    private Task ShowCommandPaletteAsync() { CommandPalette.Show(); return Task.CompletedTask; }

    /// <summary>
    /// Registers the palette's pages from the navigation rail itself: the same tags,
    /// localized labels and group placards, in rail order. The palette
    /// used to carry its own hardcoded English list of nine pages; the rail has
    /// twenty-nine. Deriving one from the other is what keeps them in parity.
    /// </summary>
    private void ConfigureCommandPalette()
    {
        var catalog = App.GetService<ShortcutCatalog>();
        var pages = new List<CommandPalettePage>();
        var group = string.Empty;
        var groupOrder = 0;
        var systemGroup = string.Empty;
        var systemGroupOrder = 0;

        void Register(NavigationViewItem item, string groupLabel, int order)
        {
            if (item.Tag is not string tag || string.IsNullOrEmpty(tag)) return;
            pages.Add(new CommandPalettePage(
                tag,
                item.Content?.ToString() ?? tag,
                groupLabel,
                order,
                catalog.PageChordDisplay(tag)));
        }

        foreach (var entry in NavView.MenuItems)
        {
            switch (entry)
            {
                case NavigationViewItemHeader header:
                    group = header.Content?.ToString() ?? string.Empty;
                    groupOrder++;
                    if (ReferenceEquals(header, NavSystemHeader))
                    {
                        systemGroup = group;
                        systemGroupOrder = groupOrder;
                    }
                    break;

                case NavigationViewItem item:
                    Register(item, group, groupOrder);
                    break;
            }
        }

        // Footer items (Settings) sit at the bottom of the rail for reach, not because
        // they form a group of their own: in the palette they belong to SYSTEM.
        foreach (var entry in NavView.FooterMenuItems)
        {
            if (entry is NavigationViewItem item)
            {
                Register(item, systemGroup, systemGroupOrder);
            }
        }

        CommandPalette.Configure(
            pages,
            catalog.ActionChordDisplay,
            () => ContentFrame.CurrentSourcePageType?.Name);
        CommandPalette.NavigateToPageRequested = pageKey => _navigationService.NavigateToPage(pageKey);
        CommandPalette.ExecuteActionRequested = _navigationService.ExecuteAction;
    }

    private void QueueInitialNavigation()
    {
        var queued = DispatcherQueue.TryEnqueue(() =>
        {
            NavigateStartupPage(typeof(Views.DashboardPage), "Dashboard");

            // Check if onboarding is needed (first run)
            _ = CheckOnboardingAsync();
        });

        if (!queued)
        {
            Log.Warning("Failed to queue startup navigation; navigating synchronously");
            NavigateStartupPage(typeof(Views.DashboardPage), "Dashboard");
            _ = CheckOnboardingAsync();
        }
    }

    private void NavigateStartupPage(Type pageType, string pageName)
    {
        try
        {
            Log.Debug("Navigating to {PageName} on startup", pageName);
            ContentFrame.Navigate(pageType);
            Log.Debug("Startup navigation to {PageName} completed", pageName);
        }
        catch (Exception ex)
        {
            // The window stays up, so keep the logger alive (see the NavigationFailed note).
            Log.Error(ex, "Startup navigation to {PageName} failed", pageName);
        }
    }

    private async Task ShowJumpToDialogAsync()
    {
        var dialog = new JumpToDialog(new JumpToViewModel(LoadJumpToCandidatesAsync))
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = GetDialogTheme()
        };
        await dialog.ShowAsync();
    }

    private async Task ShowCheatsheetDialogAsync()
    {
        var dialog = new CheatsheetDialog(new CheatsheetViewModel(
            _shortcutRegistry,
            ContentFrame.CurrentSourcePageType?.Name,
            App.GetService<AgentX.Core.Services.Localization.ILocalizationService>()))
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = GetDialogTheme()
        };
        await dialog.ShowAsync();
    }

    private Dictionary<string, NavigationViewItem> BuildNavItemMap() => new()
    {
        ["Dashboard"] = NavDashboard,
        ["Operations"] = NavOperations,
        ["Digest"] = NavDigest,
        ["Analytics"] = NavAnalytics,
        ["PastSelf"] = NavPastSelf,
        ["Chat"] = NavChat,
        ["AskFiles"] = NavAskFiles,
        ["QuickActions"] = NavQuickActions,
        ["Workflows"] = NavWorkflows,
        ["KnowledgeVault"] = NavVault,
        ["WebImport"] = NavWebImport,
        ["Collections"] = NavCollections,
        ["Search"] = NavSearch,
        ["KnowledgeGraph"] = NavKnowledgeGraph,
        ["ModelManager"] = NavModels,
        ["HardwareAdvisor"] = NavHardware,
        ["BackupRestore"] = NavBackupRestore,
        ["Annotations"] = NavAnnotations,
        ["Inbox"] = NavInbox,
        ["Comparison"] = NavComparison,
        ["WorkspaceProfiles"] = NavWorkspaceProfiles,
        ["PluginManager"] = NavPluginManager,
        ["SyncSettings"] = NavSyncSettings,
        ["CalendarSettings"] = NavCalendarSettings,
        ["EmailSettings"] = NavEmailSettings,
        ["Settings"] = NavSettings,
        ["UserGuide"] = NavUserGuide,
        ["PrivacyPolicy"] = NavPrivacyPolicy,
        ["TermsOfService"] = NavTermsOfService,
    };

    /// <summary>
    /// Public navigation entry point used by pages (e.g., DashboardPage) that
    /// need to navigate to other pages. Delegates to the navigation service.
    /// </summary>
    internal void NavigateToPage(string pageTag, object? parameter = null) =>
        _navigationService.NavigateToPage(pageTag, parameter);
}
