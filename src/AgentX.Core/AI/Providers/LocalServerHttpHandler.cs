using System.Net;
using System.Net.Sockets;

namespace AgentX.Core.AI.Providers;

/// <summary>
/// An HTTP handler that reaches a server on this computer without a wait. "localhost" stands for
/// two addresses, and .NET tries the second only after the first was refused, which takes Windows
/// two seconds. Ollama listens on the second alone, so every new connection to it, the first one
/// and each one after a stopped answer, would cost the user that time.
/// </summary>
internal static class LocalServerHttpHandler
{
    public static SocketsHttpHandler Create() => new() { ConnectCallback = ConnectAsync };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var server = context.DnsEndPoint;
        var socket = server.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? await ConnectToEitherAsync(
                new IPEndPoint(IPAddress.Loopback, server.Port),
                new IPEndPoint(IPAddress.IPv6Loopback, server.Port),
                ct).ConfigureAwait(false)
            : await ConnectAsync(server, ct).ConfigureAwait(false);
        return new NetworkStream(socket, ownsSocket: true);
    }

    /// <summary>Tries both addresses at once and keeps the first connection.</summary>
    private static async Task<Socket> ConnectToEitherAsync(EndPoint one, EndPoint other, CancellationToken ct)
    {
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var toOne = ConnectAsync(one, connected.Token);
        var toOther = ConnectAsync(other, connected.Token);

        var first = await Task.WhenAny(toOne, toOther).ConfigureAwait(false);
        var second = first == toOne ? toOther : toOne;
        if (!first.IsCompletedSuccessfully)
        {
            // Read, or .NET reports it as a failure nobody saw. The answer is what the second one says.
            _ = first.Exception;
            return await second.ConfigureAwait(false);
        }

        await connected.CancelAsync().ConfigureAwait(false);
        try
        {
            (await second.ConfigureAwait(false)).Dispose();
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            // Refused or called off, as expected: the server answered on the first address
        }

        return await first.ConfigureAwait(false);
    }

    private static async Task<Socket> ConnectAsync(EndPoint server, CancellationToken ct)
    {
        var socket = server is IPEndPoint address
            ? new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            : new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(server, ct).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
