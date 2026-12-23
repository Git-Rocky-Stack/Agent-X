using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// An <see cref="Led"/> with its name beside it. A fault blinks until it is clicked; any other click
/// raises <see cref="Invoked"/>, which the shell uses to open the page the lamp reports on.
/// </summary>
public sealed partial class LampTile : UserControl
{
    private bool _acknowledged;

    /// <summary>Raised when a blinking fault is clicked.</summary>
    public event EventHandler? Acknowledged;

    /// <summary>Raised on click, Enter or Space, except for the click that acknowledges a fault.</summary>
    public event EventHandler? Invoked;

    public LampTile()
    {
        InitializeComponent();

        Tapped += (_, _) => Activate();
        KeyDown += (_, e) =>
        {
            if (e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)) return;
            Activate();
            e.Handled = true;
        };
    }

    public static readonly DependencyProperty CodeProperty = DependencyProperty.Register(
        nameof(Code), typeof(string), typeof(LampTile),
        new PropertyMetadata(string.Empty, static (d, _) => ((LampTile)d).Show()));

    /// <summary>What the lamp stands for.</summary>
    public string Code
    {
        get => (string)GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(LampState), typeof(LampTile),
        new PropertyMetadata(LampState.Off, static (d, _) =>
        {
            ((LampTile)d)._acknowledged = false;
            ((LampTile)d).Show();
        }));

    public LampState State
    {
        get => (LampState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LampPeer(this);

    private void Show()
    {
        CodeText.Text = Code;
        Lamp.State = State == LampState.Warn && _acknowledged ? LampState.NoGo : State;

        var state = State == LampState.Warn && !_acknowledged ? "Warn, not acknowledged" : State.ToString();
        AutomationProperties.SetName(this, $"{Code} lamp: {state}");
    }

    private void Activate()
    {
        if (State == LampState.Warn && !_acknowledged)
        {
            _acknowledged = true;
            Show();
            Acknowledged?.Invoke(this, EventArgs.Empty);
            return;
        }

        Invoked?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Lets assistive technology press the lamp like the button it behaves as.</summary>
    private sealed partial class LampPeer(LampTile owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        public void Invoke() => owner.Activate();

        protected override object? GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
    }
}
