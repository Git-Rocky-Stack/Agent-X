using System.Windows.Input;

namespace AgentX.Mobile.Controls;

/// <summary>
/// A page of the app: one plate with the page's title engraved on it, an optional key at the end of
/// the title's line, and the bank of tab keys below. Its look is the PlatePage style in App.xaml.
/// </summary>
public class PlatePage : ContentPage
{
    public static readonly BindableProperty KeyTextProperty = BindableProperty.Create(nameof(KeyText), typeof(string), typeof(PlatePage), string.Empty);

    public static readonly BindableProperty KeyCommandProperty = BindableProperty.Create(nameof(KeyCommand), typeof(ICommand), typeof(PlatePage));

    public string KeyText
    {
        get => (string)GetValue(KeyTextProperty);
        set => SetValue(KeyTextProperty, value);
    }

    public ICommand? KeyCommand
    {
        get => (ICommand?)GetValue(KeyCommandProperty);
        set => SetValue(KeyCommandProperty, value);
    }
}
