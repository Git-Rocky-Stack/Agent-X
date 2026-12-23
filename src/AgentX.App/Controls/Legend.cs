using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// The lettering on a pad, used inside the button templates. Words are set in capitals here, so a
/// button's Content, and with it the name a screen reader speaks, stays as written. A TextBlock given
/// as content lends its words and is followed when they change; anything else is shown as it is.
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
        _words.Text = words.ToUpper(CultureInfo.CurrentUICulture);
    }
}
