using AgentX.App.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// A state in words with its LED in front. The lamp reads the untranslated state token, the words are
/// already in the reader's language: colour is never the only carrier of the meaning.
/// </summary>
public sealed partial class StatusLamp : Control
{
    private Led? _lamp;

    public StatusLamp()
    {
        DefaultStyleKey = typeof(StatusLamp);
        IsTabStop = false;
    }

    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(string), typeof(StatusLamp),
        new PropertyMetadata(string.Empty, static (d, _) => ((StatusLamp)d).Show()));

    /// <summary>The state token, for example "connected" or "failed" (see <see cref="StatusToneResolver"/>).</summary>
    public string Status
    {
        get => (string)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StatusLamp), new PropertyMetadata(string.Empty));

    /// <summary>The state as the reader sees it.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly DependencyProperty TextWrappingProperty = DependencyProperty.Register(
        nameof(TextWrapping), typeof(TextWrapping), typeof(StatusLamp), new PropertyMetadata(TextWrapping.NoWrap));

    /// <summary>
    /// Whether words that do not fit go on below or are cut. Words that wrap want the lamp beside
    /// their first line: set <see cref="Control.VerticalContentAlignment"/> to Top as well.
    /// </summary>
    public TextWrapping TextWrapping
    {
        get => (TextWrapping)GetValue(TextWrappingProperty);
        set => SetValue(TextWrappingProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _lamp = GetTemplateChild("PART_Lamp") as Led;
        Show();
    }

    private void Show()
    {
        if (_lamp is null) return;

        _lamp.State = StatusToneResolver.Resolve(Status) switch
        {
            StatusTone.Success => LampState.Go,
            StatusTone.Warning => LampState.Hold,
            StatusTone.Danger => LampState.NoGo,
            StatusTone.Info => LampState.Scope,
            _ => LampState.Off,
        };
    }
}
