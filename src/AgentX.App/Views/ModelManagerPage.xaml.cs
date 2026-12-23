using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

public sealed partial class ModelManagerPage : Page
{
    public ModelManagerViewModel ViewModel { get; }

    /// <summary>The Speech-to-Text Model section (row 5), bound by the XAML.</summary>
    public SpeechModelViewModel SpeechModel => ViewModel.SpeechModel;

    public ModelManagerPage()
    {
        ViewModel = PageViewModelFactory.Create<ModelManagerViewModel>();
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    /// <summary>Lamp of the speech-to-text model: green installed, amber while it downloads, unlit when it is not here.</summary>
    private string SpeechToken(bool isInstalled, bool isDownloading) =>
        isDownloading ? "pending" : isInstalled ? "ready" : "idle";

    /// <summary>The empty list says so only once the models have been read.</summary>
    private Visibility ShowNoModels(bool isLoading, int totalModels, Outcome? whyNotRead) =>
        !isLoading && totalModels == 0 && whyNotRead is null ? Visibility.Visible : Visibility.Collapsed;

    private Visibility HasModels(int totalModels) => totalModels > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// LED tone for the connection dot: GO when linked to Ollama, HOLD amber
    /// when not detected. Mirrors the MDL lamp on the instrument strip so the
    /// page indicator can never contradict the annunciator.
    /// </summary>
    private string ConnectionToken(bool isConnected) => isConnected ? "connected" : "pending";

    /// <summary>
    /// Handles the Set Active Model button click from within the ItemsRepeater DataTemplate.
    /// The model ID is passed via the Button's Tag property.
    /// </summary>
    private void OnSetActiveModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string modelId)
        {
            ViewModel.SetActiveModelCommand.Execute(modelId);
        }
    }

    /// <summary>
    /// Handles the Delete Model button click from within the ItemsRepeater DataTemplate.
    /// The model ID is passed via the Button's Tag property.
    /// </summary>
    private void OnDeleteModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string modelId)
        {
            ViewModel.DeleteModelCommand.Execute(modelId);
        }
    }
}
