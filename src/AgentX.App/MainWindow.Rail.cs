using AgentX.App.Helpers;
using AgentX.App.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AgentX.App;

/// <summary>
/// Seats NavigationView's list inside the rail's display. NavigationView lays its pane out
/// itself, so the list is inset by name and the glass is cut to match where it landed.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Plate edge to list: the plate's margin, the display's, its bezel, and a little air.</summary>
    private const double ListInset = 6 + 14 + 5 + 3;

    /// <summary>Plate edge to glass: the display's margin and its bezel.</summary>
    private const double PlateToGlass = 14 + 5;

    private readonly RailFold _railFold = new();

    private void ConfigureRail()
    {
        NavView.Loaded += (_, _) => SeatRail();
        NavView.SizeChanged += (_, _) => SeatRail();
        NavView.RegisterPropertyChangedCallback(NavigationView.IsPaneVisibleProperty, (_, _) => ShowRail());

        // A page opened from elsewhere (a shortcut, a key on another page) can have its row out of view.
        NavView.SelectionChanged += (_, args) => args.SelectedItemContainer?.StartBringIntoView();

        RootGrid.SizeChanged += (_, args) =>
        {
            _railFold.Resize(args.NewSize.Width);
            FitRail();
        };
        ContentFrame.Navigated += (_, _) =>
        {
            _railFold.PageOpened();
            FitRail();
        };
    }

    /// <summary>Shows or folds the rail, and gives its room on the strip back to the model's name.</summary>
    private void FitRail()
    {
        StripCounts.Visibility = _railFold.IsNarrow ? Visibility.Collapsed : Visibility.Visible;

        // The setup wizard hides the rail on purpose and brings it back itself.
        if (ContentFrame.Content is OnboardingPage || NavView.IsPaneVisible == _railFold.IsShown)
        {
            return;
        }

        if (_railFold.IsShown)
        {
            _navigationService.EnsureNavPaneVisible();
        }
        else
        {
            NavView.IsPaneVisible = false;
        }
    }

    private void OnRailToggleClick(object sender, RoutedEventArgs e)
    {
        if (ContentFrame.Content is OnboardingPage)
        {
            return;
        }

        _railFold.Toggle();
        FitRail();
    }

    private void SeatRail()
    {
        if (FindNamed<Grid>(NavView, "ItemsContainerGrid") is not { } list)
        {
            return;
        }

        // The pane and the plate both end at 262. The list reaches to the glass on the right, where the
        // scroll bar has its lane; the rows end before it (AgentXNavItemStyle).
        list.Margin = new Thickness(ListInset, 8, PlateToGlass, 44);
        CutGlass();
    }

    private void CutGlass()
    {
        const double bezel = 5;
        var display = RailDisplay.TransformToVisual(RootGrid)
            .TransformBounds(new Windows.Foundation.Rect(0, 0, RailDisplay.ActualWidth, RailDisplay.ActualHeight));
        if (display.Width <= bezel * 2 || display.Height <= bezel * 2)
        {
            return;
        }

        RailGlass.Margin = new Thickness(display.X + bezel, display.Y + bezel, 0, 0);
        RailGlass.Width = display.Width - (bezel * 2);
        RailGlass.Height = display.Height - (bezel * 2);
    }

    /// <summary>The plate, the display and the glass come and go with the list.</summary>
    private void ShowRail()
    {
        var rail = NavView.IsPaneVisible ? Visibility.Visible : Visibility.Collapsed;
        RailPlate.Visibility = rail;
        RailGlass.Visibility = rail;
        SeatRail();
    }

    private static T? FindNamed<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && match.Name == name)
            {
                return match;
            }

            if (FindNamed<T>(child, name) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }
}
