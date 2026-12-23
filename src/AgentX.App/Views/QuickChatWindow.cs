using System.Runtime.InteropServices;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace AgentX.App.Views;

/// <summary>
/// The small window above all others for a one-off question, opened with Win+Shift+A or from the
/// tray icon. There is one at a time; opening it again brings it to the front. The window has no
/// XAML of its own because the WinUI 3 compiler crashes on a second Window class with one; what it
/// shows is <see cref="QuickChatView"/>.
/// </summary>
public sealed class QuickChatWindow : Window
{
    private readonly QuickChatViewModel _viewModel;

    public QuickChatWindow(QuickChatViewModel viewModel)
    {
        _viewModel = viewModel;
        var view = new QuickChatView(viewModel);
        view.CloseRequested += (_, _) => Close();
        Content = view;
        Title = App.GetService<ILocalizationService>().GetString("QuickChat_Heading/Text");

        App.GetService<IChromeService>().ConfigureCompanion(this, view.CaptionStrip, 600, 520, CompanionPlace.Top);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
            {
                view.FocusQuestion();
            }
        };
        Closed += (_, _) => viewModel.CancelQuery();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>
    /// Records the window in front as the one screen context is read from. Call it before
    /// <see cref="Window.Activate"/> whenever Quick Chat is summoned: once this window takes
    /// focus, the foreground window is Quick Chat itself. Summoning it while it is already
    /// in front keeps the window recorded last.
    /// </summary>
    public void RememberTargetWindow()
    {
        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground != WindowNative.GetWindowHandle(this))
        {
            _viewModel.TargetWindowHandle = foreground;
        }
    }
}
