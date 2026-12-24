using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Helpers;

/// <summary>
/// Keeps the end of a conversation in view while an answer arrives, and stays put for a reader
/// who has scrolled back. The handlers keep it alive for as long as the page.
/// </summary>
public sealed class TranscriptFollower
{
    /// <summary>How far from its end a transcript still counts as being read at the end.</summary>
    private const double Tolerance = 80;

    private readonly ScrollViewer _viewer;
    private bool _follows = true;

    /// <param name="viewer">The scroll viewer around the transcript.</param>
    /// <param name="transcript">What grows inside it.</param>
    /// <param name="messages">A message added here is shown from its end. Null for a single text.</param>
    public TranscriptFollower(ScrollViewer viewer, FrameworkElement transcript, INotifyCollectionChanged? messages = null)
    {
        _viewer = viewer;
        viewer.ViewChanged += OnViewChanged;
        transcript.SizeChanged += OnTranscriptSizeChanged;
        if (messages is not null)
        {
            messages.CollectionChanged += OnMessagesChanged;
        }
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add)
        {
            _follows = true;
        }
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate)
        {
            _follows = _viewer.ScrollableHeight - _viewer.VerticalOffset <= Tolerance;
        }
    }

    private void OnTranscriptSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_follows && e.NewSize.Height > e.PreviousSize.Height)
        {
            // The new height reaches the scroll viewer after this layout pass
            _viewer.DispatcherQueue.TryEnqueue(() =>
                _viewer.ChangeView(null, _viewer.ScrollableHeight, null, disableAnimation: true));
        }
    }
}
