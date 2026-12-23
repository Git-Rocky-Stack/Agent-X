using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views.Dialogs;

/// <summary>Edits an annotation's note and color.</summary>
public sealed partial class AnnotationEditDialog : ContentDialog
{
    private readonly AnnotationEdit _edit;

    /// <param name="edit">What the fields hold to begin with.</param>
    /// <param name="colors">The colors to choose from.</param>
    /// <param name="problem">Why the last attempt was not saved, or null.</param>
    public AnnotationEditDialog(AnnotationEdit edit, IReadOnlyList<AnnotationColorOption> colors, string? problem)
    {
        _edit = edit;
        InitializeComponent();

        NoteBox.Text = edit.NoteText;
        NoteBox.Loaded += (_, _) => NoteBox.SelectionStart = NoteBox.Text.Length;
        ColorBox.ItemsSource = colors;
        ColorBox.SelectedItem = colors.FirstOrDefault(
            color => string.Equals(color.Value, edit.Color, StringComparison.OrdinalIgnoreCase));
        Problem.Text = problem ?? string.Empty;
        ProblemBar.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The note and color as they are to be stored, or null when the user cancelled.</summary>
    public async Task<AnnotationEdit?> AskAsync(XamlRoot xamlRoot) =>
        await this.ShowOverAsync(xamlRoot) == ContentDialogResult.Primary
            ? new AnnotationEdit(NoteBox.Text, (ColorBox.SelectedItem as AnnotationColorOption)?.Value ?? _edit.Color)
            : null;
}
