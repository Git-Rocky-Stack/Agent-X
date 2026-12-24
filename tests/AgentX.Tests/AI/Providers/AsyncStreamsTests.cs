using System.Collections.Concurrent;
using System.Net;
using AgentX.Core.AI.Models;
using AgentX.Core.AI.Providers;
using AgentX.Tests.Helpers;
using FluentAssertions;
using OllamaSharp;
using Serilog;
using Xunit;

namespace AgentX.Tests.AI.Providers;

public sealed class AsyncStreamsTests
{
    [Fact]
    public async Task OnThreadPool_TakesNoStepOnTheInterfaceThread()
    {
        using var ui = new SingleThreadSynchronizationContext();
        var steps = new ConcurrentBag<int>();
        var shownOn = new ConcurrentBag<int>();

        await ui.RunAsync(async () =>
        {
            await foreach (var _ in BlockingWords(steps).OnThreadPoolAsync())
            {
                shownOn.Add(Environment.CurrentManagedThreadId);
            }
        });

        steps.Should().HaveCount(3).And.NotContain(ui.ThreadId);
        shownOn.Should().OnlyContain(thread => thread == ui.ThreadId, "the caller still gets each item where it asked for it");
    }

    [Fact]
    public async Task OnThreadPool_ClosesTheSourceWhenTheCallerLeavesEarly()
    {
        var closed = false;

        await foreach (var _ in Endless(() => closed = true).OnThreadPoolAsync())
        {
            break;
        }

        closed.Should().BeTrue();
    }

    [Fact]
    public async Task OnThreadPool_PassesAFaultOn()
    {
        var read = async () =>
        {
            await foreach (var _ in Broken().OnThreadPoolAsync())
            {
            }
        };

        await read.Should().ThrowAsync<IOException>();
    }

    /// <summary>The whole way through the client library, whose reader waits synchronously.</summary>
    [Fact]
    public async Task AnAnswerFromOllama_IsNotReadOnTheInterfaceThread()
    {
        using var ui = new SingleThreadSynchronizationContext();
        var reads = new ConcurrentBag<int>();
        var body = "{\"model\":\"m\",\"message\":{\"role\":\"assistant\",\"content\":\"Hello\"},\"done\":false}\n" +
                   "{\"model\":\"m\",\"message\":{\"role\":\"assistant\",\"content\":\"\"},\"done\":true,\"done_reason\":\"stop\"}\n";
        var handler = new StubHttpHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new WatchedStream(System.Text.Encoding.UTF8.GetBytes(body), reads))
        });
        var client = new OllamaApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434") }, "m");
        using var provider = new OllamaProvider(client, Log.Logger, costTracker: null);
        var answer = string.Empty;

        await ui.RunAsync(async () =>
        {
            await foreach (var token in provider.StreamChatAsync([new ChatMessage { Role = "user", Content = "Hi" }]))
            {
                answer += token;
            }
        });

        answer.Should().Be("Hello");
        reads.Should().NotBeEmpty().And.NotContain(ui.ThreadId, "a window that waits for the next word cannot be used");
    }

    private static async IAsyncEnumerable<string> BlockingWords(ConcurrentBag<int> steps)
    {
        await Task.CompletedTask;
        foreach (var word in new[] { "one", "two", "three" })
        {
            steps.Add(Environment.CurrentManagedThreadId);
            yield return word;
        }
    }

    private static async IAsyncEnumerable<int> Endless(Action onClosed)
    {
        try
        {
            for (var i = 0; ; i++)
            {
                await Task.Yield();
                yield return i;
            }
        }
        finally
        {
            onClosed();
        }
    }

    private static async IAsyncEnumerable<int> Broken()
    {
        await Task.Yield();
        yield return 1;
        throw new IOException("the line went dead");
    }

    /// <summary>Hands out one line per read, like a server that sends a word at a time.</summary>
    private sealed class WatchedStream(byte[] body, ConcurrentBag<int> reads) : MemoryStream(body, 0, body.Length, writable: false, publiclyVisible: true)
    {
        public override int Read(Span<byte> buffer) => ReadLine(buffer);

        public override int Read(byte[] buffer, int offset, int count) => ReadLine(buffer.AsSpan(offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(ReadLine(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(ReadLine(buffer.AsSpan(offset, count)));

        private int ReadLine(Span<byte> buffer)
        {
            reads.Add(Environment.CurrentManagedThreadId);
            var rest = GetBuffer().AsSpan((int)Position, (int)(Length - Position));
            var line = rest.IndexOf((byte)'\n') + 1;
            var count = Math.Min(line == 0 ? rest.Length : line, buffer.Length);
            rest[..count].CopyTo(buffer);
            Position += count;
            return count;
        }
    }
}
