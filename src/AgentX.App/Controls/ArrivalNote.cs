using System.Windows.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace AgentX.App.Controls;

/// <summary>
/// Says why the page opened where it did, when another page sent the reader here, until it is
/// dismissed. It takes no room while there is nothing to say, and scrolls itself into view when there
/// is. Its content is an action beside Dismiss.
/// </summary>
public sealed partial class ArrivalNote : ContentControl
{
    /// <summary>Air kept above the note, and room for the first item under it, when it scrolls into view.</summary>
    private const double Headroom = 24, FollowingItem = 200;

    public ArrivalNote()
    {
        DefaultStyleKey = typeof(ArrivalNote);
        IsTabStop = false;
        Visibility = Visibility.Collapsed;
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(ArrivalNote),
        new PropertyMetadata(string.Empty, static (d, _) => ((ArrivalNote)d).Show()));

    /// <summary>What was opened, and from where.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly DependencyProperty DismissCommandProperty = DependencyProperty.Register(
        nameof(DismissCommand), typeof(ICommand), typeof(ArrivalNote), new PropertyMetadata(null));

    public ICommand? DismissCommand
    {
        get => (ICommand?)GetValue(DismissCommandProperty);
        set => SetValue(DismissCommandProperty, value);
    }

    private void Show()
    {
        if (string.IsNullOrEmpty(Text))
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;

        // After the page has laid out what it loaded. The note may stand below the first screen, and
        // what it speaks of stands right under it: both have to come into view.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            StartBringIntoView(new BringIntoViewOptions { TargetRect = new Rect(0, -Headroom, ActualWidth, Headroom + ActualHeight + FollowingItem) }));
    }
}
