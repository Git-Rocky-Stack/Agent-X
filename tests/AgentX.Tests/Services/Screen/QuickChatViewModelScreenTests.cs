using System.Runtime.CompilerServices;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Screen;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.Services.Screen;

/// <summary>
/// Unit tests for <see cref="QuickChatViewModel"/> screen awareness integration.
/// Tests verify that screen context is correctly injected into the AI prompt
/// when screen awareness is available, and that the ViewModel handles disabled
/// or failing screen capture gracefully.
/// </summary>
public sealed class QuickChatViewModelScreenTests
{
    private readonly Mock<IAiService> _mockAiService;
    private readonly Mock<IScreenCaptureService> _mockScreenCapture;

    public QuickChatViewModelScreenTests()
    {
        _mockAiService = new Mock<IAiService>();
        _mockScreenCapture = new Mock<IScreenCaptureService>();
    }

    // -- Constructor ------------------------------------------------------------

    [Fact]
    public void Constructor_WithScreenCaptureService_AcceptsService()
    {
        // Act
        var vm = CreateViewModel();

        // Assert - should not throw
        vm.Should().NotBeNull();
    }

    [Fact]
    public void Constructor_WithNullScreenCaptureService_AcceptsNull()
    {
        // Act
        var vm = new QuickChatViewModel(_mockAiService.Object, ReswLocalization.For());

        // Assert - should not throw; screen context simply won't be captured
        vm.Should().NotBeNull();
    }

    // -- What the window says about the screen -----------------------------------

    [Fact]
    public async Task SubmitQueryAsync_WithScreenContext_NamesTheWindowThatWasRead()
    {
        // Arrange
        SetupStreamingResponse("AI response");

        _mockScreenCapture
            .Setup(s => s.CaptureActiveWindowAndOcrAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScreenContextResult
            {
                OcrText = "Hello from screen",
                ActiveWindowTitle = "Test Window",
                CapturedAtUtc = DateTime.UtcNow,
            });

        var vm = CreateViewModel();
        vm.QueryText = "What is on my screen?";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert
        vm.ScreenNote.Should().Be("Sent with the question: the text of the window Test Window");
    }

