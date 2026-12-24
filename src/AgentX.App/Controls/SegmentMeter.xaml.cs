using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace AgentX.App.Controls;

/// <summary>
/// LED segments that light from the left: green to 60 percent, amber to 85, red above. Dark segments
/// stay visible, so an empty meter still reads as a meter.
/// </summary>
public sealed partial class SegmentMeter : UserControl
{
    private static readonly UISettings UiSettings = new();

    private (Image Light, string Shown)[] _segments = [];
    private double _displayedValue;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _ballisticsTimer;

    public SegmentMeter()
    {
        InitializeComponent();
        Loaded += (_, _) => { BuildSegments(); SnapOrAnimate(); };
        Unloaded += (_, _) => StopBallistics();
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(SegmentMeter),
        new PropertyMetadata(0d, static (d, _) => ((SegmentMeter)d).SnapOrAnimate()));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(SegmentMeter),
        new PropertyMetadata(100d, static (d, _) => ((SegmentMeter)d).SnapOrAnimate()));

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public static readonly DependencyProperty SegmentCountProperty = DependencyProperty.Register(
        nameof(SegmentCount), typeof(int), typeof(SegmentMeter),
        new PropertyMetadata(12, static (d, _) => { var m = (SegmentMeter)d; m.BuildSegments(); m.SnapOrAnimate(); }));

    public int SegmentCount
    {
        get => (int)GetValue(SegmentCountProperty);
        set => SetValue(SegmentCountProperty, value);
    }

    public static readonly DependencyProperty HighIsGoodProperty = DependencyProperty.Register(
        nameof(HighIsGood), typeof(bool), typeof(SegmentMeter),
        new PropertyMetadata(false, static (d, _) => ((SegmentMeter)d).Render()));

    /// <summary>
    /// True when a full meter is the goal (percent indexed) rather than a limit (memory in use):
    /// every lit segment then stays GO instead of climbing through HOLD into the red zone.
    /// </summary>
    public bool HighIsGood
    {
        get => (bool)GetValue(HighIsGoodProperty);
        set => SetValue(HighIsGoodProperty, value);
    }

    private static bool AnimationsEnabled
    {
        get
        {
            try { return UiSettings.AnimationsEnabled; }
            catch { return true; }
        }
    }

    private void BuildSegments()
    {
        var count = Math.Max(1, SegmentCount);
        SegmentHost.Children.Clear();
        SegmentHost.ColumnDefinitions.Clear();
        _segments = new (Image, string)[count];
        for (var i = 0; i < count; i++)
        {
            SegmentHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dark = new Image { Source = Art.Get("seg-off"), Stretch = Stretch.Fill };

            // The lit picture carries its own glow, a quarter of its size on every side.
            var light = new Image { Stretch = Stretch.Fill, Margin = new Thickness(-6, -5, -6, -5), Opacity = 0 };
            Grid.SetColumn(dark, i);
            Grid.SetColumn(light, i);
            SegmentHost.Children.Add(dark);
            SegmentHost.Children.Add(light);
            _segments[i] = (light, string.Empty);
        }
    }

    private void SnapOrAnimate()
    {
        if (_segments.Length == 0) return;

        if (!AnimationsEnabled)
        {
            _displayedValue = Value;
            Render();
            return;
        }

        // IEC-style ballistics: exponential approach, ~95% in 300ms.
        if (_ballisticsTimer is null)
        {
            _ballisticsTimer = DispatcherQueue.CreateTimer();
            _ballisticsTimer.Interval = TimeSpan.FromMilliseconds(33);
            _ballisticsTimer.Tick += (_, _) =>
            {
                var target = Value;
                var delta = target - _displayedValue;
                if (Math.Abs(delta) < 0.5)
                {
                    _displayedValue = target;
                    Render();
                    StopBallistics();
                    return;
                }
                _displayedValue += delta * 0.28; // tau ~ 100ms at 33ms ticks
                Render();
            };
        }
        _ballisticsTimer.Start();
    }

    private void StopBallistics() => _ballisticsTimer?.Stop();

    private void Render()
    {
        var max = Maximum <= 0 ? 100d : Maximum;
        var fraction = Math.Clamp(_displayedValue / max, 0d, 1d);
        FlatLit.Width = new GridLength(fraction, GridUnitType.Star);
        FlatDark.Width = new GridLength(1 - fraction, GridUnitType.Star);
        var lit = (int)Math.Round(fraction * _segments.Length);
        for (var i = 0; i < _segments.Length; i++)
        {
            var zone = (i + 1) / (double)_segments.Length;
            var shown = i >= lit ? string.Empty : HighIsGood || zone <= 0.6 ? "green" : zone <= 0.85 ? "amber" : "red";
            var (light, before) = _segments[i];
            if (shown == before) continue;

            light.Opacity = shown.Length > 0 ? 1 : 0;
            if (shown.Length > 0) light.Source = Art.Get($"seg-{shown}");
            _segments[i] = (light, shown);
        }
    }
}
