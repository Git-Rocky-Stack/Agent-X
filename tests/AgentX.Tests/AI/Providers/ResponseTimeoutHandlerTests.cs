using System.Net;
using AgentX.Core.AI.Models;
using AgentX.Core.AI.Providers;
using AgentX.Core.Constants;
using FluentAssertions;
using OllamaSharp;
using Serilog;
using Xunit;

namespace AgentX.Tests.AI.Providers;

public sealed class ResponseTimeoutHandlerTests
{
    private static readonly Uri Server = new("http://localhost/");

    [Fact]
    public async Task A_server_that_does_not_answer_in_time_is_a_failure_and_not_a_cancellation()
    {
        using var client = ResponseTimeoutHandler.CreateClient(new SilentServer(), TimeSpan.FromMilliseconds(50));

        var act = () => client.PostAsync(Server, null);

        await act.Should().ThrowAsync<HttpRequestException>().WithMessage("*did not begin to answer*");
    }

    [Fact]
    public async Task A_stopped_request_stays_a_cancellation()
    {
        using var client = ResponseTimeoutHandler.CreateClient(new SilentServer(), TimeSpan.FromMinutes(5));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var act = () => client.PostAsync(Server, null, stop.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task An_answer_that_has_begun_may_take_longer_than_the_limit()
    {
        var limit = TimeSpan.FromMilliseconds(200);
        var handler = new StubHttpHandler((_, _) => StubHttpHandler.Hanging("first words"));
        using var client = ResponseTimeoutHandler.CreateClient(handler, limit);
        using var response = await client.SendAsync(
            new HttpRequestMessage(HttpMethod.Post, Server), HttpCompletionOption.ResponseHeadersRead);
        await using var answer = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[64];
        (await answer.ReadAsync(buffer)).Should().BePositive();

        var next = answer.ReadAsync(buffer).AsTask();

        (await Task.WhenAny(next, Task.Delay(limit * 3))).Should().NotBe(next, "nothing ends the stream");
    }

    [Fact]
    public void Ollama_gets_the_time_a_large_model_needs_to_load()
    {
        // The default of HttpClient, 100 seconds, ended the request while the model was still loading.
        using var client = OllamaProvider.CreateHttpClient(Server);

        client.Timeout.Should().BeGreaterThan(AppConstants.LocalModelResponseTimeout);
    }

    [Fact]
    public async Task A_chat_whose_model_does_not_answer_in_time_fails_instead_of_ending_as_stopped()
    {
        var http = ResponseTimeoutHandler.CreateClient(new SilentServer(), TimeSpan.FromMilliseconds(50));
        http.BaseAddress = Server;
        using var provider = new OllamaProvider(new OllamaApiClient(http, "llama3.2"), Log.Logger, costTracker: null);

        var act = () => provider.ChatAsync([new ChatMessage { Role = "user", Content = "Hello" }]);

        await act.Should().ThrowAsync<HttpRequestException>().WithMessage("*did not begin to answer*");
    }

    private sealed class SilentServer : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
