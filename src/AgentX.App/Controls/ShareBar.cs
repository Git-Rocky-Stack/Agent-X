using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// One part of a whole: its name, what it is made of and its percentage over a segmented bar. The
/// figures stand in columns of their own, so a list of them reads down. The template is in
/// Themes/Generic.xaml.
/// </summary>
public sealed partial class ShareBar : Control
{
    public ShareBar()
    {
        DefaultStyleKey = typeof(ShareBar);
        IsTabStop = false;
    }

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ShareBar), new PropertyMetadata(string.Empty));

    /// <summary>The name of the part.</summary>
    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(
        nameof(Detail), typeof(string), typeof(ShareBar), new PropertyMetadata(string.Empty));

    /// <summary>What the part is made of, in words: "Documents: 3".</summary>
    public string Detail
    {
        get => (string)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public static readonly DependencyProperty FigureProperty = DependencyProperty.Register(
        nameof(Figure), typeof(string), typeof(ShareBar), new PropertyMetadata(string.Empty));

    /// <summary>The percentage as the reader sees it.</summary>
    public string Figure
    {
        get => (string)GetValue(FigureProperty);
        set => SetValue(FigureProperty, value);
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ShareBar), new PropertyMetadata(0d));

    /// <summary>The lit part of the bar, out of a hundred.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }
}
