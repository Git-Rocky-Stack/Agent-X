using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace AgentX.App.Views;

/// <summary>Questions about the user's documents, their answers, and the passages these cite.</summary>
public sealed partial class AskFilesPage : Page
{
    public AskFilesViewModel ViewModel { get; }

    public AskFilesPage()
    {
        ViewModel = PageViewModelFactory.Create<AskFilesViewModel>();
        InitializeComponent();
        _ = new TranscriptFollower(MessagesScrollViewer, Transcript, ViewModel.Messages);
        Loaded += OnPageLoaded;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync();

        // Ready for typing, unless the page has gone meanwhile
        if (IsLoaded)
        {
            QuestionInputBox.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>Enter asks, Shift+Enter starts a new line.</summary>
    private void QuestionInputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift);
        if (e.Key != VirtualKey.Enter || shift.HasFlag(CoreVirtualKeyStates.Down))
        {
            return;
        }

        e.Handled = true;
        if (ViewModel.AskCommand.CanExecute(null))
        {
            ViewModel.AskCommand.Execute(null);
        }
    }

    /// <summary>
    /// Send, Stop and Clear disappear or go dark when they are used, and such a key takes the
    /// keyboard with it. Clicking one leaves it in the field, ready for the next question.
    /// </summary>
    private void OnConversationKeyClick(object sender, RoutedEventArgs e) =>
        QuestionInputBox.Focus(FocusState.Programmatic);

    private void OnExampleQuestionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Content: string question })
        {
            ViewModel.QuestionText = question;
            QuestionInputBox.Focus(FocusState.Programmatic);
        }
    }

    private void OnOpenVaultClick(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.NavigateToPage("KnowledgeVault");
        }
    }

    private void OnShowSourceClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string filePath })
        {
            ViewModel.ShowSourceCommand.Execute(filePath);
        }
    }

    public static Visibility WhenAny(IReadOnlyList<CitationItem> citations) =>
        citations.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
}
