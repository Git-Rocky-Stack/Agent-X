namespace AgentX.App.Helpers;

/// <summary>
/// Decides whether the navigation rail stands beside the page. It folds away in a window so narrow
/// that the page beside it would get less room than the smallest window gives it. There the Menu
/// key opens it for one choice; in a wide window the Menu key hides it until it is pressed again.
/// </summary>
public sealed class RailFold
{
    /// <summary>The rail's width, plate and margin included (MainWindow's OpenPaneLength).</summary>
    public const double RailWidth = 262;

    public const double FoldsBelow = WindowPlacement.MinWidth + RailWidth;

    private double _windowWidth = double.PositiveInfinity;
    private bool _hiddenByUser;
    private bool _openedByUser;

    public bool IsNarrow => _windowWidth < FoldsBelow;

    public bool IsShown => IsNarrow ? _openedByUser : !_hiddenByUser;

    public void Resize(double windowWidth)
    {
        _windowWidth = windowWidth;
        if (!IsNarrow)
        {
            _openedByUser = false;
        }
    }

    /// <summary>The Menu key.</summary>
    public void Toggle()
    {
        if (IsNarrow)
        {
            _openedByUser = !_openedByUser;
        }
        else
        {
            _hiddenByUser = !_hiddenByUser;
        }
    }

    /// <summary>A page was chosen: a rail opened over a narrow window has done its work.</summary>
    public void PageOpened() => _openedByUser = false;
}
