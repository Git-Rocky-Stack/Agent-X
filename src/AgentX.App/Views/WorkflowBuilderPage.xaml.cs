using System.ComponentModel;
using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Export.Models;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.ApplicationModel.DataTransfer;

namespace AgentX.App.Views;

public sealed partial class WorkflowBuilderPage : Page
{
    private static readonly ExportFormat[] WorkflowResultExportFormats =
    [
        ExportFormat.Markdown,
        ExportFormat.PlainText,
        ExportFormat.Html,
        ExportFormat.Json
    ];

    public WorkflowBuilderViewModel ViewModel { get; }

    public WorkflowBuilderPage()
    {
        ViewModel = PageViewModelFactory.Create<WorkflowBuilderViewModel>();
        ViewModel.NavigateRequested = NavigateToPage;
        InitializeComponent();

        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        CopyJsonKey.FetchText = () => ViewModel.GetWorkflowExportJsonAsync(ViewModel.SelectedWorkflowId);
        Loaded += OnPageLoaded;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("WorkflowBuilderPage loaded");
        await ViewModel.InitializeAsync();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            // What was opened starts at its top, wherever the page stood before
            case nameof(ViewModel.SelectedWorkflow) or nameof(ViewModel.IsEditing):
                PageScroller.ChangeView(null, 0, null, disableAnimation: true);
                break;

            // A stored run is opened from the list under the results, so the page moves up to it
            case nameof(ViewModel.RunResultContextText) when ViewModel.IsShowingStoredRun:
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    RunResults.UpdateLayout();
                    RunResults.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
                });
                break;
        }
    }

    private void NavigateToPage(string pageTag, object? parameter = null)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.NavigateToPage(pageTag, parameter);
        }
    }

    private async void ImportWorkflow_Click(object sender, RoutedEventArgs e)
    {
        var localization = App.GetService<ILocalizationService>();
        var importBox = new TextBox
        {
            Style = (Style)Application.Current.Resources["InputTextAreaStyle"],
            MinHeight = 220,
            MaxHeight = 420,
            PlaceholderText = localization.GetString("WfBuilder_ImportDialogPlaceholder")
        };

        var clipboardText = await TryGetClipboardTextAsync();
        if (LooksLikeWorkflowJson(clipboardText))
        {
            importBox.Text = clipboardText;
        }

        var dialog = new ContentDialog
        {
            Title = localization.GetString("WfBuilder_ImportDialogTitle"),
            PrimaryButtonText = localization.GetString("WfBuilder_ImportDialogImport"),
            CloseButtonText = localization.GetString("WfBuilder_DialogCancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(importBox.Text),
            Content = new StackPanel
            {
                Spacing = 16,
                MinWidth = 480,
                Children =
                {
                    new TextBlock
                    {
                        Text = localization.GetString("WfBuilder_ImportDialogInstructions"),
                        TextWrapping = TextWrapping.Wrap
                    },
                    importBox
                }
            }
        };

        importBox.TextChanged += (_, _) =>
        {
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(importBox.Text);
        };

        if (await dialog.ShowOverAsync(XamlRoot) == ContentDialogResult.Primary)
        {
            await ViewModel.ImportWorkflowCommand.ExecuteAsync(importBox.Text);
        }
    }

    private async void ExportCurrentResult_Click(object sender, RoutedEventArgs e)
    {
        await ShowWorkflowResultExportDialogAsync(
            App.GetService<ILocalizationService>().GetString("WfBuilder_ExportResultTitle"),
            options => ViewModel.ExportCurrentResultAsync(options));
    }

    private async void ExportHistoricalRun_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: WorkflowRunHistoryDisplayItem run })
        {
            return;
        }

        await ShowWorkflowResultExportDialogAsync(
            App.GetService<ILocalizationService>().GetString("WfBuilder_ExportStoredRunTitle", run.StartedAtText),
            options => ViewModel.ExportHistoricalRunAsync(run, options));
    }

    private async Task ShowWorkflowResultExportDialogAsync(
        string title,
        Func<ExportOptions, Task> exportAction)
    {
        var localization = App.GetService<ILocalizationService>();

        // The combo showed the enum member names ("PlainText"); each choice now carries the
        // localized name the conversation export dialog shows for that format.
        var formatChoices = WorkflowResultExportFormats
            .Select(format => new FormatChoice(format, FormatLabel(localization, format)))
            .ToList();
        var formatCombo = new ComboBox
        {
            Header = localization.GetString("WfBuilder_ExportDialogFormat"),
            ItemsSource = formatChoices,
            SelectedItem = formatChoices.First(candidate => candidate.Value == ExportFormat.Markdown),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var includeMetadataToggle = new ToggleSwitch
        {
            Header = localization.GetString("WfBuilder_ExportDialogIncludeMetadata"),
            IsOn = true
        };

        var dialog = new ContentDialog
        {
            Title = title,
            PrimaryButtonText = localization.GetString("WfBuilder_ExportDialogExport"),
            CloseButtonText = localization.GetString("WfBuilder_DialogCancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 20,
                MinWidth = 400,
                Children =
                {
                    new TextBlock
                    {
                        Text = localization.GetString("WfBuilder_ExportDialogInstructions"),
                        TextWrapping = TextWrapping.Wrap
                    },
                    formatCombo,
                    includeMetadataToggle
                }
            }
        };

        if (await dialog.ShowOverAsync(XamlRoot) == ContentDialogResult.Primary)
        {
            var options = new ExportOptions
            {
                Format = formatCombo.SelectedItem is FormatChoice choice ? choice.Value : ExportFormat.Markdown,
                IncludeMetadata = includeMetadataToggle.IsOn
            };

            await exportAction(options);
        }
    }

    /// <summary>The name shown for an export format: the one the conversation export dialog shows.</summary>
    private static string FormatLabel(ILocalizationService localization, ExportFormat format) => format switch
    {
        ExportFormat.Markdown => localization.GetString("ExportDlg_FormatMarkdown"),
        ExportFormat.PlainText => localization.GetString("ExportDlg_FormatPlainText"),
        ExportFormat.Html => localization.GetString("ExportDlg_FormatHtml"),
        ExportFormat.Json => localization.GetString("ExportDlg_FormatJson"),
        _ => format.ToString()
    };

    /// <summary>A format combo entry: the format it stands for and the name shown for it.</summary>
    private sealed record FormatChoice(ExportFormat Value, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>Only a JSON object is offered; anything else on the clipboard is none of the dialog's business.</summary>
    private static bool LooksLikeWorkflowJson(string? text) =>
        text is not null && text.TrimStart().StartsWith('{');

    private static async Task<string?> TryGetClipboardTextAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (content.Contains(StandardDataFormats.Text))
            {
                return await content.GetTextAsync();
            }
        }
        catch
        {
            // Clipboard access can fail in some edge cases; importing still works with manual paste.
        }

        return null;
    }

    /// <summary>
    /// Helper for DataTemplate visibility binding - shows element when int > 0.
    /// </summary>
    public static Visibility IntToVisibility(int value) =>
        value > 0 ? Visibility.Visible : Visibility.Collapsed;
}
