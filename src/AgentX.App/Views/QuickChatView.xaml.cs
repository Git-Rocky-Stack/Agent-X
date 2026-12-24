using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AgentX.App.Views;

/// <summary>What the Quick Chat window shows: one question, one answer.</summary>
public sealed partial class QuickChatView : UserControl
{
    public QuickChatView(QuickChatViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _ = new TranscriptFollower(AnswerViewer, Answer);
        Loaded += (_, _) => FocusQuestion();
    }

    public QuickChatViewModel ViewModel { get; }

    /// <summary>The strip above the plate that the window is dragged by.</summary>
    public UIElement CaptionStrip => Caption;

    /// <summary>The reader is done with the window.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Puts the cursor in the question field, ready to type over the last question.</summary>
    public void FocusQuestion()
    {
        QuestionField.Focus(FocusState.Programmatic);
        QuestionField.SelectAll();
    }

    private void OnQuestionKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        if (ViewModel.SubmitQueryCommand.CanExecute(null))
        {
            ViewModel.SubmitQueryCommand.Execute(null);
            QuestionField.SelectAll();
        }
    }

    /// <summary>Ask, Stop and Clear disappear when they are used, and would take the focus with them.</summary>
    private void OnKeyClick(object sender, RoutedEventArgs e) => FocusQuestion();

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
