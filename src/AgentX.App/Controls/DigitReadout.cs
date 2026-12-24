using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>A count on seven-segment digits. Digits in front of the number stay dark, as they do on the real thing. HighContrast shows plain text.</summary>
public sealed partial class DigitReadout : Control
{
    private StackPanel? _digits;
    private TextBlock? _flat;

    public DigitReadout()
    {
        DefaultStyleKey = typeof(DigitReadout);
        IsTabStop = false;
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(int), typeof(DigitReadout),
        new PropertyMetadata(0, static (d, _) => ((DigitReadout)d).Show()));

    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public static readonly DependencyProperty DigitsProperty = DependencyProperty.Register(
        nameof(Digits), typeof(int), typeof(DigitReadout),
        new PropertyMetadata(3, static (d, _) => ((DigitReadout)d).Show()));

    /// <summary>How many digits the readout has. It grows when a number needs more.</summary>
    public int Digits
    {
        get => (int)GetValue(DigitsProperty);
        set => SetValue(DigitsProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _digits = GetTemplateChild("PART_Digits") as StackPanel;
        _flat = GetTemplateChild("PART_Flat") as TextBlock;
        Show();
    }

    private void Show()
    {
        var number = Math.Max(0, Value).ToString(CultureInfo.InvariantCulture);
        AutomationProperties.SetName(this, number);
        if (_flat is not null) _flat.Text = number;
        if (_digits is null) return;

        var shown = number.PadLeft(Digits);
        while (_digits.Children.Count > shown.Length) _digits.Children.RemoveAt(_digits.Children.Count - 1);

        // The art carries a margin for its glow, so neighbouring pictures overlap by that much.
        while (_digits.Children.Count < shown.Length) _digits.Children.Add(new Image { Width = 17, Height = 24, Margin = new Thickness(-3, 0, -3, 0) });
        for (var i = 0; i < shown.Length; i++)
        {
            ((Image)_digits.Children[i]).Source = Art.Get(shown[i] == ' ' ? "digit-blank" : $"digit-{shown[i]}");
        }
    }
}
