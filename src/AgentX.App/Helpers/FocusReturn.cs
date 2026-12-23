using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace AgentX.App.Helpers;

/// <summary>
/// Gives keyboard focus back to a key that lost it by being switched off. A key whose command is
/// running is disabled, and the framework then moves focus to whatever stands next to it; when
/// the command was done, someone working by keyboard found themselves on another control.
/// </summary>
internal static class FocusReturn
{
    private static Control? _waiting;
    private static DependencyObject? _standIn;

    /// <summary>Watches every window of the calling thread. Called once, at startup.</summary>
    public static void Attach() => FocusManager.LosingFocus += (_, e) =>
    {
        if (e.OldFocusedElement is ButtonBase { IsEnabled: false } key)
        {
            WhenEnabledAgain(key, e.NewFocusedElement);
        }
    };

    /// <summary>
    /// Focuses <paramref name="control"/> once it is enabled, unless the user has moved on from
    /// <paramref name="standIn"/>, the element that has focus in the meantime.
    /// </summary>
    public static void WhenEnabledAgain(Control control, DependencyObject? standIn)
    {
        if (_waiting is not null)
        {
            _waiting.IsEnabledChanged -= OnIsEnabledChanged;
        }

        _waiting = control;
        _standIn = standIn;
        control.IsEnabledChanged += OnIsEnabledChanged;
    }

    private static void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var control = (Control)sender;
        if (!control.IsEnabled)
        {
            return;
        }

        control.IsEnabledChanged -= OnIsEnabledChanged;
        var standIn = _standIn;
        _waiting = null;
        _standIn = null;

        if (control.IsLoaded && FocusManager.GetFocusedElement(control.XamlRoot) is var focused &&
            (focused is null || ReferenceEquals(focused, standIn)))
        {
            // The page stays where it is: what the key did may just have scrolled its result into view
            control.BringIntoViewRequested += StayPut;
            control.LostFocus += LetGo;
            control.Focus(FocusState.Programmatic);
        }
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
