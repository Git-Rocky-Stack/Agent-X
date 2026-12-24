using AgentX.App.Models;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace AgentX.App.Views;

/// <summary>
/// User Guide page: the contents on the left plate, the guide itself in one reading column.
/// </summary>
public sealed partial class UserGuidePage : Page
{
    /// <summary>The gap a section keeps above its title when it is brought to the top.</summary>
    private const double TopGap = 8;

    /// <summary>How far below the top a title still counts as the one being read.</summary>
    private const double ReadingLine = 48;

    /// <summary>True while the contents list is being set to follow the reader.</summary>
    private bool _following;

    /// <summary>True while the guide is on its way to a chosen title.</summary>
    private bool _travelling;

    public UserGuidePage()
    {
        var localization = App.GetService<ILocalizationService>();
        Contents = new UserGuideViewModel().Sections
            .Select(section => section with { Title = localization.GetString(section.TitleKey + "/Text") })
            .ToList();
        InitializeComponent();
        MarkSection(0);
    }

    /// <summary>The sections in order, with their titles in the UI language.</summary>
    public IReadOnlyList<UserGuideSection> Contents { get; }

    private void OnTitleChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_following || TopOf(ContentsList.SelectedIndex) is not { } top)
        {
            return;
        }

        _travelling = PageScroller.ChangeView(null, Math.Max(0, top - TopGap), null);
    }

    private void OnReaderMoved(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_travelling)
        {
            // A chosen title near the end cannot reach the top, so it keeps its mark.
            _travelling = e.IsIntermediate;
            return;
        }

        var current = 0;
        for (var index = 1; index < Contents.Count; index++)
        {
            if (TopOf(index) is not { } top || top > PageScroller.VerticalOffset + ReadingLine)
            {
                break;
            }

            current = index;
        }

        MarkSection(current);
    }

    private void MarkSection(int index)
    {
        if (ContentsList.SelectedIndex == index)
        {
            return;
        }

        _following = true;
        ContentsList.SelectedIndex = index;
        ContentsList.ScrollIntoView(Contents[index]);
        _following = false;
    }

    /// <summary>Where a section starts in the scrolled content, or null before it has been laid out.</summary>
    private double? TopOf(int index) =>
        SectionItems.ContainerFromIndex(index) is UIElement container
            ? container.TransformToVisual(SectionItems).TransformPoint(default(Point)).Y
            : null;
}
