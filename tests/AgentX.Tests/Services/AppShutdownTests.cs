using AgentX.App.Services;
using AgentX.Core.Services.Backup;
using AgentX.Core.Services.Plugins;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AgentX.Tests.Services;

public class AppShutdownTests
{
    private readonly List<string> _steps = [];
    private readonly Mock<IBuiltinConnectorLifecycleService> _connectors = new();
    private readonly Mock<IApiHostLifecycleService> _api = new();
    private readonly Mock<IBackupService> _backup = new();
    private readonly Mock<IPluginService> _plugins = new();
    private readonly Mock<IDisposable> _host = new();
    private readonly IServiceProvider _services;

    public AppShutdownTests()
    {
        _connectors.Setup(service => service.StopAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _steps.Add("connectors")).Returns(Task.CompletedTask);
        _api.Setup(service => service.StopAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _steps.Add("api")).Returns(Task.CompletedTask);
        _backup.Setup(service => service.StopScheduledBackups()).Callback(() => _steps.Add("backups"));
        _plugins.Setup(service => service.DeactivateAllPluginsAsync())
            .Callback(() => _steps.Add("plugins")).Returns(Task.CompletedTask);
        _services = new ServiceCollection()
            .AddSingleton(_connectors.Object)
            .AddSingleton(_api.Object)
            .AddSingleton(_backup.Object)
            .AddSingleton(_plugins.Object)
            .BuildServiceProvider();
        _host.Setup(host => host.Dispose()).Callback(() => _steps.Add("host"));
    }

    [Fact]
    public async Task The_services_stop_in_order_and_the_host_goes_last()
    {
        await new AppShutdown(_services, _host.Object).RunAsync();

        _steps.Should().Equal("connectors", "api", "backups", "plugins", "host");
    }

    [Fact]
    public async Task A_step_that_fails_does_not_keep_the_others_from_running()
    {
        _connectors.Setup(service => service.StopAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("stuck"));
        _backup.Setup(service => service.StopScheduledBackups()).Throws<InvalidOperationException>();

        await new AppShutdown(_services, _host.Object).RunAsync();

        _steps.Should().Equal("api", "plugins", "host");
    }

    [Fact]
    public async Task Whoever_asks_second_waits_for_the_run_that_is_going_on()
    {
        var syncStopped = new TaskCompletionSource();
        _connectors.Setup(service => service.StopAsync(It.IsAny<CancellationToken>())).Returns(syncStopped.Task);
        var shutdown = new AppShutdown(_services, _host.Object);

        var windowClosed = shutdown.RunAsync();
        var processExit = shutdown.RunAsync();

        processExit.IsCompleted.Should().BeFalse("the process must not end while the services are still stopping");

        syncStopped.SetResult();
        await processExit.WaitAsync(TimeSpan.FromSeconds(10));
        await windowClosed;
        _steps.Should().Equal("api", "backups", "plugins", "host");
    }

    [Fact]
    public async Task A_run_started_on_the_ui_thread_ends_after_that_thread_stopped_working()
    {
        _api.Setup(service => service.StopAsync(It.IsAny<CancellationToken>())).Returns(async () => await Task.Yield());
        Task run;

        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new EndedUiThread());
        try
        {
            run = new AppShutdown(_services, _host.Object).RunAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        await run.WaitAsync(TimeSpan.FromSeconds(10));
        _steps.Should().EndWith("host");
    }

    /// <summary>The dispatcher after its last window closed: it takes work and never does it.</summary>
    private sealed class EndedUiThread : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
        }
    }
}
