using Microsoft.Windows.AppLifecycle;
using Serilog;

namespace AgentX.App.Services;

/// <inheritdoc cref="IAppRestart" />
public sealed class AppRestart : IAppRestart
{
    private readonly SystemTrayService _systemTray;

    public AppRestart(SystemTrayService systemTray)
    {
        _systemTray = systemTray ?? throw new ArgumentNullException(nameof(systemTray));
    }

    /// <inheritdoc />
    public async Task RestartAsync()
    {
        Log.Information("Agent-X is restarting because the user asked for it");
        _systemTray.LeaveScreen();

        // Restart ends the process on the spot, so everything a normal exit stops has to stop first
        await App.StopServicesAsync();

        try
        {
            var reason = AppInstance.Restart(string.Empty);
            Log.Error("Agent-X could not be started again: {Reason}", reason);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Agent-X could not be started again");
        }

        // The services are gone and the window is hidden: what is left is to end like Exit does
        App.MainWindow.Close();
    }
}