    [Fact]
    public async Task SubmitQueryAsync_WithARecordedTargetWindow_ReadsThatWindowNotTheForegroundOne()
    {
        // When a query runs, the foreground window is Quick Chat itself; the window to read
        // is the one recorded when Quick Chat was summoned.
        SetupStreamingResponse("AI response");
        var target = new IntPtr(0x4242);
        _mockScreenCapture
            .Setup(s => s.CaptureWindowAndOcrAsync(target, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScreenContextResult
            {
                OcrText = "Text in the editor",
                ActiveWindowTitle = "Editor",
                CapturedAtUtc = DateTime.UtcNow,
            });

        var vm = CreateViewModel();
        vm.TargetWindowHandle = target;
        vm.QueryText = "What is on my screen?";

        await vm.SubmitQueryCommand.ExecuteAsync(null);

        vm.ScreenNote.Should().EndWith("Editor");
        _mockScreenCapture.Verify(
            s => s.CaptureWindowAndOcrAsync(target, It.IsAny<CancellationToken>()), Times.Once);
        _mockScreenCapture.Verify(
            s => s.CaptureActiveWindowAndOcrAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SubmitQueryAsync_WithEmptyScreenContext_ClaimsNoScreen()
    {
        // Arrange
        SetupStreamingResponse("AI response");

        _mockScreenCapture
            .Setup(s => s.CaptureActiveWindowAndOcrAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScreenContextResult()); // Empty

        var vm = CreateViewModel();
        vm.QueryText = "What is on my screen?";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert
        vm.ScreenNote.Should().BeEmpty();
    }

    [Fact]
    public async Task SubmitQueryAsync_WhenScreenCaptureFails_AnswersAndClaimsNoScreen()
    {
        // Arrange
        SetupStreamingResponse("AI response");

        _mockScreenCapture
            .Setup(s => s.CaptureActiveWindowAndOcrAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Capture failed"));

        var vm = CreateViewModel();
        vm.QueryText = "What is on my screen?";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert - failure should be caught gracefully, query still proceeds
        vm.ScreenNote.Should().BeEmpty();
        vm.ResponseText.Should().Be("AI response");
    }

    // -- System prompt construction ---------------------------------------------

    [Fact]
    public async Task SubmitQueryAsync_WithScreenContext_PassesContextToAiService()
    {
        // Arrange
        string? capturedSystemPrompt = null;

        _mockAiService
            .Setup(s => s.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<ChatMessage>, string?, ChatOptions?, CancellationToken>(
                (messages, systemPrompt, options, ct) =>
                {
                    capturedSystemPrompt = systemPrompt;
                })
            .Returns((IReadOnlyList<ChatMessage> messages, string? systemPrompt, ChatOptions? options, CancellationToken ct) =>
                StreamTokensAsync("AI response"));

        _mockScreenCapture
            .Setup(s => s.CaptureActiveWindowAndOcrAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScreenContextResult
            {
                OcrText = "Screen OCR text",
                ActiveWindowTitle = "Visual Studio",
                CapturedAtUtc = DateTime.UtcNow,
            });

        var vm = CreateViewModel();
        vm.QueryText = "What is on my screen?";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert - system prompt should contain screen context markers
        capturedSystemPrompt.Should().NotBeNull();
        capturedSystemPrompt.Should().Contain("--- SCREEN CONTEXT ---");
        capturedSystemPrompt.Should().Contain("Screen OCR text");
        capturedSystemPrompt.Should().Contain("Visual Studio");
    }

    [Fact]
    public async Task SubmitQueryAsync_WithoutScreenContext_DoesNotIncludeScreenMarkers()
    {
        // Arrange
        string? capturedSystemPrompt = null;

        _mockAiService
            .Setup(s => s.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<ChatMessage>, string?, ChatOptions?, CancellationToken>(
                (messages, systemPrompt, options, ct) =>
                {
                    capturedSystemPrompt = systemPrompt;
                })
            .Returns((IReadOnlyList<ChatMessage> messages, string? systemPrompt, ChatOptions? options, CancellationToken ct) =>
                StreamTokensAsync("AI response"));

        // No screen capture service (null) - no screen context
        var vm = new QuickChatViewModel(_mockAiService.Object, ReswLocalization.For());
        vm.QueryText = "Tell me about AI";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert - system prompt should NOT contain screen context markers
        capturedSystemPrompt.Should().NotBeNull();
        capturedSystemPrompt.Should().NotContain("--- SCREEN CONTEXT ---");
    }

    // -- Clear resets screen context ---------------------------------------------

    [Fact]
    public void Clear_ForgetsWhichWindowWasRead()
    {
        // Arrange
        var vm = CreateViewModel();
        vm.ScreenNote = "Sent with the question: the text of the window Editor";

        // Act
        vm.ClearCommand.Execute(null);

        // Assert
        vm.ScreenNote.Should().BeEmpty();
    }

    // -- Query still works without screen capture service ------------------------

    [Fact]
    public async Task SubmitQueryAsync_WithoutScreenCaptureService_StillWorks()
    {
        // Arrange
        SetupStreamingResponse("AI response without screen context");

        var vm = new QuickChatViewModel(_mockAiService.Object, ReswLocalization.For());
        vm.QueryText = "Hello";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert
        vm.ResponseText.Should().Be("AI response without screen context");
        vm.ScreenNote.Should().BeEmpty();
    }

    // -- Status message ----------------------------------------------------------

    [Fact]
    public async Task SubmitQueryAsync_WhenTheAnswerIsComplete_ThereIsNothingToReport()
    {
        // Arrange
        SetupStreamingResponse("Response text");

        _mockScreenCapture
            .Setup(s => s.CaptureActiveWindowAndOcrAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScreenContextResult());

        var vm = CreateViewModel();
        vm.QueryText = "Test query";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert
        vm.StatusMessage.Should().BeEmpty();
        vm.ErrorMessage.Should().BeEmpty();
    }

    [Fact]
    public async Task SubmitQueryAsync_WhenScreenCaptureFails_ReportsNoFault()
    {
        // Arrange
        SetupStreamingResponse("Response text");

        _mockScreenCapture
            .Setup(s => s.CaptureActiveWindowAndOcrAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Screen capture crashed"));

        var vm = CreateViewModel();
        vm.QueryText = "Test query";

        // Act
        await vm.SubmitQueryCommand.ExecuteAsync(null);

        // Assert - should still succeed with AI response
        vm.StatusMessage.Should().BeEmpty();
        vm.ErrorMessage.Should().BeEmpty();
        vm.ResponseText.Should().Be("Response text");
    }

    [Fact]
    public void NewViewModel_ReportsNothing_AndHasNothingToAskOrClear()
    {
        var vm = CreateViewModel();

        vm.StatusMessage.Should().BeEmpty();
        vm.HasResult.Should().BeFalse();
        vm.SubmitQueryCommand.CanExecute(null).Should().BeFalse();
        vm.QueryText = "   ";
        vm.SubmitQueryCommand.CanExecute(null).Should().BeFalse("blanks are not a question");
    }

    [Fact]
    public async Task Clear_EmptiesTheWindow()
    {
        SetupStreamingResponse("Response text");
        var vm = CreateViewModel();
        vm.QueryText = "Test query";
        await vm.SubmitQueryCommand.ExecuteAsync(null);
        vm.HasResult.Should().BeTrue();

        vm.ClearCommand.Execute(null);

        vm.QueryText.Should().BeEmpty();
        vm.ResponseText.Should().BeEmpty();
        vm.HasResult.Should().BeFalse();
    }

    [Fact]
    public async Task SubmitQueryAsync_WhenNothingComesBack_SaysSo()
    {
        _mockAiService
            .Setup(s => s.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(() => StreamTokensAsync());
        var vm = CreateViewModel();
        vm.QueryText = "Test query";

        await vm.SubmitQueryCommand.ExecuteAsync(null);

        vm.StatusMessage.Should().Be("No answer came back.");
    }

    [Fact]
    public async Task SubmitQueryAsync_WhenTheProviderFails_SaysWhatToCheckInTheUsersLanguage()
    {
        var provider = new Mock<IAiProvider>();
        provider.SetupGet(p => p.ProviderId).Returns("ollama");
        provider.SetupGet(p => p.DisplayName).Returns("Ollama");
        _mockAiService.SetupGet(s => s.ActiveProvider).Returns(provider.Object);
        _mockAiService
            .Setup(s => s.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("provider offline"));
        var localization = ReswLocalization.For("de");
        var vm = new QuickChatViewModel(_mockAiService.Object, localization) { QueryText = "Test query" };

        await vm.SubmitQueryCommand.ExecuteAsync(null);

        vm.StatusMessage.Should().BeEmpty();
        vm.ResponseText.Should().BeEmpty("a fault is not an answer");
        vm.ErrorMessage.Should().Be(
            "Die Frage konnte nicht beantwortet werden. " + ProviderStatusText.CheckHint(localization, "ollama", "Ollama"));
        vm.ErrorMessage.Should().NotContain("provider offline");
    }

    // -- Cancellation ------------------------------------------------------------

    [Fact]
    public void CancelQuery_WithNothingRunning_DoesNothing()
    {
        var vm = CreateViewModel();

        vm.CancelQuery();

        vm.IsProcessing.Should().BeFalse();
        vm.StatusMessage.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelQuery_KeepsWhatHasArrived_AndSaysTheAnswerWasStopped()
    {
        var firstWord = new TaskCompletionSource();
        _mockAiService
            .Setup(s => s.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyList<ChatMessage> _, string? _, ChatOptions? _, CancellationToken ct) =>
                EndlessAnswerAsync(firstWord, ct));
        var vm = new QuickChatViewModel(_mockAiService.Object, ReswLocalization.For()) { QueryText = "Test query" };

        var run = vm.SubmitQueryCommand.ExecuteAsync(null);
        await firstWord.Task;
        vm.CancelQuery();
        await run;

        vm.ResponseText.Should().Be("Partial");
        vm.StatusMessage.Should().Be("Stopped.");
        vm.IsProcessing.Should().BeFalse();
    }

    private static async IAsyncEnumerable<string> EndlessAnswerAsync(
        TaskCompletionSource firstWordRead, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return "Partial";
        firstWordRead.SetResult();
        await Task.Delay(Timeout.Infinite, ct);
    }

    // -- Helpers -----------------------------------------------------------------

    private QuickChatViewModel CreateViewModel()
    {
        return new QuickChatViewModel(_mockAiService.Object, _mockScreenCapture.Object, ReswLocalization.For());
    }

    /// <summary>
    /// Creates an <see cref="IAsyncEnumerable{String}"/> that yields the given tokens.
    /// Required because yield return cannot be used inside lambda expressions.
    /// </summary>
    private static async IAsyncEnumerable<string> StreamTokensAsync(params string[] tokens)
    {
        foreach (var token in tokens)
        {
            await Task.Yield();
            yield return token;
        }
    }

    /// <summary>
    /// Sets up the mock AI service to stream the given response tokens.
    /// </summary>
    private void SetupStreamingResponse(string response)
    {
        _mockAiService
            .Setup(s => s.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyList<ChatMessage> messages, string? systemPrompt, ChatOptions? options, CancellationToken ct) =>
                StreamTokensAsync(response));
    }
}
