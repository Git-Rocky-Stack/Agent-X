using AgentX.App.Controls;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.App.Views;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml;
using Serilog;

namespace AgentX.App;

public sealed partial class MainWindow
{
    private void ConfigureStatusBar()
    {
        LocalLamp.Code = App.GetService<ILocalizationService>().GetString("Main_LampLocal");

        OpensPage(MdlLamp, "ModelManager");
        OpensPage(LocalLamp, "Settings");
        OpensPage(InboxLamp, "Inbox");
        OpensPage(SyncLamp, "SyncSettings");
        OpensPage(JobsLamp, "Operations");
        OpensPage(BakLamp, "BackupRestore");

        // App starts both once the database and the AI provider are ready
        _statusBarService.StateChanged += OnStatusBarStateChanged;
        _annunciatorService.StateChanged += OnAnnunciatorStateChanged;
    }

    /// <summary>
    /// A click on a lamp opens the page it reports on, whatever it shows. During the setup wizard
    /// the lamps stay put: leaving it by a lamp would end it without a word.
    /// </summary>
    private void OpensPage(LampTile lamp, string pageTag)
    {
        lamp.Invoked += (_, _) =>
        {
            if (ContentFrame.Content is not OnboardingPage)
            {
                _navigationService.NavigateToPage(pageTag);
            }
        };
    }

    private static void Light(LampTile tile, StripLamp lamp)
    {
        tile.State = lamp.State;
        tile.Status = lamp.Status;
    }

    private void OnAnnunciatorStateChanged(object? sender, AnnunciatorState state)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            _ = DispatcherQueue.TryEnqueue(() => OnAnnunciatorStateChanged(sender, state));
            return;
        }

        var localization = App.GetService<ILocalizationService>();
        Light(InboxLamp, StripLamps.Inbox(state, localization));
        Light(SyncLamp, StripLamps.Sync(state, localization));
        Light(JobsLamp, StripLamps.Jobs(state, localization));
        Light(BakLamp, StripLamps.Backup(state, DateTime.UtcNow, localization));
    }

    internal void ConfigureWindowLifecycleServices()
    {
        ConfigureSystemTray();
    }

    private void OnStatusBarStateChanged(object? sender, StatusBarState state)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            _ = DispatcherQueue.TryEnqueue(() => OnStatusBarStateChanged(sender, state));
            return;
        }

        // Whatever hid the rail (the setup wizard does), it comes back with the next reading
        FitRail();

        // The model in use, cyan while it answers. Amber names the provider that does not
        // (StatusBarService picks the active one), because the user has to act on it.
        StatusText.Text = state.IsConnected && !string.IsNullOrWhiteSpace(state.ActiveModelName)
            ? state.ActiveModelName
            : state.ConnectionStatus;
        // A style and not a brush: the brush would stay as it is when high contrast is switched on or off.
        StatusText.Style = state.IsConnected ? null : (Style)Application.Current.Resources["AmberGlowTextStyle"];
        Light(MdlLamp, StripLamps.Model(state, App.GetService<ILocalizationService>()));

        ProfileText.Text = state.ProfileName;
        ProfileText.Visibility = state.ProfileName.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ModelColumn.MaxWidth = state.ProfileName.Length > 0 ? 480 : 320;

        // Counts always read a number, zero included: a dark readout would look broken.
        QueueDigits.Value = state.IsIndexing ? state.IndexingQueueLength : 0;
        VaultDigits.Value = (int)Math.Min(state.DocumentCount, int.MaxValue);

        // The Local/Network lamp follows the settings: it is worked out anew on every poll.
        _ = UpdatePrivacyLampAsync();

        _systemTrayService.UpdateTooltip(ProviderStatusText.TrayTooltip(
            App.GetService<ILocalizationService>(),
            state.IsConnected,
            state.ActiveModelName,
            state.DocumentCount));
    }

    private async Task UpdatePrivacyLampAsync()
    {
        try
        {
            var status = await _privacyStatusService.GetCurrentAsync();
            if (!DispatcherQueue.HasThreadAccess)
            {
                _ = DispatcherQueue.TryEnqueue(() => ApplyPrivacyLamp(status.IsFullyLocal));
            }
            else
            {
                ApplyPrivacyLamp(status.IsFullyLocal);
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Privacy lamp refresh failed; keeping previous state");
        }
    }

    private void ApplyPrivacyLamp(bool isFullyLocal)
    {
        var localization = App.GetService<ILocalizationService>();
        LocalLamp.Code = isFullyLocal
            ? localization.GetString("Main_LampLocal")
            : localization.GetString("Main_LampNetwork");
        Light(LocalLamp, StripLamps.Privacy(isFullyLocal, localization));
    }

    private void ConfigureSystemTray()
    {
        _systemTrayService.ConfigureTray(this, TrayIcon, new DelegateCommand(_systemTrayService.RestoreFromTray));
        _systemTrayService.QuickChatRequested += OpenQuickChat;
    }

    private void OpenQuickChat()
    {
        // Screen awareness reads the window the operator was looking at, so it is recorded
        // before Quick Chat is activated and becomes the foreground window itself.
        if (_quickChatWindow != null)
        {
            try
            {
                _quickChatWindow.RememberTargetWindow();
                _quickChatWindow.Activate();
                return;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Existing Quick Chat window could not be activated");
                _quickChatWindow = null;
            }
        }

        try
        {
            var vm = PageViewModelFactory.Create<QuickChatViewModel>();
            _quickChatWindow = new QuickChatWindow(vm);
            _quickChatWindow.Closed += (_, _) => _quickChatWindow = null;
            _quickChatWindow.RememberTargetWindow();
            _quickChatWindow.Activate();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create Quick Chat overlay window");
        }
    }

    private void TrayMenu_OpenAgentX(object sender, RoutedEventArgs e) => _systemTrayService.RestoreFromTray();
    private void TrayMenu_QuickChat(object sender, RoutedEventArgs e) => OpenQuickChat();

    private void TrayMenu_Settings(object sender, RoutedEventArgs e)
    {
        _systemTrayService.RestoreFromTray();
        _navigationService.NavigateToPage("Settings");
    }

    private void TrayMenu_Exit(object sender, RoutedEventArgs e) => _systemTrayService.CloseAppForReal();

    private async Task CheckOnboardingAsync()
    {
        try
        {
            if (!await _onboardingService.ShouldShowOnboardingAsync()) return;

            if (_onboardingService.BeginOnboarding())
            {
                var navigated = ContentFrame.Navigate(typeof(OnboardingPage));
                if (navigated)
                {
                    NavView.SelectedItem = null;
                    NavView.IsPaneVisible = false;
                    Log.Information("First run detected - navigating to Onboarding wizard");
                }
                else
                {
                    Log.Error("Frame.Navigate returned false for OnboardingPage, skipping onboarding");
                    await _onboardingService.SkipOnboardingAsync();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to check onboarding status, proceeding to Dashboard");
            if (_onboardingService.IsOnboardingActive)
            {
                // The wizard began but never took over the frame: release the rail it
                // suppressed, exactly as the Navigate-returned-false branch above does.
                await _onboardingService.SkipOnboardingAsync();
            }
            else
            {
                FitRail();
            }
        }
    }

    private sealed class DelegateCommand : System.Windows.Input.ICommand
    {
        private readonly Action _execute;

        public DelegateCommand(Action execute) => _execute = execute;
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => _execute();
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }
}
