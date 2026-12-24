using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AgentX.App.Views;

/// <summary>Collaborative Sync: its settings, its state and its history.</summary>
public sealed partial class SyncSettingsPage : Page
{
    public SyncSettingsViewModel ViewModel { get; }

    public SyncSettingsPage()
    {
        ViewModel = PageViewModelFactory.Create<SyncSettingsViewModel>();
        InitializeComponent();
        Loaded += OnPageLoaded;
        Unloaded += (_, _) => ViewModel.StopFollowing();
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("SyncSettingsPage loaded");
        await ViewModel.InitializeAsync();
    }

    /// <summary>Lets the user choose the folder. The picker needs the window, so it is opened here.</summary>
    private async void BrowseSyncFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folderPicker = new FolderPicker();
            folderPicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            folderPicker.FileTypeFilter.Add("*");

            var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
            InitializeWithWindow.Initialize(folderPicker, hwnd);

            var folder = await folderPicker.PickSingleFolderAsync();
            if (folder is not null)
            {
                ViewModel.SyncFolderPath = folder.Path;
                Log.Debug("Sync folder selected: {Path}", folder.Path);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open folder picker for sync folder");
        }
    }

    private Visibility IsSetUp(bool isReady, bool isConfigured) =>
        isReady && isConfigured ? Visibility.Visible : Visibility.Collapsed;

    private Visibility IsNotSetUp(bool isReady, bool isConfigured) =>
        isReady && !isConfigured ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// The passes that ran stay readable after sync has been switched off: Operations opens them here.
    /// </summary>
    private Visibility IsHistoryShown(bool isReady, bool isConfigured, bool hasSyncHistory) =>
        isReady && (isConfigured || hasSyncHistory) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A history that could not be read is not an empty one.</summary>
    private Visibility IsHistoryEmpty(bool hasSyncHistory, Outcome? whyNotRead) =>
        !hasSyncHistory && whyNotRead is null ? Visibility.Visible : Visibility.Collapsed;
}
