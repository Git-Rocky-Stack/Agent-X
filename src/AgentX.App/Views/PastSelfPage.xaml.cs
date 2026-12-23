using AgentX.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace AgentX.App.Views;

/// <summary>The topics the user has stated a view on, what they thought then, and Draft as Me.</summary>
public sealed partial class PastSelfPage : Page
{
    public PastSelfViewModel ViewModel { get; }

    public PastSelfPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<PastSelfViewModel>();
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
    }

    public static Visibility AsksForADate(PastMoment moment) =>
        moment == PastMoment.OnDate ? Visibility.Visible : Visibility.Collapsed;

    private void OnMomentKeyChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<PastMoment>(tag, out var moment))
        {
            ViewModel.Moment = moment;
        }
    }

    private void CopyDraftButton_Click(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(ViewModel.DraftContent);
        Clipboard.SetContent(package);
    }
}
