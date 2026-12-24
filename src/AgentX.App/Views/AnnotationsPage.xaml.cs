using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.App.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Serilog;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace AgentX.App.Views;

public sealed partial class AnnotationsPage : Page
{
    public AnnotationsViewModel ViewModel { get; }

    public AnnotationsPage()
    {
        ViewModel = PageViewModelFactory.Create<AnnotationsViewModel>();
        InitializeComponent();

        ViewModel.SaveMarkdownExportAsync = SaveMarkdownExportAsync;
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        ViewModel.AskForEditAsync = (edit, problem) =>
            new AnnotationEditDialog(edit, ViewModel.EditColorOptions, problem).AskAsync(XamlRoot);
        Loaded += OnPageLoaded;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("AnnotationsPage loaded");
        await ViewModel.InitializeAsync();
    }

    /// <summary>
    /// x:Bind entry point for the colour dots. The inks themselves live in
    /// <see cref="AnnotationInk"/>, the one file the palette hue guard exempts.
    /// </summary>
    public static SolidColorBrush ColorToBrush(string color) => AnnotationInk.BrushFor(color);

    /// <summary>x:Bind entry point: every entry of the filter but "All" shows its ink.</summary>
    public static Visibility WhenAColor(string value) => value == "All" ? Visibility.Collapsed : Visibility.Visible;

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            ViewModel.SearchCommand.Execute(null);
        }
    }

    private static async Task<AnnotationMarkdownExportResult> SaveMarkdownExportAsync(
        AnnotationMarkdownExportRequest request)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(request.SuggestedFileName),
        };
        picker.FileTypeChoices.Add("Markdown", [".md"]);

        var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
        InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSaveFileAsync();
        if (file is null)
        {
            return AnnotationMarkdownExportResult.Cancelled();
        }

        await FileIO.WriteTextAsync(file, request.Markdown);
        return AnnotationMarkdownExportResult.Saved(file.Path);
    }
}
