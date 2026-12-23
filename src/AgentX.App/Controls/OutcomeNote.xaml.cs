using AgentX.App.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace AgentX.App.Controls;

/// <summary>
/// Says how an action ended, beside the key that started it: a lamp with words when it worked,
/// an error bar when it did not, nothing while there is nothing to say. It scrolls itself into
/// view and is read out, so a result is not missed below the edge of the window.
/// </summary>
public sealed partial class OutcomeNote : UserControl
{
    public OutcomeNote() => InitializeComponent();

    public static readonly DependencyProperty OutcomeProperty = DependencyProperty.Register(
        nameof(Outcome), typeof(Outcome), typeof(OutcomeNote),
        new PropertyMetadata(null, static (d, _) => ((OutcomeNote)d).Show()));

    public Outcome? Outcome
    {
        get => (Outcome?)GetValue(OutcomeProperty);
        set => SetValue(OutcomeProperty, value);
    }

    private void Show()
    {
        if (Outcome is not { } outcome)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        Lamp.Status = outcome.Status;
        Lamp.Text = outcome.Text;
        Detail.Text = outcome.Detail;
        Detail.Visibility = outcome.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FailureText.Text = outcome.Text;
        Result.Visibility = outcome.IsFailure ? Visibility.Collapsed : Visibility.Visible;
        Failure.Visibility = outcome.IsFailure ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Visibility.Visible;

        if (IsLoaded)
        {
            // Work that has just been started is watched from its key; only its end may move the page.
            if (!outcome.IsWorking)
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ScrollIntoView);

            FrameworkElementAutomationPeer.CreatePeerForElement(FailureText)?.RaiseNotificationEvent(
                KindOf(outcome),
                AutomationNotificationProcessing.ImportantMostRecent,
                outcome.Detail.Length > 0 ? $"{outcome.Text}. {outcome.Detail}" : outcome.Text,
                nameof(OutcomeNote));
        }
    }

    private const double SpaceBelow = 24;

    /// <summary>
    /// Asked for only when the note has its size: a page that is still being laid out would scroll
    /// to where the note was before it had anything to say. The space below keeps it off the edge.
    /// </summary>
    private void ScrollIntoView()
    {
        UpdateLayout();
        StartBringIntoView(new BringIntoViewOptions
        {
            TargetRect = new Rect(0, 0, ActualWidth, ActualHeight + SpaceBelow),
        });
    }

    private static AutomationNotificationKind KindOf(Outcome outcome) => outcome switch
    {
        { IsFailure: true } => AutomationNotificationKind.ActionAborted,
        { IsWorking: true } => AutomationNotificationKind.Other,
        _ => AutomationNotificationKind.ActionCompleted,
    };
}
