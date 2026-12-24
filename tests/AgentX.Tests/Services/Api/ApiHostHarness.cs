using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AgentX.Core;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Search;
using AgentX.Core.Services.Api;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Settings;
using Moq;

namespace AgentX.Tests.Services.Api;

/// <summary>
/// Owns a live <see cref="ApiHostService"/> bound to a free localhost port plus an
/// <see cref="HttpClient"/> pre-authorized with the host's bearer token. Disposing the harness
/// stops the listener and releases the client.
/// </summary>
internal sealed class ApiHostHarness : IAsyncDisposable
{
    public const string Token = "TEST-TOKEN-0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF01234567";

    public Mock<IConversationService> Conversations { get; } = new();
    public Mock<IDocumentService> Documents { get; } = new();
    public Mock<ICollectionService> Collections { get; } = new();
    public Mock<ISemanticSearchService> Search { get; } = new();
    public Mock<IInboxService> Inbox { get; } = new();
    public Mock<ISettingsService> Settings { get; } = new();
    public AppSettings CurrentSettings { get; } = new();
    public TempAppPathService AppPaths { get; } = new();

    public ApiHostService Service { get; }
    public HttpClient Client { get; private set; } = null!;
    public int Port { get; private set; }

    private ApiHostHarness()
    {
        Settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(() => CurrentSettings);
        Service = new ApiHostService(
            Conversations.Object, Documents.Object, Collections.Object, Search.Object, Inbox.Object,
            Settings.Object, AppPaths);
    }

    /// <summary>Creates a harness whose host has not been started.</summary>
    public static ApiHostHarness CreateStopped() => new();

    public static async Task<ApiHostHarness> StartAsync(string? token = Token)
    {
        var harness = new ApiHostHarness();
        harness.Port = GetFreeTcpPort();
        await harness.Service.StartAsync(harness.Port, token);

        harness.Client = new HttpClient { BaseAddress = new Uri(harness.Service.BaseUrl) };
        if (!string.IsNullOrEmpty(token))
            harness.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return harness;
    }

    public Task<HttpResponseMessage> PostJsonAsync(string path, object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return Client.PostAsync(path, content);
    }

    /// <summary>
    /// Makes inbox ingestion succeed and records the clip file path it was handed; the returned
    /// accessor yields the most recent path.
    /// </summary>
    public Func<string?> CaptureClipPath()
    {
        string? captured = null;
        Inbox
            .Setup(i => i.AddToInboxAsync(It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .Callback<string, long?, string?, string?>((path, _, _, _) => captured = path)
            .ReturnsAsync(new InboxItemEntity { Id = 1 });
        return () => captured;
    }

    public void RemoveAuthHeader() => Client.DefaultRequestHeaders.Authorization = null;

    public void SetAuthToken(string token) =>
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    public static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        await Service.StopAsync();
        AppPaths.Dispose();
    }

    /// <summary>
    /// <see cref="IAppPathService"/> rooted at a disposable per-harness directory, so clip files
    /// never land in the real user profile (AX-QA-011).
    /// </summary>
    internal sealed class TempAppPathService : IAppPathService, IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "agentx-api-tests-" + Guid.NewGuid().ToString("N"));

        public string ClipsDirectory => Path.Combine(Root, ApiHostService.ClipsFolderName);

        public string GetAppDataPath() => Directory.CreateDirectory(Root).FullName;

        public string GetTempPath() => Directory.CreateDirectory(Path.Combine(Root, "Temp")).FullName;

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // Best effort: a file still held open must not fail the test run.
            }
        }
    }
}
