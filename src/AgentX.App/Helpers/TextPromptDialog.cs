using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Helpers;

/// <summary>What <see cref="TextPromptDialog"/> asks for.</summary>
/// <param name="Title">The dialog's title.</param>
/// <param name="Label">The name of the field.</param>
/// <param name="ConfirmText">The key that takes the text.</param>
/// <param name="CancelText">The key that leaves everything as it was.</param>
public sealed record TextPrompt(string Title, string Label, string ConfirmText, string CancelText)
{
    /// <summary>A sentence above the field that says what the text is for.</summary>
    public string? Message { get; init; }

    public string Placeholder { get; init; } = string.Empty;

    /// <summary>What the field holds to begin with, selected so that typing replaces it.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>True when the text cannot be left empty.</summary>
    public bool IsRequired { get; init; }

    /// <summary>True for a password: the field hides what is typed and nothing is trimmed off.</summary>
    public bool IsPassword { get; init; }

    /// <summary>Why the last answer did not do, or null.</summary>
    public string? Problem { get; init; }
}

/// <summary>Asks for one line of text.</summary>
public static class TextPromptDialog
{
    /// <summary>The text, empty when the field was left empty, or null when the user cancelled.</summary>
    public static async Task<string?> ShowAsync(XamlRoot xamlRoot, TextPrompt prompt)
    {
        var resources = Application.Current.Resources;
        var content = new StackPanel { Spacing = 20, MinWidth = 400 };
        if (prompt.Problem is not null)
        {
            content.Children.Add(new Border
            {
                Style = (Style)resources["InlineErrorBarStyle"],
                Child = new TextBlock
                {
                    Text = prompt.Problem,
                    Style = (Style)resources["BodySmallStyle"],
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        if (prompt.Message is not null)
        {
            content.Children.Add(new TextBlock
            {
                Text = prompt.Message,
                Style = (Style)resources["BodyStyle"],
                TextWrapping = TextWrapping.Wrap
            });
        }

        var dialog = new ContentDialog
        {
            Title = prompt.Title,
            Content = content,
            PrimaryButtonText = prompt.ConfirmText,
            CloseButtonText = prompt.CancelText,
            DefaultButton = ContentDialogButton.Primary
        };

        var answer = () => string.Empty;
        if (prompt.IsPassword)
        {
            var field = new PasswordBox { Header = prompt.Label, PlaceholderText = prompt.Placeholder };
            field.PasswordChanged += (_, _) => AllowConfirm();
            content.Children.Add(field);
            answer = () => field.Password;
        }
        else
        {
            var field = new TextBox
            {
                Header = prompt.Label,
                PlaceholderText = prompt.Placeholder,
                Style = (Style)resources["InputTextBoxStyle"],
                Text = prompt.Text
            };
            field.Loaded += (_, _) => field.SelectAll();
            field.TextChanged += (_, _) => AllowConfirm();
            content.Children.Add(field);
            answer = () => field.Text.Trim();
        }

        AllowConfirm();
        return await dialog.ShowOverAsync(xamlRoot) == ContentDialogResult.Primary ? answer() : null;

        void AllowConfirm() => dialog.IsPrimaryButtonEnabled = !prompt.IsRequired || !string.IsNullOrWhiteSpace(answer());
    }
}
