using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// One figure on a <see cref="Display"/>: what it is, the lit value, and under it whatever the
/// figure needs to be understood. Figures that belong together share one display. The template is in
/// Themes/Generic.xaml.
/// </summary>
public sealed partial class Readout : ContentControl
{
    private FrameworkElement? _value;

    public Readout()
    {
        DefaultStyleKey = typeof(Readout);
    }

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(Readout), new PropertyMetadata(string.Empty));

    /// <summary>What the figure counts. Shown in capitals; write it as an ordinary name.</summary>
    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(Readout),
        new PropertyMetadata(string.Empty, static (d, _) => ((Readout)d).ShowValue()));

    /// <summary>The figure, already formatted. Without one the readout is a label over its content.</summary>
    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _value = GetTemplateChild("PART_Value") as FrameworkElement;
        ShowValue();
    }

    private void ShowValue()
    {
        if (_value is not null) _value.Visibility = string.IsNullOrEmpty(Value) ? Visibility.Collapsed : Visibility.Visible;
    }
}
