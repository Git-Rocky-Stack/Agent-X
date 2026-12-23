using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Export.Models;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

/// <summary>
/// Saves a conversation to a file, or copies it. "Include branches" is not offered: no exporter
/// includes branch conversations, so the switch would change nothing.
/// </summary>
public sealed partial class ExportDialog : ContentDialog
{
    private readonly ILocalizationService _localization;
    private readonly long _conversationId;

    public ExportDialog(ExportViewModel viewModel, ILocalizationService localization, long conversationId, string title)
    {
        ViewModel = viewModel;
        _localization = localization;
        _conversationId = conversationId;
        InitializeComponent();

        ConversationTitle.Text = title;
        TemplateCombo.ItemsSource = Enum.GetValues<ExportTemplateId>()
            .Select(template => new Choice<ExportTemplateId?>(template, TemplateLabel(template)))
            .Prepend(new Choice<ExportTemplateId?>(null, localization.GetString("ExportDlg_TemplateNone")))
            .ToList();
        TemplateCombo.SelectedIndex = 0;
        FormatCombo.ItemsSource = Enum.GetValues<ExportFormat>()
            .Select(format => new Choice<ExportFormat>(format, FormatLabel(format)))
            .ToList();
        FormatCombo.SelectedIndex = 0;
    }

    public ExportViewModel ViewModel { get; }

    private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FormatCombo.SelectedItem is Choice<ExportFormat> choice)
        {
            ViewModel.SelectedFormat = choice.Value;
            TemplateCombo.Visibility = choice.Value is ExportFormat.Markdown ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async void OnExportClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ViewModel.SelectedTemplate = (TemplateCombo.SelectedItem as Choice<ExportTemplateId?>)?.Value;
        await StayOpenAsync(args, () => ViewModel.ExportConversationAsync(_conversationId));
    }

    private async void OnCopyClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        await StayOpenAsync(args, () => ViewModel.CopyConversationAsync(_conversationId));

    /// <summary>
    /// The dialog stays open so that what came of it can be read, and a failure tried again.
    /// </summary>
    private async Task StayOpenAsync(ContentDialogButtonClickEventArgs args, Func<Task> work)
    {
        args.Cancel = true;
        var deferral = args.GetDeferral();
        IsPrimaryButtonEnabled = IsSecondaryButtonEnabled = false;
        try
        {
            await work();
            if (ViewModel.ErrorMessage.Length == 0)
            {
                // Nothing is left to cancel
                CloseButtonText = _localization.GetString("ExportDlg_Close");
            }
        }
        finally
        {
            IsPrimaryButtonEnabled = IsSecondaryButtonEnabled = true;
            deferral.Complete();
        }
    }

    private void OnShowInFolderClick(object sender, RoutedEventArgs e) => FileExplorer.Show(ViewModel.LastExportPath);

    private string FormatLabel(ExportFormat format) => format switch
    {
        ExportFormat.Markdown => _localization.GetString("ExportDlg_FormatMarkdown"),
        ExportFormat.Html => _localization.GetString("ExportDlg_FormatHtml"),
        ExportFormat.Pdf => _localization.GetString("ExportDlg_FormatPdf"),
        ExportFormat.Json => _localization.GetString("ExportDlg_FormatJson"),
        ExportFormat.PlainText => _localization.GetString("ExportDlg_FormatPlainText"),
        ExportFormat.Csv => _localization.GetString("ExportDlg_FormatCsv"),
        ExportFormat.Docx => _localization.GetString("ExportDlg_FormatDocx"),
        ExportFormat.Pptx => _localization.GetString("ExportDlg_FormatPptx"),
        _ => format.ToString()
    };

    private string TemplateLabel(ExportTemplateId template) => template switch
    {
        ExportTemplateId.ResearchReport => _localization.GetString("ExportDlg_TemplateResearchReport"),
        ExportTemplateId.ExecutiveSummary => _localization.GetString("ExportDlg_TemplateExecutiveSummary"),
        ExportTemplateId.AnnotatedBibliography => _localization.GetString("ExportDlg_TemplateAnnotatedBibliography"),
        _ => template.ToString()
    };

    /// <summary>A drop-down entry: the value it stands for and the name shown for it.</summary>
    private sealed record Choice<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }
}
