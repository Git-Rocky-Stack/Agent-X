using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// Dark glass in a black bezel, the same in both modes. Cyan by default, for what the machine
/// reports. <c>AmberDisplayStyle</c> is for what the user set. Anything lit inside one takes a
/// Well* or Lcd* brush, never a plate ink. The template is in Themes/Generic.xaml.
/// </summary>
public sealed partial class Display : ContentControl
{
    public Display()
    {
        DefaultStyleKey = typeof(Display);
    }
}
