using AgentX.Mobile.Models;

namespace AgentX.Mobile.Controls;

/// <summary>A <see cref="Notice"/> as an LED with its words beside it. It takes no room without one, and TalkBack reads each new one.</summary>
public sealed class NoticeLine : Grid
{
    public static readonly BindableProperty NoticeProperty = BindableProperty.Create(
        nameof(Notice), typeof(Notice), typeof(NoticeLine), propertyChanged: (line, _, _) => ((NoticeLine)line).Show());

    private readonly Led _led = new() { Margin = new Thickness(0, 2, 0, 0) };
    private readonly Label _words = new();

    public NoticeLine()
    {
        ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)];
        ColumnSpacing = 16;
        this.Add(_led, 0);
        this.Add(_words, 1);
        Show();
    }

    public Notice? Notice
    {
        get => (Notice?)GetValue(NoticeProperty);
        set => SetValue(NoticeProperty, value);
    }

    private void Show()
    {
        IsVisible = Notice is not null;
        if (Notice is not { } notice)
            return;

        _led.Tone = notice.Tone;
        _words.Text = notice.Text;
        SemanticScreenReader.Default.Announce(notice.Text);
    }
}
