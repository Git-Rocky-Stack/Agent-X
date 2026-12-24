using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// A plate of brushed aluminium with a socket screw in each corner. One plate is one place: a page,
/// or one pane of a page. Plates sit side by side on the chassis and never inside one another; use
/// <see cref="Tray"/> to group things on a plate. The template is in Themes/Generic.xaml.
/// </summary>
public sealed partial class Faceplate : ContentControl
{
    public Faceplate()
    {
        DefaultStyleKey = typeof(Faceplate);
    }
}
