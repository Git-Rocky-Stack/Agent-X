using Microsoft.UI.Xaml;

namespace AgentX.App.Services;

/// <summary>Where a window beside the main one opens.</summary>
public enum CompanionPlace
{
    Center,
    Top,
}

/// <summary>
/// Configures the window chrome: size, position, title bar customization, and backdrop material.
/// Extracts the visual configuration logic from MainWindow so it can be tested and reused.
/// </summary>
public interface IChromeService
{
    /// <summary>
    /// Configures the window title, and a first-launch size clamped to the display's
    /// work area and centered in it.
    /// </summary>
    void ConfigureWindow(Window window);

    /// <summary>
    /// Extends content into the title bar and paints the caption buttons from the current
    /// theme's tokens, repainting them whenever the root's theme or the system
    /// high-contrast setting changes. Call after the window content exists.
    /// </summary>
    void ConfigureTitleBar(Window window);

    /// <summary>
    /// Sets up a smaller window beside the main one: its size in the reader's display scale, its
    /// caption, and the main window's theme for as long as it is open. It closes when the main
    /// window does. Call after the window content exists.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="captionStrip">The part of its content the window is dragged by.</param>
    /// <param name="width">Its width in device-independent pixels.</param>
    /// <param name="height">Its height in device-independent pixels.</param>
    /// <param name="place">Where on the display it opens.</param>
    void ConfigureCompanion(Window window, UIElement captionStrip, int width, int height, CompanionPlace place);

    /// <summary>
    /// Applies the best available backdrop material (Mica Alt, Acrylic, or fallback).
    /// </summary>
    void ConfigureBackdrop(Window window);
}
