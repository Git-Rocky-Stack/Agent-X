using System.Runtime.InteropServices;
using AgentX.App.Helpers;
using AgentX.Core.Services.Localization;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Serilog;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace AgentX.App.Services;

/// <summary>
/// Configures the window chrome: size, position, title bar customization, and backdrop material.
/// Keeps window chrome logic out of MainWindow so it can be tested and reused.
/// </summary>
public sealed class ChromeService : IChromeService
{
    // Preferred first-launch size at 100% display scale, clamped to the display's work area.
    private const int PreferredWidth = 1440;
    private const int PreferredHeight = 900;

    // How far below the upper edge of the display a window at the top opens.
    private const int TopGap = 40;

    private readonly ILocalizationService _localization;

    // Held for the life of the (singleton) service: a collected AccessibilitySettings
    // stops raising HighContrastChanged.
    private AccessibilitySettings? _accessibilitySettings;

    // Held as long as the window it limits
    private SmallestWindow? _smallestWindow;

    /// <summary>
    /// The localization service is initialized before the shell is built, so the window title
    /// is read in the user's language.
    /// </summary>
    public ChromeService(ILocalizationService localization)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    }

    /// <inheritdoc />
    public void ConfigureWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var appWindow = window.AppWindow;

        // Enable standard window chrome controls
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = true;
            presenter.IsMaximizable = true;
            presenter.IsMinimizable = true;
        }

        _smallestWindow ??= SmallestWindow.Of(window, WindowPlacement.MinWidth, WindowPlacement.MinHeight);
        Place(window, PreferredWidth, PreferredHeight, CompanionPlace.Center);

        // The taskbar and Alt+Tab show this title.
        window.Title = _localization.GetString("Main_WindowTitle");
    }

    /// <summary>
    /// Sizes and places a window inside the work area of the display it opens on. The work area
    /// excludes the taskbar and carries its own origin, so a small screen, a secondary monitor, or
    /// a top-docked taskbar never pushes the title bar off screen. AppWindow counts in physical
    /// pixels, so the size is scaled first: at 200% a window would otherwise open at half its size.
    /// </summary>
    private static void Place(Window window, int width, int height, CompanionPlace place)
    {
        var scale = GetDpiForWindow(WindowNative.GetWindowHandle(window)) / 96.0;
        int Scaled(int length) => (int)Math.Round(length * scale);

        var appWindow = window.AppWindow;
        var displayArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
        if (displayArea is null)
        {
            appWindow.Resize(new SizeInt32(Scaled(width), Scaled(height)));
            return;
        }

        var area = displayArea.WorkArea;
        var workArea = new PixelRect(area.X, area.Y, area.Width, area.Height);
        var bounds = place == CompanionPlace.Top
            ? WindowPlacement.TopCenterWithin(workArea, Scaled(width), Scaled(height), Scaled(TopGap))
            : WindowPlacement.CenterWithin(workArea, Scaled(width), Scaled(height));

        appWindow.MoveAndResize(new RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        Log.Information("Window placed: {Bounds} in {WorkArea} at scale {Scale}", bounds, workArea, scale);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <inheritdoc />
    public void ConfigureCompanion(Window window, UIElement captionStrip, int width, int height, CompanionPlace place)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (window.Content is FrameworkElement root && App.MainWindow?.Content is FrameworkElement main)
        {
            // ThemeService sets the theme on the main window's root only
            void Follow(FrameworkElement sender, object args) => root.RequestedTheme = sender.ActualTheme;

            root.RequestedTheme = main.ActualTheme;
            main.ActualThemeChanged += Follow;
            window.Closed += (_, _) => main.ActualThemeChanged -= Follow;
        }

        CloseWithMainWindow(window);

        Place(window, width, height, place);
        ConfigureTitleBar(window);
        window.SetTitleBar(captionStrip);
    }

    /// <summary>
    /// The process runs until its last window is closed, so a companion left open after Exit would
    /// keep it alive without the tray icon and with its services stopped.
    /// </summary>
    private static void CloseWithMainWindow(Window window)
    {
        var main = App.MainWindow;

        void Close(object sender, WindowEventArgs args)
        {
            // Closing the main window only hides it, and says so
            if (!args.Handled)
            {
                window.Close();
            }
        }

        main.Closed += Close;
        window.Closed += (_, _) => main.Closed -= Close;
    }

    /// <inheritdoc />
    public void ConfigureTitleBar(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        window.ExtendsContentIntoTitleBar = true;

        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            Log.Debug("Title bar customization unsupported; caption buttons keep system colors");
            return;
        }

        var titleBar = window.AppWindow.TitleBar;
        titleBar.ExtendsContentIntoTitleBar = true;

        var root = window.Content as FrameworkElement;
        ApplyCaptionColors(titleBar, root);

        if (root is not null)
        {
            // ThemeService switches shifts by setting RequestedTheme on this root, and a
            // root that follows Windows changes ActualTheme with the OS. Either way the
            // caption buttons, which ThemeResource bindings never reach, are repainted.
            root.ActualThemeChanged += (sender, _) => ApplyCaptionColors(titleBar, sender);
        }

        WatchHighContrast(window, titleBar, root);

        Log.Debug("Title bar configured with theme-resolved caption colors");
    }

    /// <inheritdoc />
    public void ConfigureBackdrop(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        // Try Mica Alt first (deepest material), fall back to Mica, then Acrylic
        if (MicaController.IsSupported())
        {
            window.SystemBackdrop = new MicaBackdrop
            {
                Kind = MicaKind.BaseAlt
            };
            Log.Debug("Backdrop: Mica Alt applied");
        }
        else if (DesktopAcrylicController.IsSupported())
        {
            window.SystemBackdrop = new DesktopAcrylicBackdrop();
            Log.Debug("Backdrop: Desktop Acrylic applied");
        }
        else
        {
            Log.Debug("Backdrop: Solid fallback (no system backdrop support)");
        }
    }

    /// <summary>
    /// Paints the caption buttons from the theme tokens of the root's current theme.
    /// Under HighContrast every color is reset to null so the system draws them.
    /// </summary>
    private static void ApplyCaptionColors(AppWindowTitleBar titleBar, FrameworkElement? root)
    {
        try
        {
            var tokens = CaptionButtonPalette.For(ThemeResources.IsHighContrast());
            if (tokens is null)
            {
                titleBar.ButtonBackgroundColor = null;
                titleBar.ButtonInactiveBackgroundColor = null;
                titleBar.ButtonHoverBackgroundColor = null;
                titleBar.ButtonPressedBackgroundColor = null;
                titleBar.ButtonForegroundColor = null;
                titleBar.ButtonInactiveForegroundColor = null;
                titleBar.ButtonHoverForegroundColor = null;
                titleBar.ButtonPressedForegroundColor = null;
                return;
            }

            var theme = root?.ActualTheme ?? ElementTheme.Dark;

            // Resting backgrounds stay clear so the chassis shows through the caption strip.
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonHoverBackgroundColor = ResolveColor(tokens.HoverBackground, theme);
            titleBar.ButtonPressedBackgroundColor = ResolveColor(tokens.PressedBackground, theme);

            titleBar.ButtonForegroundColor = ResolveColor(tokens.Foreground, theme);
            titleBar.ButtonInactiveForegroundColor = ResolveColor(tokens.InactiveForeground, theme);
            titleBar.ButtonHoverForegroundColor = ResolveColor(tokens.HoverForeground, theme);
            titleBar.ButtonPressedForegroundColor = ResolveColor(tokens.PressedForeground, theme);
        }
        catch (Exception ex)
        {
            // Chrome paint is cosmetic; a failure must never take down a theme switch.
            Log.Warning(ex, "Failed to apply caption button colors");
        }
    }

    /// <summary>A theme token's color, or null (the system default) when it cannot be resolved.</summary>
    private static Color? ResolveColor(string key, ElementTheme theme) =>
        (ThemeResources.Get(key, theme) as SolidColorBrush)?.Color;

    /// <summary>
    /// HighContrast is a system setting rather than an element theme, so turning it on or
    /// off does not necessarily raise ActualThemeChanged. Listen for it directly.
    /// </summary>
    private void WatchHighContrast(Window window, AppWindowTitleBar titleBar, FrameworkElement? root)
    {
        try
        {
            _accessibilitySettings ??= new AccessibilitySettings();
            void Repaint(AccessibilitySettings sender, object args) =>
                window.DispatcherQueue?.TryEnqueue(() => ApplyCaptionColors(titleBar, root));

            _accessibilitySettings.HighContrastChanged += Repaint;
            window.Closed += (_, args) =>
            {
                // Closing the main window only hides it, and says so
                if (!args.Handled)
                {
                    _accessibilitySettings.HighContrastChanged -= Repaint;
                }
            };
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "High contrast notifications unavailable; caption colors follow theme changes only");
        }
    }
}
