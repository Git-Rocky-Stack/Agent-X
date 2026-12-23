using AgentX.Core.Services.Localization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.ApplicationModel.DataTransfer;

namespace AgentX.App.Controls;

/// <summary>
/// A key that puts text on the clipboard and says on itself, for a moment, whether that worked.
/// Every key that copies is one of these: another program can hold the clipboard, and writing to
/// it then throws.
/// </summary>
public sealed partial class CopyButton : Button
{
    private static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(1.5);

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(CopyButton), new PropertyMetadata(string.Empty));

    private DispatcherQueueTimer? _timer;
    private object? _label;

    public CopyButton() => Click += OnClick;

    /// <summary>What is copied.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// Fetches the text when the key is pressed, where it is not at hand before that. When it
    /// gives nothing, nothing is copied, and whoever fetched it says why.
    /// </summary>
    public Func<Task<string?>>? FetchText { get; set; }

    private async void OnClick(object sender, RoutedEventArgs e)
    {
        var text = FetchText is null ? Text : await FetchText();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var localization = App.GetService<ILocalizationService>();
        if (TryCopy(text))
        {
            Say(localization.GetString("Copy_Done"), AutomationNotificationKind.ActionCompleted);
        }
        else
        {
            Say(localization.GetString("Copy_Failed"), AutomationNotificationKind.ActionAborted);
        }
    }

    private static bool TryCopy(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The clipboard could not be written");
            return false;
        }
    }

    private void Say(string text, AutomationNotificationKind kind)
    {
        // The keys beside this one stay where they are while its label is shorter
        MinWidth = Math.Max(MinWidth, ActualWidth);
        _label ??= Content;
        Content = text;

        if (_timer is null)
        {
            _timer = DispatcherQueue.CreateTimer();
            _timer.Interval = ShownFor;
            _timer.IsRepeating = false;
            _timer.Tick += (_, _) =>
            {
                Content = _label;
                _label = null;
                ClearValue(MinWidthProperty);
            };
        }

        _timer.Start();

        FrameworkElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(
            kind, AutomationNotificationProcessing.ImportantMostRecent, text, nameof(CopyButton));
    }
}
