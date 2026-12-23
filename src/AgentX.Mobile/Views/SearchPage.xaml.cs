using AgentX.Mobile.Controls;
using AgentX.Mobile.ViewModels;

namespace AgentX.Mobile.Views;

/// <summary>One question, and the passages that answer it best.</summary>
public sealed partial class SearchPage : PlatePage
{
    public SearchPage(SearchViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;

        // The keyboard would cover the results and the tab keys. Taking the focus off the field is not
        // enough: Android gives it straight back to the first field of the page.
        viewModel.SearchCommand.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(viewModel.SearchCommand.IsRunning) && viewModel.SearchCommand.IsRunning)
                _ = Question.HideSoftInputAsync(CancellationToken.None);
        };
    }
}
