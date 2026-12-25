using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace AgentX.App.Helpers;

/// <summary>
/// Keeps a window from being drawn smaller than its pages can be read, by answering the window's own
/// question about it. OverlappedPresenter.PreferredMinimumWidth and PreferredMinimumHeight set such a
/// limit too, but in pixels, so it would have to be set again whenever the display scale changes.
/// </summary>
internal sealed class SmallestWindow
{
    private const uint AsksForItsLimits = 0x0024; // WM_GETMINMAXINFO
    private const uint IsGone = 0x0082;           // WM_NCDESTROY
    private const nuint SubclassId = 1;

    private readonly Window _window;
    private readonly int _width;
    private readonly int _height;
    private readonly SubclassProc _answer; // held here: Windows keeps only the pointer

    private SmallestWindow(Window window, int width, int height)
    {
        (_window, _width, _height) = (window, width, height);
        _answer = Answer;
    }

    /// <summary>Sets the smallest size of <paramref name="window"/>, given at 100% display scale.</summary>
    /// <returns>Keep it as long as the window lives.</returns>
    public static SmallestWindow Of(Window window, int width, int height)
    {
        var limit = new SmallestWindow(window, width, height);
        SetWindowSubclass(WindowNative.GetWindowHandle(window), limit._answer, SubclassId, 0);
        return limit;
    }

    private nint Answer(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == IsGone)
        {
            RemoveWindowSubclass(hwnd, _answer, SubclassId);
        }

        var result = DefSubclassProc(hwnd, message, wParam, lParam);
        if (message == AsksForItsLimits
            && DisplayArea.GetFromWindowId(_window.AppWindow.Id, DisplayAreaFallback.Nearest) is { WorkArea: var area })
        {
            var (width, height) = WindowPlacement.SmallestWithin(
                new PixelRect(area.X, area.Y, area.Width, area.Height), _width, _height, GetDpiForWindow(hwnd) / 96.0);
            var limits = Marshal.PtrToStructure<Limits>(lParam);
            limits.SmallestTrack = new PixelPoint { X = width, Y = height };
            Marshal.StructureToPtr(limits, lParam, false);
        }

        return result;
    }

    private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelPoint
    {
        public int X;
        public int Y;
    }

    /// <summary>MINMAXINFO</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public PixelPoint Reserved;
        public PixelPoint MaximizedSize;
        public PixelPoint MaximizedPosition;
        public PixelPoint SmallestTrack;
        public PixelPoint LargestTrack;
    }

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
