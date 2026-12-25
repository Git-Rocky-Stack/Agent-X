using AgentX.App.Helpers;
using Microsoft.UI.Xaml;

namespace AgentX.App.Views;

public sealed partial class TermsOfServicePage : Microsoft.UI.Xaml.Controls.Page
{
    public TermsOfServicePage()
    {
        InitializeComponent();
    }

    private void OnOpenNoticesClick(object sender, RoutedEventArgs e) =>
        FileExplorer.Open(Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt"));
}
