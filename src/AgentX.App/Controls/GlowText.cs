using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace AgentX.App.Controls;

/// <summary>
/// A lit value on a display. The glow is cast from the shape of the letters themselves, in three
/// spreads, and takes its colour from <see cref="Control.Foreground"/>. HighContrast has no glow.
/// </summary>
public sealed partial class GlowText : Control
{
    /// <summary>Blur and strength of each spread, tight to wide.</summary>
    private static readonly (float Blur, float Opacity)[] Spreads = [(2.5f, 0.5f), (9f, 0.8f), (21.6f, 1f)];

    private static readonly AccessibilitySettings Accessibility = new();

    private TextBlock? _text;
    private FrameworkElement? _host;

    public GlowText()
    {
        DefaultStyleKey = typeof(GlowText);
        RegisterPropertyChangedCallback(ForegroundProperty, (_, _) => Light());
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(GlowText),
        new PropertyMetadata(string.Empty, static (d, _) => ((GlowText)d).Light()));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _text = GetTemplateChild("PART_Text") as TextBlock;
        _host = GetTemplateChild("PART_Glow") as FrameworkElement;
        if (_text is not null) _text.SizeChanged += (_, _) => Light();
        Light();
    }

    private void Light()
    {
        if (_text is null || _host is null || _text.ActualWidth <= 0 || _text.ActualHeight <= 0) return;

        if (Accessibility.HighContrast || Foreground is not SolidColorBrush ink)
        {
            ElementCompositionPreview.SetElementChildVisual(_host, null);
            return;
        }

        var compositor = ElementCompositionPreview.GetElementVisual(_host).Compositor;
        var stack = compositor.CreateContainerVisual();
        var mask = _text.GetAlphaMask();

        // The mask is rounded up to whole pixels. Fitted uniformly it would shrink towards the
        // middle, and the glow of a long line would drift away from its letters.
        if (mask is CompositionSurfaceBrush surface) surface.Stretch = CompositionStretch.Fill;

        foreach (var (blur, opacity) in Spreads)
        {
            var shadow = compositor.CreateDropShadow();
            shadow.Color = ink.Color;
            shadow.BlurRadius = blur;
            shadow.Opacity = opacity;
            shadow.Mask = mask;

            var sprite = compositor.CreateSpriteVisual();
            sprite.Size = new Vector2((float)_text.ActualWidth, (float)_text.ActualHeight);
            sprite.Shadow = shadow;
            stack.Children.InsertAtTop(sprite);
        }

        ElementCompositionPreview.SetElementChildVisual(_host, stack);
    }
}
