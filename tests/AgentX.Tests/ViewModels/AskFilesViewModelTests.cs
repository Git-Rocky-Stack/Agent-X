using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Search;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Workspace;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class AskFilesViewModelTests
{
    private readonly Mock<IRagPipeline> _ragPipeline = new();
    private readonly Mock<IDocumentService> _documentService = new();
    private readonly Mock<ICollectionService> _collectionService = new();
    private readonly Mock<IActiveProfileService> _activeProfile = new();
    private readonly Mock<Serilog.ILogger> _logger = new();

    public AskFilesViewModelTests()
    {
        _logger.Setup(log => log.ForContext<It.IsAnyType>()).Returns(_logger.Object);
    }

    // -- Citation file paths --------------------------------------------------
    // A citation that arrives without a file path is backfilled from the document store.
    // That lookup used to block on the async call with Task.Wait()/Task.Result inside the
    // answer pipeline, which can deadlock on the UI thread; it must stay asynchronous.

    [Fact]
    public async Task AskQuestionAsync_BackfillsCitationPathsThatTheAnswerDidNotCarry()
    {
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(),
                It.IsAny<CollectionSet?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RagResponse
            {
                AnswerText = "Revenue grew 12% quarter over quarter.",
                Citations =
                [
                    new Citation
                    {
                        Number = 1,
                        DocumentId = 77,
                        FileName = "Q3.pdf",
                        FilePath = string.Empty,
                        Excerpt = "Revenue grew 12%.",
                    }
                ],
            });

        _documentService
            .Setup(service => service.GetDocumentAsync(77))
            .ReturnsAsync(new DocumentEntity
            {
                Id = 77,
                FileName = "Q3.pdf",
                FilePath = @"C:\Vault\Q3.pdf",
            });

        var viewModel = CreateViewModel();
        viewModel.QuestionText = "How did revenue move?";

        await viewModel.AskCommand.ExecuteAsync(null);

        viewModel.ActiveCitations.Should().ContainSingle();
        viewModel.ActiveCitations[0].FilePath.Should().Be(@"C:\Vault\Q3.pdf");
    }

    [Fact]
    public async Task AskQuestionAsync_KeepsAPathTheAnswerAlreadyCarried()
    {
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(),
                It.IsAny<CollectionSet?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RagResponse
            {
                AnswerText = "Answer",
                Citations =
                [
                    new Citation
                    {
                        Number = 1,
                        DocumentId = 77,
                        FileName = "Q3.pdf",
                        FilePath = @"C:\Vault\Direct.pdf",
                        Excerpt = "Excerpt",
                    }
                ],
            });

        var viewModel = CreateViewModel();
        viewModel.QuestionText = "How did revenue move?";

        await viewModel.AskCommand.ExecuteAsync(null);

        viewModel.ActiveCitations[0].FilePath.Should().Be(@"C:\Vault\Direct.pdf");
        _documentService.Verify(
            service => service.GetDocumentAsync(It.IsAny<long>()),
            Times.Never);
    }

    // Streaming thread
    // The pipeline invokes onToken from a thread-pool thread (its streaming loop awaits
    // with ConfigureAwait(false)). Appending there raised PropertyChanged for a property
    // bound to the view off the UI thread, which WinUI rejects with RPC_E_WRONG_THREAD.

    [Fact]
    public async Task AskAsync_AppendsStreamedTokensOnTheThreadThatAskedTheQuestion()
    {
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(),
                It.IsAny<CollectionSet?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (string _, CollectionSet? _, Action<string>? onToken, bool _, CancellationToken _) =>
            {
                await Task.Run(() =>
                {
                    onToken!("Revenue ");
                    onToken!("grew.");
                });
                return new RagResponse { AnswerText = "Revenue grew.", Citations = [] };
            });

        using var ui = new DedicatedThreadSynchronizationContext();
        var viewModel = CreateViewModel();
        var contentThreads = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var streamed = new System.Collections.Concurrent.ConcurrentQueue<string>();
        viewModel.Messages.CollectionChanged += (_, e) =>
        {
            foreach (var message in e.NewItems?.OfType<AskFilesMessage>() ?? Enumerable.Empty<AskFilesMessage>())
            {
                message.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(AskFilesMessage.Content) && !message.IsUser)
                    {
                        contentThreads.Enqueue(Environment.CurrentManagedThreadId);
                        streamed.Enqueue(message.Content);
                    }
                };
            }
        };

        await ui.RunAsync(async () =>
        {
            viewModel.QuestionText = "How did revenue move?";
            await viewModel.AskCommand.ExecuteAsync(null);
        });

        contentThreads.Should().NotBeEmpty().And.OnlyContain(id => id == ui.ThreadId);
        streamed.Should().Contain("Revenue ").And.Contain("Revenue grew.");
        viewModel.Messages.Last().Content.Should().Be("Revenue grew.");
    }

    // The lines under an answer

    [Fact]
    public async Task AskAsync_AssigningCitationsNotifiesTheMessageOnScreen()
    {
        // The lines bound Citations one-time, and Citations did not notify, so citations
        // assigned after the message appeared never rendered.
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(),
                It.IsAny<CollectionSet?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RagResponse
            {
                AnswerText = "Answer",
                Citations =
                [
                    new Citation { Number = 1, DocumentId = 5, FileName = "a.pdf", FilePath = "a.pdf", Excerpt = "x" }
                ],
            });
        var viewModel = CreateViewModel();
        var notified = new List<string?>();
        viewModel.Messages.CollectionChanged += (_, e) =>
        {
            foreach (var message in e.NewItems?.OfType<AskFilesMessage>() ?? Enumerable.Empty<AskFilesMessage>())
            {
                message.PropertyChanged += (_, args) => notified.Add(args.PropertyName);
            }
        };
        viewModel.QuestionText = "Question";

        await viewModel.AskCommand.ExecuteAsync(null);

        notified.Should().Contain(nameof(AskFilesMessage.Citations));
        viewModel.Messages.Last().Citations.Should().ContainSingle().Which.Title.Should().Be("[1] a.pdf");
    }

    /// <summary>
    /// A single dedicated thread that runs posted callbacks in order, standing in for the
    /// WinUI dispatcher so the test can tell which thread touched a bound property.
    /// </summary>
    private sealed class DedicatedThreadSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly Thread _thread;

        public DedicatedThreadSynchronizationContext()
        {
            _thread = new Thread(() =>
            {
                SetSynchronizationContext(this);
                foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                {
                    callback(state);
                }
            })
            {
                IsBackground = true,
                Name = "Test UI thread"
            };
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public override void Send(SendOrPostCallback d, object? state) =>
            throw new NotSupportedException("The test context only supports Post.");

        public override SynchronizationContext CreateCopy() => this;

        /// <summary>Runs <paramref name="action"/> on the dedicated thread and waits for it.</summary>
        public Task RunAsync(Func<Task> action)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(async _ =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            }, null);
            return completion.Task;
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join(TimeSpan.FromSeconds(5));
            _queue.Dispose();
        }
    }

    // Wording from the resources

    [Fact]
    public async Task AskAsync_LabelsACitationWithItsPageFromTheResources()
    {
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(),
                It.IsAny<CollectionSet?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RagResponse
            {
                AnswerText = "Answer",
                Citations =
                [
                    new Citation { Number = 1, DocumentId = 5, FileName = "a.pdf", FilePath = "a.pdf", PageNumber = 12, Excerpt = "x" },
                    new Citation { Number = 2, DocumentId = 6, FileName = "b.md", FilePath = "b.md", Excerpt = "y" }
                ],
            });
        var viewModel = CreateViewModel();
        viewModel.QuestionText = "Question";

        await viewModel.AskCommand.ExecuteAsync(null);

        viewModel.ActiveCitations.Select(citation => citation.Label).Should().Equal("[1] a.pdf, p.12", "[2] b.md");
        viewModel.ActiveCitations.Select(citation => (citation.Title, citation.Page))
            .Should().Equal(("[1] a.pdf", "Page 12"), ("[2] b.md", string.Empty));
    }

    [Fact]
    public async Task AskAsync_ExplainsAFailedAnswerInTheAnswerBubble()
    {
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(),
                It.IsAny<CollectionSet?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("index offline"));
        var viewModel = CreateViewModel();
        viewModel.QuestionText = "Question";

        await viewModel.AskCommand.ExecuteAsync(null);

        viewModel.Messages.Last().Content.Should().StartWith("The answer could not be written.").And.NotContain("index offline");
    }

    [Theory]
    [InlineData(1042L, 2, "Passages ready to search: 1,042", false)]
    [InlineData(0L, 2, "No document can be searched yet. The Knowledge Vault shows how far each one is.", true)]
    [InlineData(0L, 0, "There are no documents to ask about yet. Add some in the Knowledge Vault.", true)]
    public async Task InitializeAsync_SaysWhatCanBeAsked(long passages, int documents, string message, bool needsDocuments)
    {
        _ragPipeline.Setup(pipeline => pipeline.GetIndexedChunkCountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(passages);
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(documents);
        _collectionService.Setup(service => service.GetAllCollectionsAsync()).ReturnsAsync(Array.Empty<CollectionEntity>());
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.IndexStatusMessage.Should().Be(message);
        viewModel.NeedsDocuments.Should().Be(needsDocuments);
        viewModel.Scope.Options.Should().ContainSingle().Which.Name.Should().Be("All collections");
    }

    [Fact]
    public async Task InitializeAsync_DoesNotCallTheVaultEmptyWhenItCannotBeRead()
    {
        _ragPipeline.Setup(pipeline => pipeline.GetIndexedChunkCountAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("locked"));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.NeedsDocuments.Should().BeFalse();
        viewModel.IndexStatusMessage.Should().Be("How much can be searched could not be read; the log has the reason.");
    }

    // Sending, stopping and clearing

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("What changed?", true)]
    public void Ask_WaitsForAQuestion(string question, bool canAsk)
    {
        var viewModel = CreateViewModel();

        viewModel.QuestionText = question;

        viewModel.AskCommand.CanExecute(null).Should().Be(canAsk);
    }

    [Fact]
    public async Task Stop_KeepsWhatHasArrivedAndMarksItAsStopped()
    {
        var viewModel = CreateViewModel();
        AnswerUntilStopped("Revenue grew");
        viewModel.QuestionText = "How did revenue move?";
        var asking = viewModel.AskCommand.ExecuteAsync(null);
        viewModel.IsGenerating.Should().BeTrue();

        viewModel.AskCancelCommand.Execute(null);
        await asking;

        viewModel.Messages.Last().Content.Should().Be("Revenue grew");
        viewModel.Messages.Last().WasStopped.Should().BeTrue();
        viewModel.Messages.Last().IsStreaming.Should().BeFalse();
        viewModel.IsGenerating.Should().BeFalse();
    }

    [Fact]
    public async Task Clear_StopsTheAnswerAndLeavesNothingBehind()
    {
        var viewModel = CreateViewModel();
        AnswerUntilStopped("Revenue grew");
        viewModel.QuestionText = "How did revenue move?";
        var asking = viewModel.AskCommand.ExecuteAsync(null);

        viewModel.ClearConversationCommand.Execute(null);
        await asking;

        viewModel.Messages.Should().BeEmpty();
        viewModel.HasCitations.Should().BeFalse();
        viewModel.ShowEmptyState.Should().BeTrue();
        viewModel.IsGenerating.Should().BeFalse();
    }

    [Fact]
    public async Task Ask_ATimeoutIsAFailureAndKeepsWhatHasArrived()
    {
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(), It.IsAny<CollectionSet?>(), It.IsAny<Action<string>?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns((string _, CollectionSet? _, Action<string>? onToken, bool _, CancellationToken _) =>
            {
                onToken!("Revenue grew");
                return Task.FromException<RagResponse>(new TaskCanceledException("The model did not answer in time."));
            });
        var viewModel = CreateViewModel();
        viewModel.QuestionText = "How did revenue move?";

        await viewModel.AskCommand.ExecuteAsync(null);

        viewModel.Messages.Last().Content.Should().StartWith("Revenue grew\n\nThe answer could not be written.");
    }

    // Sources

    [Fact]
    public async Task Ask_SaysWhenAnAnswerCitesNothing()
    {
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(), It.IsAny<CollectionSet?>(), It.IsAny<Action<string>?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RagResponse { AnswerText = "The passages do not say." });
        var viewModel = CreateViewModel();
        viewModel.SourcesNote.Should().Be("The passages an answer cites are listed here.");
        viewModel.QuestionText = "Question";

        await viewModel.AskCommand.ExecuteAsync(null);

        viewModel.HasCitations.Should().BeFalse();
        viewModel.SourcesNote.Should().Be("This answer cites no passage.");
    }

    [Fact]
    public void ShowSource_SaysWhenTheFileIsGone()
    {
        var viewModel = CreateViewModel();

        viewModel.ShowSourceCommand.Execute(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "gone.pdf"));

        viewModel.SourceError.Should().Be("The original file is no longer where it was imported from.");
    }

    /// <summary>Sends <paramref name="start"/> and then waits, as a slow model does.</summary>
    private void AnswerUntilStopped(string start) =>
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(), It.IsAny<CollectionSet?>(), It.IsAny<Action<string>?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, CollectionSet? _, Action<string>? onToken, bool _, CancellationToken ct) =>
            {
                onToken!(start);
                await Task.Delay(Timeout.Infinite, ct);
                return new RagResponse();
            });

    [Fact]
    public async Task AskQuestionAsync_LooksInTheCollectionsOfTheProfileInUse()
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync([new CollectionEntity { Id = 4, Name = "Contracts" }, new CollectionEntity { Id = 9, Name = "Drafts" }]);
        _activeProfile.SetupGet(service => service.Current)
            .Returns(new ProfileInUse(1, "Harbor", null, CollectionSet.Of(4, 9)));
        CollectionSet? asked = null;
        _ragPipeline
            .Setup(pipeline => pipeline.AskAsync(
                It.IsAny<string>(), It.IsAny<CollectionSet?>(), It.IsAny<Action<string>?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback((string _, CollectionSet? collections, Action<string>? _, bool _, CancellationToken _) => asked = collections)
            .ReturnsAsync(new RagResponse { AnswerText = "On Friday." });
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.Scope.Selected!.Name.Should().Be("Profile: Harbor");

        viewModel.QuestionText = "When is it due?";
        await viewModel.AskCommand.ExecuteAsync(null);

        asked.Should().Be(CollectionSet.Of(4, 9));
    }

    private AskFilesViewModel CreateViewModel() =>
        new(
            _ragPipeline.Object,
            _documentService.Object,
            _collectionService.Object,
            _activeProfile.Object,
            _logger.Object,
            ReswLocalization.For());
}
