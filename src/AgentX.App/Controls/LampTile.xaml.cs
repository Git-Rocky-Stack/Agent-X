using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// An <see cref="Led"/> with its name beside it. Pointing at it says its state in words, and a click
/// raises <see cref="Invoked"/>, which the shell uses to open the page the lamp reports on.
/// </summary>
public sealed partial class LampTile : UserControl
{
    /// <summary>Raised on click, Enter or Space.</summary>
    public event EventHandler? Invoked;

    public LampTile()
    {
        InitializeComponent();

        Tapped += (_, _) => Invoked?.Invoke(this, EventArgs.Empty);
        KeyDown += (_, e) =>
        {
            if (e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)) return;
            Invoked?.Invoke(this, EventArgs.Empty);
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
        new PropertyMetadata(LampState.Off, static (d, e) => ((LampTile)d).Lamp.State = (LampState)e.NewValue));

    public LampState State
    {
        get => (LampState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(string), typeof(LampTile),
        new PropertyMetadata(string.Empty, static (d, _) => ((LampTile)d).Show()));

    /// <summary>What the light means at this moment, in words.</summary>
    public string Status
    {
        get => (string)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LampPeer(this);

    private void Show()
    {
        CodeText.Text = Code;
        AutomationProperties.SetName(this, Status.Length > 0 ? $"{Code}, {Status}" : Code);
        ToolTipService.SetToolTip(this, Status.Length > 0 ? Status : null);
    }

    /// <summary>Lets assistive technology press the lamp like the button it behaves as.</summary>
    private sealed partial class LampPeer(LampTile owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        public void Invoke() => owner.Invoked?.Invoke(owner, EventArgs.Empty);

        protected override object? GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
    }
}
