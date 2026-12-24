using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;

namespace AgentX.App.Views;

/// <summary>
/// Weekly Digest page: displays activity summaries including document imports,
/// search trends, collection usage, and conversation highlights.
/// </summary>
public sealed partial class DigestPage : Page
{
    public DigestViewModel ViewModel { get; }

    public DigestPage()
    {
        ViewModel = PageViewModelFactory.Create<DigestViewModel>();
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    /// <summary>Shown when a list of the report has nothing in it.</summary>
    public static Visibility WhenNone(int count) => count == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Opens the report chosen in the history. The list also follows the open report, so the same one is left alone.</summary>
    private void OnReportSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ReportHistoryList.SelectedItem is DigestReportDisplay report && !ReferenceEquals(report, ViewModel.CurrentReport))
        {
            ViewModel.SelectReportCommand.Execute(report);
        }
    }
}
