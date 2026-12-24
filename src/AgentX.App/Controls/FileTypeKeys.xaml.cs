using System.Windows.Input;
using AgentX.App.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// The bank of keys that narrows a page to one kind of document. The lit key follows
/// <see cref="Filter"/>, and a key the user latches runs <see cref="Command"/> with its value.
/// </summary>
public sealed partial class FileTypeKeys : UserControl
{
    public FileTypeKeys() => InitializeComponent();

    public static readonly DependencyProperty FilterProperty = DependencyProperty.Register(
        nameof(Filter), typeof(string), typeof(FileTypeKeys), new PropertyMetadata(null));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(FileTypeKeys), new PropertyMetadata(null));

    /// <summary>The filter the page works with now; null when it shows every type.</summary>
    public string? Filter
    {
        get => (string?)GetValue(FilterProperty);
        set => SetValue(FilterProperty, value);
    }

    /// <summary>Sets the filter to the value it is given, null for every type.</summary>
    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>A key also reports in when it is lit to match the filter, which changes nothing.</summary>
    private void OnKeyChecked(object sender, RoutedEventArgs e)
    {
        var chosen = FilterKey.ValueOf(sender);
        if (chosen != Filter)
        {
            Command?.Execute(chosen);
        }
    }
}
