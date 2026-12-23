using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.App.Views.Dialogs;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AgentX.App.Views;

/// <summary>
/// Collection Manager page: Two-panel layout with collection tree on the left
/// and selected collection detail on the right.
/// </summary>
public sealed partial class CollectionManagerPage : Page
{
    public CollectionManagerViewModel ViewModel { get; }

    public CollectionManagerPage()
    {
        ViewModel = PageViewModelFactory.Create<CollectionManagerViewModel>();
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        ViewModel.AskForNameAsync = AskForNameAsync;
        ViewModel.AskForDestinationAsync = request => new MoveCollectionDialog(request).AskAsync(XamlRoot);
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    // ===============================================================
    // COLLECTION TREE EVENT HANDLERS
    // ===============================================================

    /// <summary>
    /// Handles click on a collection item in the tree.
    /// Selects the collection and loads its documents.
    /// </summary>
    private void OnCollectionItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CollectionDisplayItem collection })
        {
            ViewModel.SelectCollectionCommand.Execute(collection);
        }
    }

    /// <summary>
    /// Handles the delete button click for a collection. The view model asks for confirmation
    /// (through <see cref="CollectionManagerViewModel.ConfirmDestructiveActionAsync"/>) first.
    /// </summary>
    private void OnDeleteCollectionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id })
        {
            ViewModel.DeleteCollectionCommand.Execute(id);
        }
    }

    private void OnRenameCollectionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CollectionDisplayItem item })
        {
            ViewModel.RenameCollectionCommand.Execute(item);
        }
    }

    private Task<string?> AskForNameAsync(string name)
    {
        var localization = App.GetService<ILocalizationService>();
        return TextPromptDialog.ShowAsync(XamlRoot, new TextPrompt(
            localization.GetString("CollMgr_RenameTitle"),
            localization.GetString("CollMgr_RenameField"),
            localization.GetString("CollMgr_RenameConfirm"),
            localization.GetString("CollMgr_ConfirmCancelButton"))
        {
            Text = name,
            IsRequired = true
        });
    }

    /// <summary>
    /// Deletes the selected collections. The view model asks for confirmation first, the same
    /// way as for a single collection.
    /// </summary>
    private async void OnBulkDeleteCollectionsClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.BulkDeleteCollectionsCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// Exports every document in a collection through the shared export pipeline.
    /// </summary>
    private async void OnExportCollectionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: long collectionId } || collectionId <= 0)
        {
            return;
        }

        ViewModel.ListOutcome = null;
        ViewModel.ListOutcome = await App.GetService<ExportViewModel>().ExportCollectionAsync(collectionId);
    }

    // ===============================================================
    // DOCUMENT MANAGEMENT HANDLERS
    // ===============================================================

    /// <summary>
    /// Opens a file picker and hands the picked files to the view model, which imports them,
    /// adds them (or the documents they duplicate) to the selected collection and reports the
    /// outcome.
    /// </summary>
    private async void OnAddDocumentsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.ViewMode = PickerViewMode.List;
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;

            // What the document processors read, so nothing is offered that the import would reject.
            foreach (var fileType in ViewModel.GetImportFileTypes())
            {
                picker.FileTypeFilter.Add(fileType);
            }

            var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
            InitializeWithWindow.Initialize(picker, hwnd);

            var files = await picker.PickMultipleFilesAsync();
            if (files is not null && files.Count > 0)
            {
                var filePaths = files.Select(f => f.Path).ToList();
                await ViewModel.AddFilesToCollectionCommand.ExecuteAsync(filePaths);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to import and add documents to collection");
        }
    }

    /// <summary>
    /// Handles the remove document from collection button click.
    /// </summary>
    private void OnRemoveDocumentFromCollectionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is long docId)
        {
            ViewModel.RemoveDocumentFromCollectionCommand.Execute(docId);
        }
    }
}
