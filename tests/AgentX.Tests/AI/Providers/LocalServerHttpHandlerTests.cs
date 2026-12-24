using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AgentX.Core.AI.Providers;
using FluentAssertions;
using Serilog;
using Xunit;

namespace AgentX.Tests.AI.Providers;

/// <summary>
/// Ollama listens on 127.0.0.1 alone, and Windows takes two seconds to refuse the other address
/// "localhost" stands for. Each new connection used to wait for that.
/// </summary>
public sealed class LocalServerHttpHandlerTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task A_server_on_either_local_address_answers_at_once(string address)
    {
        using var server = LocalServer.On(IPAddress.Parse(address));

        var quickest = TimeSpan.MaxValue;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var client = new HttpClient(LocalServerHttpHandler.Create());
            var watch = Stopwatch.StartNew();
            (await client.GetStringAsync($"http://localhost:{server.Port}/")).Should().Be(LocalServer.Greeting);
            quickest = watch.Elapsed < quickest ? watch.Elapsed : quickest;
        }

        quickest.Should().BeLessThan(TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public async Task Without_a_server_the_request_fails()
    {
        int port;
        using (var server = LocalServer.On(IPAddress.Loopback))
        {
            port = server.Port;
        }

        using var client = new HttpClient(LocalServerHttpHandler.Create());

        var act = () => client.GetStringAsync($"http://localhost:{port}/");

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task The_provider_reaches_ollama_through_it()
    {
        using var server = LocalServer.On(IPAddress.Loopback);
        using var provider = new OllamaProvider(new Uri($"http://localhost:{server.Port}"), Log.Logger);

        (await provider.CheckConnectionAsync()).Should().BeTrue();
    }

    /// <summary>Answers every request with the greeting Ollama gives at its root.</summary>
    private sealed class LocalServer : IDisposable
    {
        public const string Greeting = "Ollama is running";

        private readonly TcpListener _listener;

        private LocalServer(IPAddress address)
        {
            _listener = new TcpListener(address, 0);
            _listener.Start();
            _ = AnswerAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public static LocalServer On(IPAddress address) => new(address);

        public void Dispose() => _listener.Stop();

        private async Task AnswerAsync()
        {
            try
            {
                while (true)
                {
                    using var connection = await _listener.AcceptTcpClientAsync();
                    var stream = connection.GetStream();
                    if (await stream.ReadAsync(new byte[4096]) > 0)
                    {
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(
                            $"HTTP/1.1 200 OK\r\nContent-Length: {Greeting.Length}\r\nConnection: close\r\n\r\n{Greeting}"));
                    }
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException or IOException)
            {
                // The test is over
            }
        }
    }
}
