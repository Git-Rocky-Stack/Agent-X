using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views.Dialogs;

/// <summary>Asks where a collection should go, or says why it can go nowhere.</summary>
public sealed partial class MoveCollectionDialog : ContentDialog
{
    public MoveCollectionDialog(CollectionMoveRequest request)
    {
        InitializeComponent();

        CollectionName.Text = request.Name;
        if (request.Destinations.Count > 0)
        {
            DestinationBox.ItemsSource = request.Destinations;
            DestinationBox.SelectedIndex = 0;
        }
        else
        {
            DestinationBox.Visibility = Visibility.Collapsed;
            Nowhere.Visibility = Visibility.Visible;
            PrimaryButtonText = string.Empty;
        }
    }

    /// <summary>The place that was chosen, or null when the user cancelled.</summary>
    public async Task<CollectionMoveDestination?> AskAsync(XamlRoot xamlRoot) =>
        await this.ShowOverAsync(xamlRoot) == ContentDialogResult.Primary
            ? DestinationBox.SelectedItem as CollectionMoveDestination
            : null;
}
