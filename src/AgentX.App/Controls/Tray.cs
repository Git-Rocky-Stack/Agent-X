using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// A shallow recess milled into a <see cref="Faceplate"/>. It holds things that belong together.
/// The template is in Themes/Generic.xaml.
/// </summary>
public sealed partial class Tray : ContentControl
{
    public Tray()
    {
        DefaultStyleKey = typeof(Tray);
    }
}
