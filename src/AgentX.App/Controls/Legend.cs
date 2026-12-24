using AgentX.App.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace AgentX.App.Controls;

/// <summary>
/// The lettering on a pad, used inside the button templates. Words are set in capitals here, so a
/// button's Content, and with it the name a screen reader speaks, stays as written. A TextBlock given
/// as content lends its words and is followed when they change; anything else is shown as it is.
/// Words too long for their pad go on to a second line. A name the user typed can be any length, so
/// the TextBlock that lends it sets a MaxWidth, and the name ends there.
/// A pad named after something the user typed or a file on disk, a model for one, keeps its case:
/// set <c>Legend.KeepsCase</c> on the button.
/// </summary>
public sealed partial class Legend : Control
{
    private TextBlock? _words;
    private ContentPresenter? _other;
    private TextBlock? _followed;
    private long _followToken;

    public Legend()
    {
        DefaultStyleKey = typeof(Legend);
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(object), typeof(Legend),
        new PropertyMetadata(null, static (d, _) => ((Legend)d).Show()));

    public static readonly DependencyProperty KeepsCaseProperty = DependencyProperty.RegisterAttached(
        "KeepsCase", typeof(bool), typeof(Legend), new PropertyMetadata(false));

    public static bool GetKeepsCase(ButtonBase button) => (bool)button.GetValue(KeepsCaseProperty);

    public static void SetKeepsCase(ButtonBase button, bool value) => button.SetValue(KeepsCaseProperty, value);

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _words = GetTemplateChild("PART_Words") as TextBlock;
        _other = GetTemplateChild("PART_Other") as ContentPresenter;
        if (_words is not null && HorizontalContentAlignment == HorizontalAlignment.Center)
        {
            _words.TextAlignment = TextAlignment.Center;
        }

        Show();
    }

    private void Show()
    {
        if (_words is null || _other is null) return;

        if (_followed is not null)
        {
            _followed.UnregisterPropertyChangedCallback(TextBlock.TextProperty, _followToken);
            _followed = null;
        }

        if (Value is TextBlock text)
        {
            _followed = text;
            _followToken = text.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Set(text.Text));
            _words.MaxWidth = text.MaxWidth;
            _words.TextWrapping = double.IsInfinity(text.MaxWidth) ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap;
            Set(text.Text);
        }
        else if (Value is UIElement element)
        {
            _words.Visibility = Visibility.Collapsed;
            _other.Content = element;
        }
        else
        {
            Set(Value?.ToString() ?? string.Empty);
        }
    }

    private void Set(string words)
    {
        _other!.Content = null;
        _words!.Visibility = Visibility.Visible;
        _words.Text = IsOnAKeyThatKeepsCase() ? words : Capitals.Of(words);
    }

    private bool IsOnAKeyThatKeepsCase()
    {
        DependencyObject? parent = this;
        while (parent is not null and not ButtonBase) parent = VisualTreeHelper.GetParent(parent);
        return parent is ButtonBase button && GetKeepsCase(button);
    }
}
