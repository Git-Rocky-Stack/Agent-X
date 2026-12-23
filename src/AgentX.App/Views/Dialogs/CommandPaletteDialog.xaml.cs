using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views.Dialogs;

/// <summary>Opens a page or runs an action by a few letters of its name.</summary>
public sealed partial class CommandPaletteDialog : ContentDialog
{
    private readonly FieldOverList _rows;

    public CommandPaletteDialog(CommandPaletteViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _rows = new FieldOverList(SearchBox, ResultsList, row => RunAsync((PaletteEntry)row));
        Loaded += OnLoaded;
    }

    public CommandPaletteViewModel ViewModel { get; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus(FocusState.Programmatic);
        _rows.LightFirst();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.Query = SearchBox.Text;
        _rows.LightFirst();
    }

    private Task RunAsync(PaletteEntry entry)
    {
        Hide();
        return entry.RunAsync();
    }
}
