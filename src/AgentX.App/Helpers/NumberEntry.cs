using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Globalization.NumberFormatting;
using Windows.System;

namespace AgentX.App.Helpers;

/// <summary>
/// What every number field does while it is typed in. On its own a NumberBox takes a number only
/// when the field is left, so a Save key that waits for a change stayed dark until then; and a
/// field left empty held no number at all, which reached the settings as a huge negative one.
/// </summary>
public static class NumberEntry
{
    /// <summary>Set by the NumberBox style.</summary>
    public static readonly DependencyProperty CommitsWhileTypingProperty = DependencyProperty.RegisterAttached(
        "CommitsWhileTyping", typeof(bool), typeof(NumberEntry), new PropertyMetadata(false, OnCommitsWhileTypingChanged));

    public static bool GetCommitsWhileTyping(NumberBox box) => (bool)box.GetValue(CommitsWhileTypingProperty);

    public static void SetCommitsWhileTyping(NumberBox box, bool value) => box.SetValue(CommitsWhileTypingProperty, value);

    private static void OnCommitsWhileTypingChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not NumberBox box)
        {
            return;
        }

        box.GotFocus -= OnGotFocus;
        if (e.NewValue is true)
        {
            box.GotFocus += OnGotFocus;
        }
    }

    // The field is a part of the template, which a field that is not shown yet does not have.
    private static void OnGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox field)
        {
            StopWatching(field);
            field.TextChanged += OnTyped;
            field.LosingFocus += OnLeaving;
            field.KeyDown += OnKeyDown;
        }
    }

    private static void StopWatching(TextBox field)
    {
        field.TextChanged -= OnTyped;
        field.LosingFocus -= OnLeaving;
        field.KeyDown -= OnKeyDown;
    }

    /// <summary>A number out of range waits: it may be the beginning of one that is in range.</summary>
    private static void OnTyped(object sender, TextChangedEventArgs e)
    {
        var field = (TextBox)sender;
        if (BoxOf(field) is { } box
            && box.NumberFormatter is INumberParser parser
            && parser.ParseDouble(field.Text.Trim()) is { } typed
            && typed >= box.Minimum
            && typed <= box.Maximum
            && !typed.Equals(box.Value))
        {
            box.Value = typed;
        }
    }

    private static void OnLeaving(UIElement sender, LosingFocusEventArgs e)
    {
        var field = (TextBox)sender;
        StopWatching(field);
        RestoreWhenEmpty(field);
    }

    private static void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            RestoreWhenEmpty((TextBox)sender);
        }
    }

    private static void RestoreWhenEmpty(TextBox field)
    {
        if (string.IsNullOrWhiteSpace(field.Text) && BoxOf(field) is { } box && !double.IsNaN(box.Value))
        {
            field.Text = box.NumberFormatter.FormatDouble(box.Value);
        }
    }

    private static NumberBox? BoxOf(TextBox field)
    {
        DependencyObject? parent = field;
        while (parent is not null and not NumberBox)
        {
            parent = VisualTreeHelper.GetParent(parent);
        }

        return parent as NumberBox;
    }
}
