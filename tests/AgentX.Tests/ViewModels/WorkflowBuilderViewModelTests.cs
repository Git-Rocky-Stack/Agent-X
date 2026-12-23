using System.Collections.Specialized;
using System.Text.RegularExpressions;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Export;
using AgentX.Core.Services.Export.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Workflows;
using AgentX.Core.Services.Workflows.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class WorkflowBuilderViewModelTests : IDisposable
{
    private readonly Mock<IWorkflowService> _workflowService = new();
    private readonly Mock<IWorkflowEngine> _workflowEngine = new();
    private readonly Mock<IDocumentService> _documentService = new();
    private readonly Mock<IExportService> _exportService = new();
    private readonly Mock<IWorkflowLaunchService> _workflowLaunchService = new();
    private readonly Mock<IOperationsDrillInService> _operationsDrillInService = new();

    // AX-QA-011: a disposable per-test app-data root. Save tests inject this so production code writes
    // workflow-result artifacts here, never into the real %LOCALAPPDATA%/AgentX user profile.
    private readonly string _tempRoot =
        Path.Combine(Path.GetTempPath(), "agentx-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppPathService _appPaths;

    public WorkflowBuilderViewModelTests()
    {
        _appPaths = new TestAppPathService(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup - never fail a test because temp deletion raced a file handle.
        }
    }

    /// <summary>Roots every app path under a disposable test directory.</summary>
    private sealed class TestAppPathService : IAppPathService
    {
        private readonly string _root;
        public TestAppPathService(string root) => _root = root;
        public string GetAppDataPath() => Ensure(_root);
        public string GetTempPath() => Ensure(Path.Combine(_root, "Temp"));
        private static string Ensure(string path)
        {
            Directory.CreateDirectory(path);
            return path;
        }
    }

    [Fact]
    public async Task InitializeAsync_seeds_and_loads_workflows_and_models()
    {
        _workflowService.Setup(service => service.SeedBuiltInWorkflowsAsync())
            .Returns(Task.CompletedTask);
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity
                {
                    Id = 42,
                    Name = "Research Brief",
                    Description = "Creates a structured brief",
                    Category = "Research",
                    IsBuiltIn = true,
                    RunCount = 3,
                    Steps =
                    [
                        new WorkflowStepEntity { Id = 1, StepOrder = 0, Name = "Analyze" },
                        new WorkflowStepEntity { Id = 2, StepOrder = 1, Name = "Summarize" }
                    ]
                }
            ]);

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());

        await viewModel.InitializeAsync();

        _workflowService.Verify(service => service.SeedBuiltInWorkflowsAsync(), Times.Once);
        viewModel.Workflows.Should().ContainSingle();
        viewModel.Workflows[0].StepCount.Should().Be(2);
    }

    [Fact]
    public async Task SaveWorkflowAsync_creates_workflow_and_persists_default_steps()
    {
        _workflowService.Setup(service => service.CreateWorkflowAsync("New Workflow", string.Empty, "Custom"))
            .ReturnsAsync(new WorkflowEntity
            {
                Id = 100,
                Name = "New Workflow",
                Category = "Custom"
            });
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(Array.Empty<WorkflowEntity>());

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());

        viewModel.CreateWorkflowCommand.Execute(null);
        viewModel.EditSteps.Should().ContainSingle();

        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        _workflowService.Verify(
            service => service.CreateWorkflowAsync("New Workflow", string.Empty, "Custom"),
            Times.Once);
        _workflowService.Verify(
            service => service.UpdateWorkflowAsync(It.Is<WorkflowEntity>(workflow =>
                workflow.Id == 100 &&
                workflow.Steps.Single().StepOrder == 1 &&
                workflow.Steps.Single().Name == "Step 1" &&
                workflow.Steps.Single().StepType == "AiPrompt" &&
                workflow.Steps.Single().PromptTemplate == "{{input}}")),
            Times.Once);

        viewModel.IsEditing.Should().BeFalse();
        viewModel.WorkflowOutcome.Should().Be(Outcome.Done("Workflow saved"));
    }

    [Fact]
    public async Task RunWorkflowAsync_maps_progress_outputs_and_completion_state()
    {
        _workflowService.Setup(service => service.GetWorkflowAsync(77))
            .ReturnsAsync(new WorkflowEntity
            {
                Id = 77,
                Name = "Document Review",
                Steps =
                [
                    new WorkflowStepEntity { Id = 1, StepOrder = 0, Name = "Analyze" },
                    new WorkflowStepEntity { Id = 2, StepOrder = 1, Name = "Draft" }
                ]
            });
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity
                {
                    Id = 77,
                    Name = "Document Review",
                    Category = "Analysis",
                    Steps =
                    [
                        new WorkflowStepEntity { Id = 1, StepOrder = 0, Name = "Analyze" },
                        new WorkflowStepEntity { Id = 2, StepOrder = 1, Name = "Draft" }
                    ]
                }
            ]);
        _workflowService.Setup(service => service.GetRecentRunsAsync(77, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WorkflowRunHistoryItem>());

        _workflowEngine.Setup(engine => engine.ExecuteWorkflowAsync(
                77,
                "Review this document",
                It.IsAny<IProgress<WorkflowStepResult>>(),
                It.IsAny<CancellationToken>()))
            .Returns<long, string, IProgress<WorkflowStepResult>?, CancellationToken>((_, _, progress, _) =>
            {
                progress?.Report(new WorkflowStepResult
                {
                    StepName = "Analyze",
                    StepOrder = 1,
                    Output = "analysis",
                    TokensUsed = 45,
                    DurationMs = 120,
                    ModelUsed = "llama3.1:8b",
                    Success = true
                });

                progress?.Report(new WorkflowStepResult
                {
                    StepName = "Draft",
                    StepOrder = 2,
                    Output = "final draft",
                    TokensUsed = 65,
                    DurationMs = 180,
                    ModelUsed = "llama3.1:8b",
                    Success = true
                });

                return Task.FromResult(new WorkflowRunResult
                {
                    WorkflowName = "Document Review",
                    FinalOutput = "final draft",
                    TotalTokensUsed = 110,
                    TotalDurationMs = 300,
                    Success = true
                });
            });

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For())
        {
            RunInput = "Review this document",
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 77,
                Name = "Document Review"
            }
        };

        // The view model relays workflow step progress through System.Progress<T>,
        // which marshals each report onto the SynchronizationContext captured when the
        // Progress<T> is constructed. In the running app that is the WinUI dispatcher -
        // a single-threaded FIFO queue - so step reports are delivered in order and
        // RunProgress lands on the final step. xUnit runs without an ambient context,
        // in which case Progress<T> falls back to unordered ThreadPool delivery; reports
        // can then execute out of order (leaving RunProgress at 1) or after the awaited
        // run completes. Install an ordered single-threaded context for the duration of
        // the run so the test faithfully reproduces the production dispatcher and is
        // deterministic.
        var originalContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new OrderedSynchronizationContext());
        try
        {
            await viewModel.RunWorkflowCommand.ExecuteAsync(77L);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }

        await WaitForAsync(() => viewModel.StepOutputs.Count == 2 && !viewModel.IsRunning, TimeSpan.FromSeconds(1));

        viewModel.RunOutput.Should().Be("final draft");
        viewModel.RunProgress.Should().Be(2);
        viewModel.StepOutputs.Should().HaveCount(2);
        viewModel.StepOutputs.Select(step => step.StepName).Should().BeEquivalentTo(["Analyze", "Draft"]);
        viewModel.StepOutputs.Select(step => step.Output).Should().Contain("final draft");
        viewModel.RunTotalTokens.Should().Be(110);
        viewModel.RunOutcome.Should().Be(Outcome.Done("Finished in 300 ms"));
    }

    [Fact]
    public async Task Selecting_workflow_loads_recent_runs()
    {
        _workflowService.Setup(service => service.GetRecentRunsAsync(42, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new WorkflowRunHistoryItem
                {
                    RunId = 7,
                    WorkflowId = 42,
                    Status = "completed",
                    StartedAt = new DateTime(2026, 4, 23, 15, 30, 0, DateTimeKind.Utc),
                    CompletedAt = new DateTime(2026, 4, 23, 15, 31, 0, DateTimeKind.Utc),
                    StepsCompleted = 2,
                    TotalSteps = 2,
                    TotalTokensUsed = 180,
                    DurationMs = 60000,
                    FinalOutput = "Completed brief",
                    StepResults =
                    [
                        new WorkflowStepResult
                        {
                            StepName = "Analyze",
                            StepOrder = 1,
                            Output = "analysis",
                            Success = true
                        }
                    ]
                }
            ]);

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For())
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 42,
                Name = "Research Brief",
                IsBuiltIn = true
            }
        };

        await Task.Delay(50);

        _workflowService.Verify(service => service.GetRecentRunsAsync(42, 8, It.IsAny<CancellationToken>()), Times.Once);
        viewModel.HasRecentRuns.Should().BeTrue();
        viewModel.RecentRuns.Should().ContainSingle();
        viewModel.RecentRuns[0].StatusText.Should().Be("Completed");
        viewModel.HasSelectedTemplateGuide.Should().BeTrue();
        viewModel.SelectedTemplateGuideSummary.Should().NotBeNullOrWhiteSpace();
        viewModel.HasSelectedTemplateGuideExamples.Should().BeTrue();
    }

    [Fact]
    public void OpenHistoricalRun_maps_stored_run_into_existing_result_surface()
    {
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());

        var startedAt = new DateTime(2026, 4, 23, 16, 0, 0, DateTimeKind.Utc);
        var historicalRun = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem
            {
                RunId = 11,
                WorkflowId = 42,
                Status = "failed",
                StartedAt = startedAt,
                CompletedAt = startedAt.AddSeconds(42),
                StepsCompleted = 1,
                TotalSteps = 2,
                TotalTokensUsed = 95,
                DurationMs = 42000,
                FinalOutput = "partial result",
                ErrorMessage = "Draft step timed out",
                StepResults =
                [
                    new WorkflowStepResult
                    {
                        StepName = "Analyze",
                        StepOrder = 1,
                        Output = "partial result",
                        TokensUsed = 95,
                        DurationMs = 42000,
                        Success = true
                    }
                ]
            },
            ReswLocalization.For());

        viewModel.OpenHistoricalRunCommand.Execute(historicalRun);

        viewModel.RunOutput.Should().Be("partial result");
        viewModel.RunErrorMessage.Should().Be("Draft step timed out");
        viewModel.HasStepOutputs.Should().BeTrue();
        viewModel.StepOutputs.Should().ContainSingle();
        viewModel.StepOutputs[0].StepName.Should().Be("Analyze");
        viewModel.RunResultContextText.Should().StartWith("Result of the run from");
        viewModel.IsShowingStoredRun.Should().BeTrue();
    }

    [Fact]
    public async Task Editing_a_built_in_workflow_opens_a_copy_in_the_editor_and_stores_nothing_until_it_is_saved()
    {
        _workflowService.Setup(service => service.GetWorkflowAsync(42))
            .ReturnsAsync(new WorkflowEntity
            {
                Id = 42,
                Name = "Research Brief",
                Description = "Starter template",
                Category = "Research",
                IsBuiltIn = true,
                Steps =
                [
                    new WorkflowStepEntity { Id = 1, StepOrder = 0, Name = "Topic Analysis", StepType = "AiPrompt", PromptTemplate = "{{input}}" },
                    new WorkflowStepEntity { Id = 2, StepOrder = 1, Name = "Summary", StepType = "AiPrompt", PromptTemplate = "{{previous_output}}" }
                ]
            });

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());
        viewModel.Workflows.Add(new WorkflowListItem { Id = 42, Name = "Research Brief", IsBuiltIn = true });
        viewModel.Workflows.Add(new WorkflowListItem { Id = 43, Name = "Research Brief Copy" });

        await viewModel.EditWorkflowCommand.ExecuteAsync(42L);

        viewModel.IsEditing.Should().BeTrue();
        viewModel.EditName.Should().Be("Research Brief Copy 2", "the first copy's name is taken");
        viewModel.EditDescription.Should().Be("Starter template");
        viewModel.EditCategory.Should().Be("Research");
        viewModel.EditSteps.Select(step => step.Name).Should().Equal("Topic Analysis", "Summary");
        viewModel.EditSteps.Select(step => step.StepOrder).Should().Equal(new[] { 1, 2 }, "steps are numbered from 1 whatever the template stores");
        viewModel.EditorNote.Should().Be("This is your copy of \"Research Brief\". Save it to keep it.");

        viewModel.CancelEditCommand.Execute(null);

        viewModel.IsEditing.Should().BeFalse();
        _workflowService.Verify(service => service.CreateWorkflowAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GetWorkflowExportJsonAsync_returns_serialized_workflow_json()
    {
        _workflowService.Setup(service => service.ExportWorkflowAsJsonAsync(42))
            .ReturnsAsync("{\"name\":\"Research Brief\"}");

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());

        var json = await viewModel.GetWorkflowExportJsonAsync(42);

        json.Should().Be("{\"name\":\"Research Brief\"}");
    }

    [Fact]
    public async Task ImportWorkflowAsync_selects_imported_workflow_after_reload()
    {
        const string workflowJson = "{\"name\":\"Imported Workflow\"}";

        _workflowService.Setup(service => service.ImportWorkflowFromJsonAsync(workflowJson))
            .ReturnsAsync(new WorkflowEntity
            {
                Id = 88,
                Name = "Imported Workflow",
                Description = "Imported from JSON",
                Category = "Custom",
                IsBuiltIn = false
            });
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity
                {
                    Id = 88,
                    Name = "Imported Workflow",
                    Description = "Imported from JSON",
                    Category = "Custom",
                    IsBuiltIn = false
                }
            ]);
        _workflowService.Setup(service => service.GetRecentRunsAsync(88, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WorkflowRunHistoryItem>());

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());

        await viewModel.ImportWorkflowCommand.ExecuteAsync(workflowJson);
        await Task.Delay(50);

        _workflowService.Verify(service => service.ImportWorkflowFromJsonAsync(workflowJson), Times.Once);
        viewModel.SelectedWorkflow.Should().NotBeNull();
        viewModel.SelectedWorkflow!.Id.Should().Be(88);
        viewModel.SelectedWorkflow.Name.Should().Be("Imported Workflow");
        viewModel.ShowWorkflowRunnerSection.Should().BeTrue();
        viewModel.ListOutcome.Should().Be(Outcome.Done("Workflow imported", "Imported Workflow"));
    }

    [Fact]
    public async Task Selecting_custom_workflow_hides_template_guide()
    {
        _workflowService.Setup(service => service.GetRecentRunsAsync(200, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WorkflowRunHistoryItem>());

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For())
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 200,
                Name = "My Custom Workflow",
                IsBuiltIn = false
            }
        };

        await Task.Delay(50);

        viewModel.HasSelectedTemplateGuide.Should().BeFalse();
        viewModel.SelectedTemplateGuideSummary.Should().BeEmpty();
        viewModel.SelectedTemplateGuideExamples.Should().BeEmpty();
    }

    [Fact]
    public void Selecting_a_workflow_replaces_the_empty_state_and_offers_what_its_kind_allows()
    {
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());

        viewModel.Workflows.Add(new WorkflowListItem
        {
            Id = 1,
            Name = "Research Brief",
            Category = "Research",
            Description = "Starter",
            IsBuiltIn = true
        });
        viewModel.Workflows.Add(new WorkflowListItem
        {
            Id = 2,
            Name = "Custom Workflow",
            Category = "Custom",
            Description = "User owned",
            IsBuiltIn = false
        });

        viewModel.ShowWorkflowStarterEmptyState.Should().BeTrue();
        viewModel.ShowWorkflowRunnerSection.Should().BeFalse();

        viewModel.SelectedWorkflow = viewModel.Workflows[0];

        viewModel.ShowWorkflowStarterEmptyState.Should().BeFalse();
        viewModel.ShowWorkflowRunnerSection.Should().BeTrue();
        viewModel.IsSelectedWorkflowBuiltIn.Should().BeTrue("a template is copied, not edited or deleted");
        viewModel.IsSelectedWorkflowOwn.Should().BeFalse();

        viewModel.SelectedWorkflow = viewModel.Workflows[1];

        viewModel.IsSelectedWorkflowBuiltIn.Should().BeFalse();
        viewModel.IsSelectedWorkflowOwn.Should().BeTrue();
        viewModel.SelectedWorkflowSummary.Should().Be("User owned", "without a guide the description says what it does");
    }

    [Fact]
    public async Task SaveCurrentResultToVaultAsync_imports_wrapped_workflow_result()
    {
        var savedDocument = new DocumentEntity
        {
            Id = 501,
            FileName = "Document Review Result 2026-04-23_090000.txt",
            FilePath = Path.Combine(Path.GetTempPath(), "workflow-result.txt"),
            FileType = "WorkflowResult"
        };

        string? importedPath = null;
        string? importedText = null;

        _documentService.Setup(service => service.ImportExternalContentAsync(
                It.IsAny<string>(),
                "WorkflowResult",
                It.IsAny<string>(),
                null,
                null,
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, string?, long?, CancellationToken>((path, _, _, _, _, _) =>
            {
                importedPath = path;
                importedText = File.ReadAllText(path);
            })
            .ReturnsAsync(savedDocument);

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            appPathService: _appPaths)
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 77,
                Name = "Document Review"
            },
            RunOutput = "final draft"
        };

        await viewModel.SaveCurrentResultToVaultCommand.ExecuteAsync(null);

        _documentService.Verify(service => service.ImportExternalContentAsync(
            It.IsAny<string>(),
            "WorkflowResult",
            It.IsAny<string>(),
            null,
            null,
            It.IsAny<CancellationToken>()), Times.Once);
        importedPath.Should().NotBeNullOrWhiteSpace();
        File.Exists(importedPath!).Should().BeTrue();
        importedPath!.Should().StartWith(_tempRoot,
            "workflow artifacts must be written under the injected temp root, never the real user profile (AX-QA-011)");
        importedText.Should().Contain("Workflow: Document Review");
        importedText.Should().Contain("Status: Completed").And.NotContain("Tokens:");
        importedText.Should().Contain("final draft");
        viewModel.ResultOutcome.Should().Be(Outcome.Done("Saved to the Knowledge Vault", savedDocument.FileName));
    }

    [Fact]
    public async Task SaveCurrentResultToVaultAsync_resolves_focused_stored_run_after_successful_save()
    {
        var savedDocument = new DocumentEntity
        {
            Id = 701,
            FileName = "Research Brief Result 2026-04-24_103000.txt",
            FilePath = Path.Combine(Path.GetTempPath(), "workflow-run-resolution.txt"),
            FileType = "WorkflowResult"
        };

        _documentService.Setup(service => service.ImportExternalContentAsync(
                It.IsAny<string>(),
                "WorkflowResult",
                It.IsAny<string>(),
                null,
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(savedDocument);

        var run = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem
            {
                RunId = 77,
                WorkflowId = 42,
                Status = "completed",
                StartedAt = new DateTime(2026, 4, 24, 10, 30, 0, DateTimeKind.Utc),
                FinalOutput = "stored result"
            },
            ReswLocalization.For())
        {
            IsFocused = true
        };

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            appPathService: _appPaths)
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 42,
                Name = "Research Brief"
            },
            RunOutput = "stored result",
            RunResultContextText = $"Result of the run from {run.StartedAtText}",
            IsShowingStoredRun = true,
            ArrivalText = "Opened stored workflow run for \"Research Brief\" from Operations"
        };
        viewModel.RecentRuns.Add(run);

        await viewModel.SaveCurrentResultToVaultCommand.ExecuteAsync(null);

        viewModel.ArrivalText.Should().BeEmpty();
        viewModel.RecentRuns.Should().OnlyContain(item => !item.IsFocused);
        viewModel.ResultOutcome!.IsDone.Should().BeTrue();
    }

    [Fact]
    public async Task SaveHistoricalRunToVaultAsync_imports_selected_run_content()
    {
        var savedDocument = new DocumentEntity
        {
            Id = 601,
            FileName = "Research Brief Result 2026-04-23_093000.txt",
            FilePath = Path.Combine(Path.GetTempPath(), "workflow-history-result.txt"),
            FileType = "WorkflowResult"
        };

        string? importedText = null;

        _documentService.Setup(service => service.ImportExternalContentAsync(
                It.IsAny<string>(),
                "WorkflowResult",
                It.IsAny<string>(),
                null,
                null,
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, string?, long?, CancellationToken>((path, _, _, _, _, _) =>
            {
                importedText = File.ReadAllText(path);
            })
            .ReturnsAsync(savedDocument);

        var run = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem
            {
                RunId = 12,
                WorkflowId = 42,
                Status = "completed",
                StartedAt = new DateTime(2026, 4, 23, 16, 30, 0, DateTimeKind.Utc),
                StepsCompleted = 2,
                TotalSteps = 2,
                FinalOutput = "brief summary"
            },
            ReswLocalization.For());

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            appPathService: _appPaths)
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 42,
                Name = "Research Brief"
            }
        };

        await viewModel.SaveHistoricalRunToVaultCommand.ExecuteAsync(run);

        importedText.Should().Contain("Workflow: Research Brief");
        importedText.Should().Contain("brief summary");
        run.Outcome.Should().Be(Outcome.Done("Saved to the Knowledge Vault", savedDocument.FileName), "it is said on the run's own row");
    }

    [Fact]
    public async Task ExportCurrentResultAsync_sends_workflow_artifact_to_export_service()
    {
        TextArtifactExportItem? capturedArtifact = null;

        _exportService.Setup(service => service.ExportTextArtifactAsync(
                It.IsAny<TextArtifactExportItem>(),
                It.IsAny<ExportOptions>(),
                It.IsAny<CancellationToken>()))
            .Callback<TextArtifactExportItem, ExportOptions, CancellationToken>((artifact, _, _) =>
            {
                capturedArtifact = artifact;
            })
            .ReturnsAsync(ExportResult.Ok(@"C:\exports\workflow-result.md", 128));

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            _exportService.Object)
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 77,
                Name = "Document Review"
            },
            RunOutput = "final draft",
            RunTotalTokens = 110,
            RunDurationMs = 300
        };

        await viewModel.ExportCurrentResultAsync(new ExportOptions
        {
            Format = ExportFormat.Markdown,
            IncludeMetadata = true
        });

        capturedArtifact.Should().NotBeNull();
        capturedArtifact!.Title.Should().Contain("Document Review Result");
        capturedArtifact.Content.Should().Be("final draft");
        capturedArtifact.Metadata.Should().ContainKey("Workflow");
        capturedArtifact.Metadata!["Workflow"].Should().Be("Document Review");
        viewModel.ResultOutcome.Should().Be(Outcome.Done("Exported to workflow-result.md"));
    }

    [Fact]
    public async Task ExportHistoricalRunAsync_sends_stored_run_artifact_to_export_service()
    {
        TextArtifactExportItem? capturedArtifact = null;

        _exportService.Setup(service => service.ExportTextArtifactAsync(
                It.IsAny<TextArtifactExportItem>(),
                It.IsAny<ExportOptions>(),
                It.IsAny<CancellationToken>()))
            .Callback<TextArtifactExportItem, ExportOptions, CancellationToken>((artifact, _, _) =>
            {
                capturedArtifact = artifact;
            })
            .ReturnsAsync(ExportResult.Ok(@"C:\exports\workflow-history.json", 256));

        var run = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem
            {
                RunId = 12,
                WorkflowId = 42,
                Status = "completed",
                StartedAt = new DateTime(2026, 4, 23, 16, 30, 0, DateTimeKind.Utc),
                StepsCompleted = 2,
                TotalSteps = 2,
                TotalTokensUsed = 180,
                DurationMs = 42000,
                FinalOutput = "brief summary"
            },
            ReswLocalization.For());

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            _exportService.Object)
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 42,
                Name = "Research Brief"
            }
        };

        await viewModel.ExportHistoricalRunAsync(run, new ExportOptions
        {
            Format = ExportFormat.Json,
            IncludeMetadata = true
        });

        capturedArtifact.Should().NotBeNull();
        capturedArtifact!.Content.Should().Be("brief summary");
        capturedArtifact.Metadata.Should().ContainKey("Status");
        capturedArtifact.Metadata!["Status"].Should().Be("Completed");
        capturedArtifact.Metadata["Workflow"].Should().Be("Research Brief");
        run.Outcome.Should().Be(Outcome.Done("Exported to workflow-history.json"));
    }

    [Fact]
    public async Task ExportHistoricalRunAsync_resolves_focused_stored_run_after_successful_export()
    {
        _exportService.Setup(service => service.ExportTextArtifactAsync(
                It.IsAny<TextArtifactExportItem>(),
                It.IsAny<ExportOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ExportResult.Ok(@"C:\exports\focused-workflow-run.json", 256));

        var run = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem
            {
                RunId = 12,
                WorkflowId = 42,
                Status = "completed",
                StartedAt = new DateTime(2026, 4, 23, 16, 30, 0, DateTimeKind.Utc),
                StepsCompleted = 2,
                TotalSteps = 2,
                FinalOutput = "brief summary"
            },
            ReswLocalization.For())
        {
            IsFocused = true
        };

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            _exportService.Object)
        {
            SelectedWorkflow = new WorkflowListItem
            {
                Id = 42,
                Name = "Research Brief"
            },
            ArrivalText = "Opened stored workflow run for \"Research Brief\" from Operations"
        };
        viewModel.RecentRuns.Add(run);

        await viewModel.ExportHistoricalRunAsync(run, new ExportOptions
        {
            Format = ExportFormat.Json,
            IncludeMetadata = true
        });

        viewModel.ArrivalText.Should().BeEmpty();
        viewModel.RecentRuns.Should().OnlyContain(item => !item.IsFocused);
        run.Outcome.Should().Be(Outcome.Done("Exported to focused-workflow-run.json"));
    }

    [Fact]
    public async Task InitializeAsync_consumes_pending_workflow_launch_request()
    {
        _workflowService.Setup(service => service.SeedBuiltInWorkflowsAsync())
            .Returns(Task.CompletedTask);
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity
                {
                    Id = 10,
                    Name = "Summarize & Act",
                    Category = "Writing",
                    IsBuiltIn = true
                }
            ]);
        _workflowService.Setup(service => service.GetRecentRunsAsync(10, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WorkflowRunHistoryItem>());
        _workflowLaunchService.Setup(service => service.ConsumePendingRequest())
            .Returns(new WorkflowLaunchRequest
            {
                InputText = "Source: Knowledge Vault document",
                SourceLabel = "Loaded document context from \"QuarterlyPlan.pdf\"",
                RecommendedWorkflowName = "Summarize & Act"
            });

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            exportService: null,
            workflowLaunchService: _workflowLaunchService.Object);

        await viewModel.InitializeAsync();
        await WaitForAsync(() => viewModel.SelectedWorkflow?.Id == 10, TimeSpan.FromSeconds(1));

        viewModel.RunInput.Should().Be("Source: Knowledge Vault document");
        viewModel.SelectedWorkflow.Should().NotBeNull();
        viewModel.SelectedWorkflow!.Name.Should().Be("Summarize & Act");
        viewModel.ArrivalText.Should().Be("Loaded document context from \"QuarterlyPlan.pdf\"");
    }

    [Fact]
    public void OpenKnowledgeVaultCommand_navigates_to_vault()
    {
        string? navigatedPage = null;

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For())
        {
            NavigateRequested = (page, _) => navigatedPage = page
        };

        viewModel.OpenKnowledgeVaultCommand.Execute(null);

        navigatedPage.Should().Be("KnowledgeVault");
    }

    [Fact]
    public async Task InitializeAsync_consumes_pending_operations_run_request_and_reopens_run()
    {
        _workflowService.Setup(service => service.SeedBuiltInWorkflowsAsync())
            .Returns(Task.CompletedTask);
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity
                {
                    Id = 42,
                    Name = "Research Briefing",
                    Category = "Research"
                }
            ]);
        _workflowService.Setup(service => service.GetRecentRunsAsync(42, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new WorkflowRunHistoryItem
                {
                    RunId = 77,
                    WorkflowId = 42,
                    Status = "completed",
                    StartedAt = new DateTime(2026, 4, 23, 17, 0, 0, DateTimeKind.Utc),
                    CompletedAt = new DateTime(2026, 4, 23, 17, 1, 0, DateTimeKind.Utc),
                    StepsCompleted = 2,
                    TotalSteps = 2,
                    FinalOutput = "stored result",
                    StepResults =
                    [
                        new WorkflowStepResult
                        {
                            StepName = "Analyze",
                            StepOrder = 1,
                            Output = "stored result",
                            Success = true
                        }
                    ]
                }
            ]);
        _operationsDrillInService.Setup(service => service.ConsumePendingWorkflowRunRequest())
            .Returns(new OperationsWorkflowRunDrillInRequest(
                42,
                77,
                "Opened stored workflow run for \"Research Briefing\" from Operations"));

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            exportService: null,
            workflowLaunchService: null,
            operationsDrillInService: _operationsDrillInService.Object);

        await viewModel.InitializeAsync();
        await WaitForAsync(() => viewModel.RecentRuns.Count == 1, TimeSpan.FromSeconds(1));

        viewModel.SelectedWorkflow.Should().NotBeNull();
        viewModel.SelectedWorkflow!.Id.Should().Be(42);
        viewModel.RecentRuns[0].RunId.Should().Be(77);
        viewModel.RecentRuns[0].IsFocused.Should().BeTrue();
        viewModel.RunOutput.Should().Be("stored result");
        viewModel.RunResultContextText.Should().StartWith("Result of the run from");
        viewModel.ArrivalText.Should().Contain("Research Briefing");
    }

    [Fact]
    public async Task DismissFocusedWorkflowRunLandingCommand_clears_banner_row_focus_and_status()
    {
        _workflowService.Setup(service => service.SeedBuiltInWorkflowsAsync())
            .Returns(Task.CompletedTask);
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity
                {
                    Id = 42,
                    Name = "Research Briefing",
                    Category = "Research"
                }
            ]);
        _workflowService.Setup(service => service.GetRecentRunsAsync(42, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new WorkflowRunHistoryItem
                {
                    RunId = 77,
                    WorkflowId = 42,
                    Status = "completed",
                    StartedAt = new DateTime(2026, 4, 23, 17, 0, 0, DateTimeKind.Utc),
                    CompletedAt = new DateTime(2026, 4, 23, 17, 1, 0, DateTimeKind.Utc),
                    StepsCompleted = 2,
                    TotalSteps = 2,
                    FinalOutput = "stored result",
                    StepResults =
                    [
                        new WorkflowStepResult
                        {
                            StepName = "Analyze",
                            StepOrder = 1,
                            Output = "stored result",
                            Success = true
                        }
                    ]
                }
            ]);
        _operationsDrillInService.Setup(service => service.ConsumePendingWorkflowRunRequest())
            .Returns(new OperationsWorkflowRunDrillInRequest(
                42,
                77,
                "Opened stored workflow run for \"Research Briefing\" from Operations"));

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            exportService: null,
            workflowLaunchService: null,
            operationsDrillInService: _operationsDrillInService.Object);

        await viewModel.InitializeAsync();
        await WaitForAsync(() => viewModel.RecentRuns.Count == 1, TimeSpan.FromSeconds(1));

        viewModel.DismissFocusedWorkflowRunLandingCommand.Execute(null);

        viewModel.ArrivalText.Should().BeEmpty();
        viewModel.RecentRuns.Should().OnlyContain(run => !run.IsFocused);
    }

    private static async Task WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var startedAt = DateTime.UtcNow;
        while (DateTime.UtcNow - startedAt < timeout)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Condition was not met within the expected time.");
    }

    /// <summary>
    /// A single-threaded, FIFO-ordered <see cref="SynchronizationContext"/> that mirrors the
    /// WinUI dispatcher used in the running app. Callbacks posted by <see cref="System.Progress{T}"/>
    /// are executed synchronously in the exact order they are reported, so progress-driven state
    /// (step outputs, run progress) is observed deterministically rather than racing on the
    /// thread pool. Posting synchronously is safe here because workflow step results are reported
    /// synchronously by the test's workflow-engine stub.
    /// </summary>
    private sealed class OrderedSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public override SynchronizationContext CreateCopy() => this;
    }

    // ---- Editing identity, ConfigJson round-trip, cancelled runs ----

    /// <summary>The steps the workflow had when it was written.</summary>
    private IReadOnlyList<WorkflowStepEntity> _savedSteps = [];

    private WorkflowBuilderViewModel CreateEditingViewModel(long workflowId, bool isBuiltIn = false, string? configJson = null)
    {
        _workflowService.Setup(service => service.GetWorkflowAsync(workflowId))
            .ReturnsAsync(() => new WorkflowEntity
            {
                Id = workflowId,
                Name = $"Workflow {workflowId}",
                Category = "Custom",
                IsBuiltIn = isBuiltIn,
                Steps =
                [
                    new WorkflowStepEntity
                    {
                        Id = 5,
                        StepOrder = 1,
                        Name = "Transform",
                        StepType = "TextTransform",
                        PromptTemplate = "{{input}}",
                        ConfigJson = configJson,
                    }
                ]
            });
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(Array.Empty<WorkflowEntity>());
        _workflowService.Setup(service => service.UpdateWorkflowAsync(It.IsAny<WorkflowEntity>()))
            .Callback((WorkflowEntity workflow) => _savedSteps = [.. workflow.Steps])
            .Returns(Task.CompletedTask);

        return new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());
    }

    [Fact]
    public async Task SaveWorkflowAsync_updates_the_workflow_opened_for_editing_even_if_the_selection_moved()
    {
        var viewModel = CreateEditingViewModel(10);
        await viewModel.EditWorkflowCommand.ExecuteAsync(10L);

        // The list binds its selection two-way; a click elsewhere must not redirect the save.
        viewModel.SelectedWorkflow = new WorkflowListItem { Id = 99, Name = "Someone else" };
        viewModel.EditName = "Renamed";
        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        _workflowService.Verify(service => service.UpdateWorkflowAsync(It.Is<WorkflowEntity>(w => w.Id == 10 && w.Name == "Renamed")), Times.Once);
        _workflowService.Verify(service => service.GetWorkflowAsync(99), Times.Never);
        _savedSteps.Should().ContainSingle();
    }

    [Fact]
    public async Task Saving_writes_the_workflow_and_all_its_steps_at_once()
    {
        using var factory = new TestDbContextFactory();
        await using var db = factory.CreateContext();
        var service = new WorkflowService(db, Serilog.Core.Logger.None);
        var workflow = await service.CreateWorkflowAsync("Weekly report", null, "Custom");
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 1, Name = "Collect", StepType = "AiPrompt" });
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 2, Name = "Write", StepType = "AiPrompt" });
        await service.UpdateWorkflowAsync(workflow);

        // A write that fails halfway would leave the workflow without the steps not written yet.
        var writes = 0;
        db.SavingChanges += (_, _) => writes++;
        var viewModel = new WorkflowBuilderViewModel(
            service, _workflowEngine.Object, _documentService.Object, ReswLocalization.For());
        await viewModel.EditWorkflowCommand.ExecuteAsync(workflow.Id);
        viewModel.EditSteps[0].Name = "Collect notes";
        viewModel.AddStepCommand.Execute(null);
        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        writes.Should().Be(1);
        await using var stored = factory.CreateContext();
        stored.WorkflowSteps.OrderBy(step => step.StepOrder).Select(step => step.Name)
            .Should().Equal("Collect notes", "Write", "Step 3");
    }

    [Fact]
    public async Task A_new_workflow_that_could_not_be_saved_completely_is_not_created_twice()
    {
        var viewModel = CreateEditingViewModel(20);
        _workflowService.Setup(service => service.CreateWorkflowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(new WorkflowEntity { Id = 20, Name = "New Workflow", Category = "Custom" });
        _workflowService.SetupSequence(service => service.UpdateWorkflowAsync(It.IsAny<WorkflowEntity>()))
            .ThrowsAsync(new IOException("disk full"))
            .Returns(Task.CompletedTask);

        viewModel.CreateWorkflowCommand.Execute(null);
        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);
        viewModel.SaveOutcome!.IsFailure.Should().BeTrue();
        viewModel.IsEditing.Should().BeTrue();

        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        viewModel.IsEditing.Should().BeFalse();
        _workflowService.Verify(
            service => service.CreateWorkflowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task SaveWorkflowAsync_keeps_each_steps_config_json()
    {
        const string config = "{\"transform\":\"lowercase\"}";
        var viewModel = CreateEditingViewModel(11, configJson: config);
        await viewModel.EditWorkflowCommand.ExecuteAsync(11L);

        viewModel.EditSteps.Single().ConfigJson.Should().Be(config);
        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        _savedSteps.Should().ContainSingle().Which.ConfigJson.Should().Be(config);
    }

    [Fact]
    public async Task SaveWorkflowAsync_never_overwrites_a_built_in_workflow()
    {
        var viewModel = CreateEditingViewModel(12, isBuiltIn: true);
        _workflowService.Setup(service => service.CreateWorkflowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(new WorkflowEntity { Id = 300, Name = "Workflow 12 Copy", Category = "Custom" });

        await viewModel.EditWorkflowCommand.ExecuteAsync(12L);
        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        _workflowService.Verify(service => service.UpdateWorkflowAsync(It.Is<WorkflowEntity>(w => w.Id != 300)), Times.Never);
        _workflowService.Verify(service => service.CreateWorkflowAsync("Workflow 12 Copy", It.IsAny<string?>(), "Custom"), Times.Once);
        _savedSteps.Should().ContainSingle();
    }

    [Fact]
    public async Task Workflow_list_selection_is_locked_while_editing()
    {
        var viewModel = CreateEditingViewModel(13);
        viewModel.CanChangeWorkflowSelection.Should().BeTrue();

        await viewModel.EditWorkflowCommand.ExecuteAsync(13L);
        viewModel.CanChangeWorkflowSelection.Should().BeFalse();

        viewModel.CancelEditCommand.Execute(null);
        viewModel.CanChangeWorkflowSelection.Should().BeTrue();
    }

    [Fact]
    public async Task RunWorkflowAsync_reports_a_cancelled_run_as_cancelled_not_failed()
    {
        _workflowService.Setup(service => service.GetWorkflowAsync(77))
            .ReturnsAsync(new WorkflowEntity { Id = 77, Name = "Wf", Steps = [new WorkflowStepEntity { Id = 1, Name = "S" }] });
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(Array.Empty<WorkflowEntity>());
        _workflowEngine.Setup(engine => engine.ExecuteWorkflowAsync(77, "in", It.IsAny<IProgress<WorkflowStepResult>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowRunResult { WorkflowName = "Wf", Success = false, WasCancelled = true });

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For())
        {
            RunInput = "in",
        };

        await viewModel.RunWorkflowCommand.ExecuteAsync(77L);

        viewModel.RunOutcome.Should().Be(Outcome.Stopped("Cancelled. Steps finished before that: 0"));
    }

    [Fact]
    public async Task A_finished_run_keeps_its_result_on_screen_when_the_list_is_read_again()
    {
        // The list box empties its selection when its rows go. Reading the list again after every
        // run did that, and with the selection the result that had just been made was cleared.
        var viewModel = CreateRunningViewModel(new WorkflowRunResult { WorkflowName = "Wf", Success = true, FinalOutput = "result" });
        viewModel.Workflows.CollectionChanged += (_, change) =>
        {
            if (change.Action != NotifyCollectionChangedAction.Add)
            {
                viewModel.SelectedWorkflow = null;
            }
        };

        await viewModel.RunWorkflowCommand.ExecuteAsync(77L);

        viewModel.RunOutput.Should().Be("result");
        viewModel.RunOutcome!.IsDone.Should().BeTrue();
        viewModel.SelectedWorkflow!.RunCount.Should().Be(3, "the row is brought up to date in place");
        viewModel.RecentRuns.Should().ContainSingle("the run just made is listed");
    }

    [Fact]
    public async Task Picking_another_workflow_takes_the_first_ones_result_off_the_screen()
    {
        var viewModel = CreateRunningViewModel(new WorkflowRunResult { WorkflowName = "Wf", Success = true, FinalOutput = "result" });
        await viewModel.RunWorkflowCommand.ExecuteAsync(77L);

        viewModel.SelectedWorkflow = viewModel.Workflows.Single(row => row.Id == 78);

        viewModel.HasRunOutput.Should().BeFalse("it would be saved under the other workflow's name");
        viewModel.RunOutcome.Should().BeNull();
    }

    [Fact]
    public async Task A_failed_step_is_named_and_shown_with_its_reason()
    {
        var failed = new WorkflowStepResult { StepName = "Draft", StepOrder = 1, Success = false, ErrorMessage = "Unknown transform" };
        var viewModel = CreateRunningViewModel(new WorkflowRunResult { WorkflowName = "Wf", Success = false, Steps = [failed] });

        await viewModel.RunWorkflowCommand.ExecuteAsync(77L);

        viewModel.RunOutcome.Should().Be(Outcome.Failed("Step 1 failed. The reason is under Step Outputs."));
        viewModel.HasRunOutput.Should().BeFalse("there is nothing to save or export");
    }

    [Fact]
    public async Task A_run_that_breaks_off_does_not_show_the_programs_reason()
    {
        var viewModel = CreateRunningViewModel(new WorkflowRunResult());
        _workflowEngine.Setup(engine => engine.ExecuteWorkflowAsync(77, "in", It.IsAny<IProgress<WorkflowStepResult>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SQLite Error 5: database is locked"));

        await viewModel.RunWorkflowCommand.ExecuteAsync(77L);

        viewModel.RunOutcome.Should().Be(Outcome.Failed("The workflow did not finish. Try again; the log has the reason."));
    }

    [Fact]
    public void Run_waits_for_text_to_work_on()
    {
        var viewModel = CreateRunningViewModel(new WorkflowRunResult());

        viewModel.RunInput = "  ";
        viewModel.CanRunSelectedWorkflow.Should().BeFalse();

        viewModel.RunInput = "in";
        viewModel.CanRunSelectedWorkflow.Should().BeTrue();
    }

    [Theory]
    [InlineData("\n## Key points\r\n\r\n- one", "Key points: one")]
    [InlineData("- **Cheaper** offer: B", "Cheaper offer: B")]
    [InlineData(" \n", "")]
    public void A_runs_row_shows_how_its_result_begins(string output, string shown)
    {
        var run = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem { RunId = 1, Status = "completed", FinalOutput = output }, ReswLocalization.For());

        run.PreviewText.Should().Be(shown);
        run.HasSomethingToOpen.Should().Be(shown.Length > 0);
    }

    [Fact]
    public async Task A_workflow_is_deleted_only_when_that_is_confirmed()
    {
        var viewModel = CreateRunningViewModel(new WorkflowRunResult());
        ConfirmationRequest? asked = null;
        viewModel.ConfirmDestructiveActionAsync = request =>
        {
            asked = request;
            return Task.FromResult(false);
        };

        await viewModel.DeleteWorkflowCommand.ExecuteAsync(77L);

        asked!.Message.Should().StartWith("\"Wf\" and the results of its runs will be deleted.");
        _workflowService.Verify(service => service.DeleteWorkflowAsync(It.IsAny<long>()), Times.Never);

        viewModel.ConfirmDestructiveActionAsync = _ => Task.FromResult(true);
        await viewModel.DeleteWorkflowCommand.ExecuteAsync(77L);

        _workflowService.Verify(service => service.DeleteWorkflowAsync(77), Times.Once);
        viewModel.ListOutcome.Should().Be(Outcome.Done("Workflow deleted", "Wf"));
    }

    [Fact]
    public async Task A_result_saved_a_second_time_is_said_to_be_there_already()
    {
        // From its row in Recent Runs or from the screen, it is the same run and the same document.
        var viewModel = CreateRunningViewModel(new WorkflowRunResult { WorkflowName = "Wf", Success = true, FinalOutput = "result", TotalDurationMs = 5 });
        var saved = new List<string>();
        _documentService.Setup(service => service.ImportExternalContentAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), null, null, It.IsAny<CancellationToken>()))
            .Returns(async (string path, string _, string name, string? _, long? _, CancellationToken _) =>
            {
                saved.Add(await HashHelper.ComputeFileHashAsync(path));
                return new DocumentEntity { Id = 9, FileName = name };
            });
        _documentService.Setup(service => service.GetDocumentByHashAsync(It.IsAny<string>()))
            .ReturnsAsync((string hash) => saved.Contains(hash) ? new DocumentEntity { Id = 9, FileName = "Wf Result.txt" } : null);
        await viewModel.RunWorkflowCommand.ExecuteAsync(77L);

        await viewModel.SaveCurrentResultToVaultCommand.ExecuteAsync(null);
        viewModel.ResultOutcome!.Text.Should().Be("Saved to the Knowledge Vault");

        await viewModel.SaveHistoricalRunToVaultCommand.ExecuteAsync(viewModel.RecentRuns[0]);

        viewModel.RecentRuns[0].Outcome.Should().Be(Outcome.Done("Already in the Knowledge Vault", "Wf Result.txt"));
        saved.Should().ContainSingle();
    }

    [Fact]
    public async Task Text_that_is_no_workflow_says_where_to_get_one()
    {
        var viewModel = CreateRunningViewModel(new WorkflowRunResult());
        _workflowService.Setup(service => service.ImportWorkflowFromJsonAsync("notes"))
            .ThrowsAsync(new System.Text.Json.JsonException("'n' is an invalid start of a value."));

        await viewModel.ImportWorkflowCommand.ExecuteAsync("notes");

        viewModel.ListOutcome.Should().Be(Outcome.Failed(
            "This is not a workflow. In the app that has it, choose Copy as JSON and paste it here again."));
    }

    /// <summary>Two workflows in the list, 77 selected with text to work on; its run ends with <paramref name="result"/>.</summary>
    private WorkflowBuilderViewModel CreateRunningViewModel(WorkflowRunResult result)
    {
        WorkflowEntity Stored(long id, string name) =>
            new() { Id = id, Name = name, Category = "Custom", RunCount = 3, Steps = [new WorkflowStepEntity { Id = id, Name = "S" }] };

        _workflowService.Setup(service => service.GetWorkflowAsync(77)).ReturnsAsync(Stored(77, "Wf"));
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>())).ReturnsAsync([Stored(77, "Wf"), Stored(78, "Other")]);
        _workflowService.Setup(service => service.GetRecentRunsAsync(77, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new WorkflowRunHistoryItem { RunId = 1, WorkflowId = 77, Status = "completed", FinalOutput = "result" }]);
        _workflowEngine.Setup(engine => engine.ExecuteWorkflowAsync(77, "in", It.IsAny<IProgress<WorkflowStepResult>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For(),
            appPathService: _appPaths)
        {
            RunInput = "in",
        };
        viewModel.Workflows.Add(new WorkflowListItem { Id = 77, Name = "Wf" });
        viewModel.Workflows.Add(new WorkflowListItem { Id = 78, Name = "Other" });
        viewModel.SelectedWorkflow = viewModel.Workflows[0];
        return viewModel;
    }

    // ---- Step settings editor ----

    [Fact]
    public void The_step_type_list_offers_every_type_the_engine_runs()
    {
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());

        viewModel.StepTypes.Should().Equal("AiPrompt", "DocumentLookup", "TextTransform", "ConditionalBranch", "OutputFormat");
    }

    [Fact]
    public void The_settings_box_is_offered_for_the_step_types_that_read_settings()
    {
        var step = new WorkflowStepItem(ReswLocalization.For());
        var changed = new List<string?>();
        step.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        step.HasSettings.Should().BeFalse();
        step.ConfigExample.Should().BeEmpty();
        step.ConfigHint.Should().BeEmpty();

        step.StepType = "OutputFormat";

        step.HasSettings.Should().BeTrue();
        step.ConfigExample.Should().Be("{\"format\": \"bullet_list\"}");
        step.ConfigHint.Should().Be(
            "Optional. \"format\" is one of: json, markdown, html, bullet_list, numbered_list. \"prefix\" and \"suffix\" add text before and after the output.");
        changed.Should().Contain(new[]
        {
            nameof(WorkflowStepItem.HasSettings),
            nameof(WorkflowStepItem.ConfigExample),
            nameof(WorkflowStepItem.ConfigHint),
        });
    }

    [Fact]
    public void Settings_are_checked_as_they_are_typed()
    {
        var step = new WorkflowStepItem(ReswLocalization.For()) { StepType = "TextTransform" };
        var changed = new List<string?>();
        step.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        step.ConfigText = "{\"transform\": \"upper\"}";

        step.ConfigJson.Should().Be("{\"transform\": \"upper\"}");
        step.HasConfigError.Should().BeTrue();
        step.ConfigError.Should().Be(
            "\"transform\" cannot be \"upper\". Use one of: uppercase, lowercase, titlecase, trim, extract_lines, word_count, char_count, reverse_lines, deduplicate_lines, sort_lines, number_lines.");
        changed.Should().Contain(new[]
        {
            nameof(WorkflowStepItem.ConfigText),
            nameof(WorkflowStepItem.ConfigError),
            nameof(WorkflowStepItem.HasConfigError),
        });

        step.ConfigText = "{\"transform\": \"uppercase\"}";

        step.HasConfigError.Should().BeFalse();
        step.ConfigError.Should().BeEmpty();
    }

    [Fact]
    public void Changing_the_step_type_checks_the_settings_again()
    {
        var step = new WorkflowStepItem(ReswLocalization.For()) { StepType = "TextTransform", ConfigJson = "{\"transform\": \"lowercase\"}" };
        step.HasConfigError.Should().BeFalse();

        step.StepType = "ConditionalBranch";

        step.HasConfigError.Should().BeTrue();
        step.ConfigError.Should().StartWith("This step type has no setting named \"transform\"");

        // A prompt step reads no settings, so what is left in them is not an error.
        step.StepType = "AiPrompt";

        step.HasSettings.Should().BeFalse();
        step.HasConfigError.Should().BeFalse();
        step.ConfigError.Should().BeEmpty();
    }

    [Fact]
    public void A_new_conditional_branch_says_it_needs_settings()
    {
        var step = new WorkflowStepItem(ReswLocalization.For()) { StepType = "ConditionalBranch" };

        step.ConfigText.Should().BeEmpty();
        step.HasConfigError.Should().BeTrue();
        step.ConfigError.Should().Be("This step type needs settings. The empty box shows an example to start from.");
    }

    [Theory]
    [InlineData("ConditionalBranch", "")]
    [InlineData("DocumentLookup", "{\"collectionId\": 3,}")]
    [InlineData("DocumentLookup", "[3]")]
    [InlineData("DocumentLookup", "{\"collection\": 3}")]
    [InlineData("TextTransform", "{\"transform\": 1}")]
    [InlineData("DocumentLookup", "{\"collectionId\": \"3\"}")]
    [InlineData("OutputFormat", "{\"format\": \"table\"}")]
    [InlineData("ConditionalBranch", "{\"condition\": \"matches\", \"value\": \"(\"}")]
    public void Settings_that_cannot_be_used_say_what_is_wrong_with_them(string stepType, string configJson)
    {
        var step = new WorkflowStepItem(ReswLocalization.For()) { StepType = stepType, ConfigJson = configJson };

        step.HasConfigError.Should().BeTrue();
        step.ConfigError.Should().NotBeEmpty().And.NotContain("WfBuilder_");
        step.ConfigHint.Should().NotBeEmpty().And.NotContain("WfBuilder_");
    }

    [Fact]
    public void Steps_use_the_view_models_language()
    {
        var german = ReswLocalization.For("de");
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            german);
        viewModel.CreateWorkflowCommand.Execute(null);
        viewModel.AddStepCommand.Execute(null);

        var step = viewModel.EditSteps.Last();
        step.StepType = "OutputFormat";
        step.ConfigText = "{\"suffix\": 2}";

        step.ConfigError.Should().Be(german.GetString("WfBuilder_StepSettingsNotText", "suffix"));
    }

    [Fact]
    public async Task SaveWorkflowAsync_refuses_settings_the_engine_cannot_use_until_they_are_fixed()
    {
        var viewModel = CreateEditingViewModel(14, configJson: "{\"transform\": \"shout\"}");
        await viewModel.EditWorkflowCommand.ExecuteAsync(14L);
        viewModel.EditSteps.Single().HasConfigError.Should().BeTrue();

        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        _workflowService.Verify(service => service.UpdateWorkflowAsync(It.IsAny<WorkflowEntity>()), Times.Never);
        viewModel.IsEditing.Should().BeTrue();
        viewModel.SaveOutcome.Should().Be(Outcome.Failed("Step 1 has settings that cannot be used. Fix them before saving the workflow."));

        viewModel.EditSteps.Single().ConfigText = "{\"transform\": \"uppercase\"}";
        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        _savedSteps.Should().ContainSingle().Which.ConfigJson.Should().Be("{\"transform\": \"uppercase\"}");
        viewModel.IsEditing.Should().BeFalse();
    }

    // ---- Page messages in the UI language ----

    [Fact]
    public void Run_history_items_name_the_status_and_counts_in_the_UI_language()
    {
        var single = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem { RunId = 1, Status = "cancelled", StepsCompleted = 0, TotalSteps = 1, TotalTokensUsed = 1 },
            ReswLocalization.For());
        var several = new WorkflowRunHistoryDisplayItem(
            new WorkflowRunHistoryItem { RunId = 2, Status = "completed", StepsCompleted = 2, TotalSteps = 3, TotalTokensUsed = 180, DurationMs = 42 },
            ReswLocalization.For());

        single.StatusText.Should().Be("Cancelled");
        single.DetailText.Should().Be("Steps: 0 of 1, tokens: 1");
        several.StatusText.Should().Be("Completed");
        several.DetailText.Should().Be("Steps: 2 of 3, tokens: 180, 42 ms");
    }

    [Fact]
    public void A_new_workflow_and_its_steps_take_their_default_names_from_the_resources()
    {
        var german = ReswLocalization.For("de");
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            german);

        viewModel.CreateWorkflowCommand.Execute(null);
        viewModel.AddStepCommand.Execute(null);

        viewModel.EditName.Should().Be(german.GetString("WfBuilder_NewWorkflowName"));
        viewModel.EditSteps.Select(step => step.Name).Should().Equal(
            german.GetString("WfBuilder_DefaultStepName", 1), german.GetString("WfBuilder_DefaultStepName", 2));
        viewModel.EditCategory.Should().Be("Custom", "the category is a stored value, not display text");
    }

    [Fact]
    public void Template_guides_come_from_the_resources()
    {
        _workflowService.Setup(service => service.GetRecentRunsAsync(1, 8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WorkflowRunHistoryItem>());
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());
        viewModel.Workflows.Add(new WorkflowListItem { Id = 1, Name = "Document Review", Category = "Writing", IsBuiltIn = true });

        viewModel.SelectedWorkflow = viewModel.Workflows[0];

        viewModel.SelectedWorkflowSummary.Should().Be(viewModel.SelectedTemplateGuideSummary);
        viewModel.SelectedTemplateGuideSummary.Should().StartWith("Review a document, surface what is working");
        viewModel.SelectedTemplateGuideExamples.Should().HaveCount(3);
        viewModel.SelectedTemplateGuideBestFor.Should().StartWith("Draft proposals, client documents");
    }

    [Fact]
    public async Task Categories_are_shown_in_the_UI_language_while_the_stored_value_stays()
    {
        // The workflow list and the editor dropdown showed the stored
        // category ("Research") in every language.
        _workflowService.Setup(service => service.SeedBuiltInWorkflowsAsync())
            .Returns(Task.CompletedTask);
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity { Id = 42, Name = "Market Scan", Category = "Research", IsBuiltIn = true },
                new WorkflowEntity { Id = 43, Name = "Imported", Category = "Marketing" }
            ]);
        var german = AgentX.Tests.Helpers.ReswLocalization.For("de");
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            german);

        await viewModel.InitializeAsync();

        var research = german.GetString("WfBuilder_CategoryResearch");
        research.Should().NotBe("Research").And.NotBe("WfBuilder_CategoryResearch");
        viewModel.Workflows.Select(workflow => workflow.CategoryLabel).Should().Equal(research, "Marketing");
        viewModel.Workflows.Select(workflow => workflow.Category).Should().Equal("Research", "Marketing");

        viewModel.CategoryOptions.Should().Equal(
            german.GetString("WfBuilder_CategoryCustom"),
            research,
            german.GetString("WfBuilder_CategoryWriting"),
            german.GetString("WfBuilder_CategoryAnalysis"),
            german.GetString("WfBuilder_CategoryProductivity"));
    }

    [Fact]
    public void Category_dropdown_selects_by_index_so_the_stored_category_stays_English()
    {
        // The dropdown bound the stored value itself, so it could only list the English names.
        var viewModel = new WorkflowBuilderViewModel(
            _workflowService.Object,
            _workflowEngine.Object,
            _documentService.Object,
            ReswLocalization.For());
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.CategoryOptions.Should().Equal("Custom", "Research", "Writing", "Analysis", "Productivity");
        viewModel.SelectedCategoryIndex.Should().Be(0);

        viewModel.SelectedCategoryIndex = 3;

        viewModel.EditCategory.Should().Be("Analysis");
        changed.Should().Contain(nameof(WorkflowBuilderViewModel.SelectedCategoryIndex));

        viewModel.EditCategory = "Marketing";
        viewModel.SelectedCategoryIndex.Should().Be(-1);

        viewModel.SelectedCategoryIndex = -1;

        viewModel.EditCategory.Should().Be("Marketing", "a category the dropdown does not offer stays as stored");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public async Task SaveWorkflowAsync_saves_a_cleared_settings_box_as_no_settings(string cleared)
    {
        var viewModel = CreateEditingViewModel(15, configJson: "{\"transform\":\"lowercase\"}");
        await viewModel.EditWorkflowCommand.ExecuteAsync(15L);

        viewModel.EditSteps.Single().ConfigText = cleared;
        await viewModel.SaveWorkflowCommand.ExecuteAsync(null);

        _savedSteps.Should().ContainSingle().Which.ConfigJson.Should().BeNull();
    }
}
