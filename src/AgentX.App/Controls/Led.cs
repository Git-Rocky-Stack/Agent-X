using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI.ViewManagement;

namespace AgentX.App.Controls;

/// <summary>What an LED says. The colour never carries it alone: a word always stands beside the light.</summary>
public enum LampState
{
    /// <summary>Dark: nothing to report.</summary>
    Off,

    /// <summary>Green: running, healthy, on.</summary>
    Go,

    /// <summary>Amber: waiting, or worth a look.</summary>
    Hold,

    /// <summary>Red, blinking: a fault nobody has acknowledged.</summary>
    Warn,

    /// <summary>Red, steady: a fault that has been seen, or that ended the work.</summary>
    NoGo,

    /// <summary>Blue: working on it, or selected.</summary>
    Scope,
}

/// <summary>
/// A domed LED in a chrome collar. It strikes with three quick flashes as it comes on, then holds
/// steady; only an unacknowledged fault, or work in progress when <see cref="IsBusy"/> is set, keeps
/// blinking. With animations turned off in Windows it simply changes.
/// </summary>
public sealed partial class Led : Control
{
    private static readonly UISettings Settings = new();

    /// <summary>The strike: brightness over time in milliseconds.</summary>
    private static readonly (int At, double Level)[] StrikeKeys =
        [(0, 0.1), (66, 1), (154, 0.15), (264, 1), (352, 0.2), (462, 1)];

    private static readonly (int At, double Level)[] BlinkKeys = [(0, 1), (667, 1), (678, 0.18), (1150, 0.18)];

    private Image? _lit;
    private FrameworkElement? _flatDisc;
    private FrameworkElement? _flatCall;
    private Storyboard? _motion;

    public Led()
    {
        DefaultStyleKey = typeof(Led);
        IsTabStop = false;
        Loaded += (_, _) => Show(strike: false);
        Unloaded += (_, _) => _motion?.Stop();
    }

    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(LampState), typeof(Led),
        new PropertyMetadata(LampState.Off, static (d, e) => ((Led)d).Show(strike: (LampState)e.OldValue == LampState.Off)));

    public LampState State
    {
        get => (LampState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
        nameof(IsBusy), typeof(bool), typeof(Led),
        new PropertyMetadata(false, static (d, _) => ((Led)d).Show(strike: true)));

    /// <summary>Blinks for as long as work is going on.</summary>
    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    private static bool AnimationsEnabled
    {
        get
        {
            try { return Settings.AnimationsEnabled; }
            catch (Exception) { return true; } // Not readable in every host; the default is on.
        }
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _lit = GetTemplateChild("PART_Lit") as Image;
        _flatDisc = GetTemplateChild("PART_Flat") as FrameworkElement;
        _flatCall = GetTemplateChild("PART_FlatCall") as FrameworkElement;
        Show(strike: false);
    }

    private void Show(bool strike)
    {
        if (_lit is null || _flatDisc is null || _flatCall is null) return;

        _motion?.Stop();
        _motion = null;

        var colour = State switch
        {
            LampState.Go => "green",
            LampState.Hold => "amber",
            LampState.Warn or LampState.NoGo => "red",
            LampState.Scope => "blue",
            _ => null,
        };

        var calls = State is LampState.Hold or LampState.Warn or LampState.NoGo;
        var (flat, other) = calls ? (_flatCall, _flatDisc) : (_flatDisc, _flatCall);
        other.Opacity = 0;
        _lit.Opacity = flat.Opacity = colour is null ? 0 : 1;
        if (colour is null) return;

        _lit.Source = Art.Get($"led-{colour}");
        if (!AnimationsEnabled) return;

        if (IsBusy || State == LampState.Warn) Play(flat, BlinkKeys, RepeatBehavior.Forever);
        else if (strike && IsLoaded) Play(flat, StrikeKeys, new RepeatBehavior(1));
    }

    private void Play(FrameworkElement flat, (int At, double Level)[] keys, RepeatBehavior repeat)
    {
        _motion = new Storyboard { RepeatBehavior = repeat };
        foreach (var target in new DependencyObject[] { _lit!, flat })
        {
            var brightness = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(keys[^1].At) };
            foreach (var (at, level) in keys)
            {
                brightness.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(at), Value = level });
            }

            Storyboard.SetTarget(brightness, target);
            Storyboard.SetTargetProperty(brightness, "Opacity");
            _motion.Children.Add(brightness);
        }

        _motion.Begin();
    }
}

/// <summary>The hardware pictures, decoded once and shared by every part that shows them.</summary>
internal static class Art
{
    private static readonly Dictionary<string, BitmapImage> Pictures = [];

    /// <summary>UI thread only, like every BitmapImage.</summary>
    public static BitmapImage Get(string name)
    {
        if (!Pictures.TryGetValue(name, out var picture))
        {
            picture = new BitmapImage(new Uri($"ms-appx:///Assets/Hardware/{name}.png"));
            Pictures[name] = picture;
        }

        return picture;
    }
}
