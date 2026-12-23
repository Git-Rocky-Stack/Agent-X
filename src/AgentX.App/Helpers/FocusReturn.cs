using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace AgentX.App.Helpers;

/// <summary>
/// Gives keyboard focus back to a key or field that lost it by being switched off. A key whose
/// command is running is disabled, and the framework then moves focus to whatever comes next on
/// the page; when the command was done, someone working by keyboard found themselves on another
/// control. While the command runs, focus waits on the next key of the same row, so that the
/// Cancel beside a Run is one press away; when that key goes away again, focus still belongs to
/// the first.
/// </summary>
internal static class FocusReturn
{
    /// <summary>Switched off while they had focus. More than one when a Cancel is pressed during a Run.</summary>
    private static readonly List<Control> Waiting = [];

    /// <summary>Has focus only because the framework, or this class, put it there.</summary>
    private static DependencyObject? _standIn;

    /// <summary>Where focus went when the stand-in was taken off the page.</summary>
    private static DependencyObject? _afterStandIn;

    /// <summary>
    /// The focused key was switched off and kept focus, as the framework sometimes lets it. When it
    /// does move focus on, it does so before it reports that the key is off.
    /// </summary>
    private static bool _keptWhileOff;

    /// <summary>Watches every window of the calling thread. Called once, at startup.</summary>
    public static void Attach()
    {
        FocusManager.GotFocus += (_, e) =>
        {
            _keptWhileOff = false;
            if (e.NewFocusedElement is Control control)
            {
                control.IsEnabledChanged -= OnFocusedIsEnabledChanged;
                control.IsEnabledChanged += OnFocusedIsEnabledChanged;
            }
        };
        FocusManager.LosingFocus += OnLosingFocus;
    }

    private static void OnFocusedIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        _keptWhileOff = e.NewValue is false;

    private static void OnLosingFocus(object? sender, LosingFocusEventArgs e)
    {
        if (e.OldFocusedElement is Control old)
        {
            old.IsEnabledChanged -= OnFocusedIsEnabledChanged;
        }

        if (e.OldFocusedElement is Control { IsEnabled: false } control)
        {
            if (_keptWhileOff)
            {
                // Nobody took focus away: this is the user moving on
                return;
            }

            if (ReferenceEquals(control, _standIn) && Waiting.Count > 0)
            {
                // It never had focus of its own: focus moves on, and still belongs to the first
                StandIn(e.NewFocusedElement);
            }
            else
            {
                WhenEnabledAgain(control, e.NewFocusedElement);
            }

            var owner = Waiting[^1];
            owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => WaitBeside(owner));
        }
        else if (Waiting.Count > 0 && ReferenceEquals(e.OldFocusedElement, _standIn) && !IsOnThePage(_standIn))
        {
            StandIn(e.NewFocusedElement);
        }
        else if (ReferenceEquals(e.OldFocusedElement, _standIn))
        {
            _afterStandIn = e.NewFocusedElement;
        }
    }

    /// <summary>
    /// Focuses <paramref name="control"/> once it is enabled, unless the user has moved on from
    /// <paramref name="standIn"/>, the element that has focus in the meantime.
    /// </summary>
    public static void WhenEnabledAgain(Control control, DependencyObject? standIn)
    {
        Waiting.RemoveAll(waiting =>
        {
            var over = ReferenceEquals(waiting, control) || !waiting.IsLoaded;
            if (over)
            {
                waiting.IsEnabledChanged -= OnIsEnabledChanged;
            }

            return over;
        });

        Waiting.Add(control);
        control.IsEnabledChanged += OnIsEnabledChanged;
        StandIn(standIn);
    }

    private static void StandIn(DependencyObject? element)
    {
        _standIn = element;
        _afterStandIn = null;
    }

    /// <summary>
    /// False when the element, or something it is part of, was hidden, or when its list was filled
    /// anew: a repeater keeps the rows it no longer shows, so they do not count as unloaded.
    /// </summary>
    private static bool IsOnThePage(DependencyObject? element)
    {
        for (var current = element as UIElement; current is not null;)
        {
            if (current.Visibility == Visibility.Collapsed)
            {
                return false;
            }

            var parent = VisualTreeHelper.GetParent(current) as UIElement;
            if (parent is ItemsRepeater repeater && repeater.GetElementIndex(current) < 0)
            {
                return false;
            }

            current = parent;
        }

        return true;
    }

    /// <summary>Moves focus from wherever the framework sent it to the next key in the row, when there is one.</summary>
    private static void WaitBeside(Control control)
    {
        if (control.IsEnabled || !control.IsLoaded || !HasStandInFocus(control.XamlRoot) ||
            VisualTreeHelper.GetParent(control) is not Panel row)
        {
            return;
        }

        var next = row.Children
            .SkipWhile(child => !ReferenceEquals(child, control))
            .Skip(1)
            .OfType<Control>()
            .FirstOrDefault(key => key is { IsEnabled: true, Visibility: Visibility.Visible });
        if (next is not null && !ReferenceEquals(next, _standIn))
        {
            FocusInPlace(next);
            StandIn(next);
        }
    }

    private static bool HasStandInFocus(XamlRoot root) =>
        FocusManager.GetFocusedElement(root) is var focused &&
        (focused is null || ReferenceEquals(focused, _standIn) ||
         (ReferenceEquals(focused, _afterStandIn) && _standIn is FrameworkElement { IsLoaded: false }));

    private static void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var control = (Control)sender;
        if (!control.IsEnabled)
        {
            return;
        }

        control.IsEnabledChanged -= OnIsEnabledChanged;
        Waiting.Remove(control);
        if (control.IsLoaded && HasStandInFocus(control.XamlRoot))
        {
            FocusInPlace(control);
            StandIn(control);
        }
    }

    /// <summary>
    /// The page stays where it is: what the key did may just have scrolled its result into view.
    /// </summary>
    private static void FocusInPlace(Control control)
    {
        control.BringIntoViewRequested += StayPut;
        control.LostFocus += LetGo;
        control.Focus(FocusState.Programmatic);
    }

    private static void StayPut(UIElement sender, BringIntoViewRequestedEventArgs e)
    {
        e.Handled = true;
        sender.BringIntoViewRequested -= StayPut;
    }

    private static void LetGo(object sender, RoutedEventArgs e)
    {
        var control = (Control)sender;
        control.BringIntoViewRequested -= StayPut;
        control.LostFocus -= LetGo;
    }
}
