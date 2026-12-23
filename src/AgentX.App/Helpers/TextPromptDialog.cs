using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Helpers;

/// <summary>Asks for one line of text, with a sentence above the field that says what it is for.</summary>
public static class TextPromptDialog
{
    /// <summary>The trimmed text, empty when the field was left empty, or null when the user cancelled.</summary>
    public static async Task<string?> ShowAsync(
        XamlRoot xamlRoot, string title, string message, string label, string placeholder, string confirm, string cancel)
    {
        var resources = Application.Current.Resources;
        var field = new TextBox
        {
            Header = label,
            PlaceholderText = placeholder,
            Style = (Style)resources["InputTextBoxStyle"]
        };
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new StackPanel
            {
                Spacing = 20,
                MinWidth = 400,
                Children =
                {
                    new TextBlock { Text = message, Style = (Style)resources["BodyStyle"], TextWrapping = TextWrapping.Wrap },
                    field
                }
            },
            PrimaryButtonText = confirm,
            CloseButtonText = cancel,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,

            // The popup layer is outside the tree the shift is set on (see ConfirmationDialog)
            RequestedTheme = (xamlRoot.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary ? field.Text.Trim() : null;
    }
}
