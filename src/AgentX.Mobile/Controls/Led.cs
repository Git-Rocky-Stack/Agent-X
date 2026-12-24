using AgentX.Mobile.Models;

namespace AgentX.Mobile.Controls;

/// <summary>An LED in its housing. It is never the only sign of a state: words stand beside it.</summary>
public sealed class Led : Grid
{
    public static readonly BindableProperty ToneProperty = BindableProperty.Create(
        nameof(Tone), typeof(Tone), typeof(Led), Tone.Off, propertyChanged: (led, _, _) => ((Led)led).Show());

    /// <summary>The art carries the light that falls around the lamp, so it is larger than the lamp itself.</summary>
    private const double ArtSize = 64;

    private readonly Image _light = Art("led_housing.png");

    public Led()
    {
        WidthRequest = 16;
        HeightRequest = 16;
        VerticalOptions = LayoutOptions.Start;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Children.Add(Art("led_housing.png"));
        Children.Add(_light);
        Show();
    }

    public Tone Tone
    {
        get => (Tone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    private void Show()
    {
        _light.IsVisible = Tone != Tone.Off;
        if (Tone != Tone.Off)
            _light.Source = Tone switch { Tone.Go => "led_green.png", Tone.Hold => "led_amber.png", _ => "led_red.png" };
    }

    private static Image Art(string source) => new()
    {
        Source = source,
        WidthRequest = ArtSize,
        HeightRequest = ArtSize,
        Margin = new Thickness(-(ArtSize - 16) / 2),
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
    };
}
