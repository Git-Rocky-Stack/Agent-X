using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views.Dialogs;

/// <summary>Opens a page, a document or a conversation by name.</summary>
public sealed partial class JumpToDialog : ContentDialog
{
    private readonly FieldOverList _rows;

    public JumpToDialog(JumpToViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _rows = new FieldOverList(SearchBox, ResultsList, row => OpenAsync((JumpToItem)row));
        Loaded += OnLoaded;
    }

    public JumpToViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus(FocusState.Programmatic);
        await ViewModel.LoadAsync();
        _rows.LightFirst();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.Query = SearchBox.Text;
        _rows.LightFirst();
    }

    private Task OpenAsync(JumpToItem item)
    {
        Hide();
        return ViewModel.ExecuteAsync(item);
    }
}
