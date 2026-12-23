using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AgentX.App.Views.Dialogs;

/// <summary>Opens a page, a document or a conversation by name.</summary>
public sealed partial class JumpToDialog : ContentDialog
{
    public JumpToDialog(JumpToViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public JumpToViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus(FocusState.Programmatic);
        await ViewModel.LoadAsync();
        SelectFirst();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.Query = SearchBox.Text;
        SelectFirst();
    }

    /// <summary>The field keeps the focus: the arrows move the lit row and Enter opens it.</summary>
    private async void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                e.Handled = true;
                await OpenAsync(ResultsList.SelectedItem as JumpToItem);
                break;
            case VirtualKey.Down:
                e.Handled = true;
                MoveSelection(1);
                break;
            case VirtualKey.Up:
                e.Handled = true;
                MoveSelection(-1);
                break;
        }
    }

    private async void OnResultClick(object sender, ItemClickEventArgs e) =>
        await OpenAsync(e.ClickedItem as JumpToItem);

    private void SelectFirst() => ResultsList.SelectedIndex = ViewModel.Results.Count > 0 ? 0 : -1;

    private void MoveSelection(int step)
    {
        var count = ViewModel.Results.Count;
        if (count == 0) return;

        ResultsList.SelectedIndex = (ResultsList.SelectedIndex + step + count) % count;
        ResultsList.ScrollIntoView(ResultsList.SelectedItem);
    }

    private async Task OpenAsync(JumpToItem? item)
    {
        if (item is null) return;

        Hide();
        await ViewModel.ExecuteAsync(item);
    }
}
