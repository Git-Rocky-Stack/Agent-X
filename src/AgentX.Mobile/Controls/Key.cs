using System.Windows.Input;

namespace AgentX.Mobile.Controls;

/// <summary>
/// A key with its legend. The touch target is the platform's own button, so TalkBack, a keyboard
/// and a switch device operate it like any other; it is transparent and stands over the drawn face.
/// </summary>
public sealed class Key : Grid
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(Key), string.Empty);

    public static readonly BindableProperty CommandProperty = BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(Key));

    public static readonly BindableProperty CommandParameterProperty = BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(Key));

    public static readonly BindableProperty IsLitProperty = BindableProperty.Create(nameof(IsLit), typeof(bool), typeof(Key), false);

    private readonly KeyFace _face = new();
    private readonly Button _button = new()
    {
        BackgroundColor = Colors.Transparent,
        BorderWidth = 0,
        CornerRadius = 8,
        FontSize = 12,
        FontAttributes = FontAttributes.Bold,
        CharacterSpacing = 1,
        TextTransform = TextTransform.Uppercase,
        LineBreakMode = LineBreakMode.TailTruncation,
        TextColor = Color.FromArgb("#EEF1F4"),
    };

    public Key()
    {
        HeightRequest = 48;
        MinimumWidthRequest = 88;

        _face.SetBinding(KeyFace.IsLitProperty, new Binding(nameof(IsLit), source: this));
        _button.SetBinding(Button.TextProperty, new Binding(nameof(Text), source: this));
        _button.SetBinding(Button.CommandProperty, new Binding(nameof(Command), source: this));
        _button.SetBinding(Button.CommandParameterProperty, new Binding(nameof(CommandParameter), source: this));
        _button.Pressed += (_, _) => Move(isDown: true);
        _button.Released += (_, _) => Move(isDown: false);
        _button.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(IsEnabled))
                Opacity = _button.IsEnabled ? 1 : 0.5;
        };

        Children.Add(_face);
        Children.Add(_button);
        Move(isDown: false);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>Whether this is the one key the page is for.</summary>
    public bool IsLit
    {
        get => (bool)GetValue(IsLitProperty);
        set => SetValue(IsLitProperty, value);
    }

    /// <summary>Makes this a latching key with a slit lamp, as the tab bar's are.</summary>
    internal void Latch(bool isOn)
    {
        _face.HasSlit = true;
        _face.IsOn = isOn;
        _button.FontSize = 11;
        _button.CharacterSpacing = 0.5;
        _button.FontAutoScalingEnabled = false;
        SemanticProperties.SetDescription(_button, isOn ? $"{Text}, open" : Text);
        Move(isDown: false);
    }

    private void Move(bool isDown)
    {
        _face.IsDown = isDown;

        // The legend is centered on the cap, which stands 4 above the middle of its well.
        var shift = isDown || _face.IsOn ? KeyFace.Travel : 0;
        var slit = _face.HasSlit ? 12 : 0;
        _button.Padding = new Thickness(_face.HasSlit ? 4 : 16, slit + (2 * shift), _face.HasSlit ? 4 : 16, 5);
    }
}
