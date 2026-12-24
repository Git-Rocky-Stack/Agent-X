using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Serilog;

namespace AgentX.App.Helpers;

/// <summary>The one way this app opens a dialog.</summary>
public static class DialogHost
{
    /// <summary>
    /// Shows <paramref name="dialog"/> over the window of <paramref name="xamlRoot"/>. A window
    /// holds one dialog at a time and throws on a second, which a shortcut such as Ctrl+P could
    /// ask for at any moment: the second is then not shown and counts as cancelled.
    /// </summary>
    public static async Task<ContentDialogResult> ShowOverAsync(this ContentDialog dialog, XamlRoot xamlRoot)
    {
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).Any(popup => popup.Child is ContentDialog))
        {
            Log.Debug("A dialog is already open; {Dialog} was not shown", dialog.GetType().Name);
            return ContentDialogResult.None;
        }

        dialog.XamlRoot = xamlRoot;

        // The dialog opens in the window's popup layer, outside the tree ThemeService sets the
        // shift on, so it takes the theme of the window's root. High contrast still selects the
        // system theme dictionary whatever is requested.
        dialog.RequestedTheme = (xamlRoot.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;
        var opener = FocusManager.GetFocusedElement(xamlRoot) as Control;
        var result = await dialog.ShowAsync();
        if (opener is { IsEnabled: false, IsLoaded: true })
        {
            // Its command is still running, so the dialog could not give focus back to it
            FocusReturn.WhenEnabledAgain(opener, FocusManager.GetFocusedElement(xamlRoot) as DependencyObject);
        }

        return result;
    }
}
