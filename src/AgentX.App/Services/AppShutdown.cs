using AgentX.Core.Services.Backup;
using AgentX.Core.Services.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace AgentX.App.Services;

/// <summary>
/// Stops the app's services in order and disposes the host. The closing window, the end of the
/// process and a restart each ask for it: it runs once, and all of them wait for that one run, so
/// the process does not end while plugins or a sync are still being stopped.
/// </summary>
public sealed class AppShutdown
{
    private readonly IServiceProvider _services;
    private readonly IDisposable _host;
    private readonly Lazy<Task> _run;

    /// <param name="services">Where the services that have to be stopped come from.</param>
    /// <param name="host">What owns the services; disposed after the last of them has stopped.</param>
    public AppShutdown(IServiceProvider services, IDisposable host)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _host = host ?? throw new ArgumentNullException(nameof(host));

        // On the thread pool: the UI thread stops working off its queue when the last window
        // closes, and an await inside a service that wants to return to it would never end.
        _run = new Lazy<Task>(() => Task.Run(StopServicesAsync));
    }

    /// <summary>Starts the shutdown, or joins the one that is going on. Never fails: every step logs its own error.</summary>
    public Task RunAsync() => _run.Value;

    private async Task StopServicesAsync()
    {
        await StepAsync("stop the built-in connectors", async () =>
        {
            // Bounded: a connector stuck mid-sync must not hold the app open.
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await Service<IBuiltinConnectorLifecycleService>().StopAsync(limit.Token).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await StepAsync("stop the REST API", () => Service<IApiHostLifecycleService>().StopAsync()).ConfigureAwait(false);

        await StepAsync("stop the scheduled backups", () =>
        {
            Service<IBackupService>().StopScheduledBackups();
            return Task.CompletedTask;
        }).ConfigureAwait(false);

        // Each plugin's OnDeactivateAsync is capped by the plugin service.
        await StepAsync("deactivate the plugins", () => Service<IPluginService>().DeactivateAllPluginsAsync())
            .ConfigureAwait(false);

        await StepAsync("dispose the application host", async () =>
        {
            if (_host is IAsyncDisposable asyncHost)
            {
                await asyncHost.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                _host.Dispose();
            }
        }).ConfigureAwait(false);
    }

    private T Service<T>() where T : notnull => _services.GetRequiredService<T>();

    /// <summary>A step that fails is logged; the ones after it still have to run.</summary>
    private static async Task StepAsync(string what, Func<Task> step)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Shutdown could not {Step}", what);
        }
    }
}
