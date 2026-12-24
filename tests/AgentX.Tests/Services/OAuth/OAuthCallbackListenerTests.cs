using System.Net;
using System.Net.Sockets;
using AgentX.Core.Services.OAuth;
using FluentAssertions;
using Serilog.Core;
using Xunit;

namespace AgentX.Tests.Services.OAuth;

public sealed class OAuthCallbackListenerTests : IDisposable
{
    private readonly Uri _redirectUri = new($"http://localhost:{FreePort()}/callback");
    private readonly HttpClient _browser = new();
    private readonly OAuthCallbackListener _listener;

    public OAuthCallbackListenerTests()
    {
        _listener = new OAuthCallbackListener(_redirectUri, Logger.None);
        _listener.Start();
    }

    public void Dispose()
    {
        _listener.Dispose();
        _browser.Dispose();
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    [Fact]
    public async Task WaitForRedirectAsync_ReturnsTheCode_AndTellsTheBrowser()
    {
        var waiting = _listener.WaitForRedirectAsync("mine", CancellationToken.None);

        using var answer = await _browser.GetAsync($"{_redirectUri}?state=mine&code=abc");

        (await waiting).Should().Be(("abc", null));
        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        (await answer.Content.ReadAsStringAsync()).Should().Contain("Signed in").And.Contain("close this tab");
    }

    [Fact]
    public async Task WaitForRedirectAsync_AnotherRequestFirst_DoesNotEndTheSignIn()
    {
        // The first request of any kind ended the wait: a browser that asked for the site icon, or a
        // tab restored from an earlier attempt, made the sign-in fail.
        var waiting = _listener.WaitForRedirectAsync("mine", CancellationToken.None);

        using var icon = await _browser.GetAsync(new Uri(_redirectUri, "/favicon.ico"));
        using var oldTab = await _browser.GetAsync($"{_redirectUri}?state=earlier&code=stolen");
        waiting.IsCompleted.Should().BeFalse();
        using var answer = await _browser.GetAsync($"{_redirectUri}?state=mine&code=abc");

        icon.StatusCode.Should().Be(HttpStatusCode.NotFound);
        oldTab.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await waiting).Code.Should().Be("abc", "a code that came with another state is never taken");
    }

    [Fact]
    public async Task WaitForRedirectAsync_ARefusal_ReturnsTheError_AndShowsItEncoded()
    {
        var waiting = _listener.WaitForRedirectAsync("mine", CancellationToken.None);

        using var answer = await _browser.GetAsync($"{_redirectUri}?state=mine&error=%3Cscript%3E");

        (await waiting).Should().Be((null, "<script>"));
        (await answer.Content.ReadAsStringAsync()).Should().Contain("Not signed in").And.Contain("&lt;script&gt;");
    }

    [Fact]
    public async Task WaitForRedirectAsync_Cancelled_Stops()
    {
        using var cts = new CancellationTokenSource();
        var waiting = _listener.WaitForRedirectAsync("mine", cts.Token);

        await cts.CancelAsync();

        var act = () => waiting;
        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
