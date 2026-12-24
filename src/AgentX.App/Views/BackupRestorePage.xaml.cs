using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AgentX.App.Views;

public sealed partial class BackupRestorePage : Page
{
    public BackupRestoreViewModel ViewModel { get; }

    public BackupRestorePage()
    {
        ViewModel = PageViewModelFactory.Create<BackupRestoreViewModel>();
        InitializeComponent();

        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        ViewModel.AskForPasswordAsync = AskForPasswordAsync;
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    private Task<string?> AskForPasswordAsync(string? problem)
    {
        var localization = App.GetService<ILocalizationService>();
        return TextPromptDialog.ShowAsync(XamlRoot, new TextPrompt(
            localization.GetString("Backup_PasswordPromptTitle"),
            localization.GetString("Backup_PasswordPromptHeader"),
            localization.GetString("Backup_RestoreButton"),
            localization.GetString("Backup_CancelButton"))
        {
            Placeholder = localization.GetString("Backup_PasswordPromptPlaceholder"),
            Problem = problem,
            IsPassword = true,
            IsRequired = true
        });
    }

    private async void BrowseBackupDestination(object sender, RoutedEventArgs e)
    {
        var folderPicker = new FolderPicker();
        folderPicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        folderPicker.FileTypeFilter.Add("*");

        var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
        InitializeWithWindow.Initialize(folderPicker, hwnd);

        var folder = await folderPicker.PickSingleFolderAsync();
        if (folder is not null)
        {
            ViewModel.BackupDestination = folder.Path;
        }
    }

    /// <summary>Picks the folder scheduled backups are written to (saved with Save Schedule).</summary>
    private async void BrowseScheduleDestination(object sender, RoutedEventArgs e)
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
                ViewModel.ScheduledBackupDestination = folder.Path;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not pick a folder for scheduled backups");
        }
    }

    private async void BrowseRestoreFile(object sender, RoutedEventArgs e)
    {
        var filePicker = new FileOpenPicker();
        filePicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        filePicker.FileTypeFilter.Add(".agentxbak");
        filePicker.FileTypeFilter.Add(".zip");

        var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
        InitializeWithWindow.Initialize(filePicker, hwnd);

        var file = await filePicker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.RestoreFilePath = file.Path;
        }
    }
}
