using System.Text.Json;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Workflows;
using AgentX.Core.Services.Workflows.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class WorkflowServiceTests : IDisposable
{
    private readonly TestDbContextFactory _dbFactory = new();

    public void Dispose()
    {
        _dbFactory.Dispose();
    }

    [Fact]
    public async Task GetRecentRunsAsync_returns_newest_runs_with_parsed_step_results()
    {
        using var db = _dbFactory.CreateContext();

        var workflow = new WorkflowEntity
        {
            Name = "Research Brief",
            Category = "Research",
            CreatedAt = new DateTime(2026, 4, 23, 14, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2026, 4, 23, 14, 0, 0, DateTimeKind.Utc),
            IsBuiltIn = false,
            IsEnabled = true
        };

        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();

        db.WorkflowRuns.AddRange(
            new WorkflowRunEntity
            {
                WorkflowId = workflow.Id,
                Status = "completed",
                StartedAt = new DateTime(2026, 4, 23, 14, 10, 0, DateTimeKind.Utc),
                CompletedAt = new DateTime(2026, 4, 23, 14, 11, 0, DateTimeKind.Utc),
                StepsCompleted = 1,
                TotalSteps = 1,
                TotalTokensUsed = 80,
                FinalOutput = "older output",
                StepOutputsJson = SerializeSteps(
                [
                    new WorkflowStepResult
                    {
                        StepName = "Summarize",
                        StepOrder = 1,
                        Output = "older output",
                        TokensUsed = 80,
                        DurationMs = 60000,
                        Success = true
                    }
                ])
            },
            new WorkflowRunEntity
            {
                WorkflowId = workflow.Id,
                Status = "failed",
                StartedAt = new DateTime(2026, 4, 23, 14, 20, 0, DateTimeKind.Utc),
                CompletedAt = new DateTime(2026, 4, 23, 14, 20, 30, DateTimeKind.Utc),
                StepsCompleted = 1,
                TotalSteps = 2,
                TotalTokensUsed = 95,
                FinalOutput = "partial output",
                ErrorMessage = "Draft step timed out",
                StepOutputsJson = SerializeSteps(
                [
                    new WorkflowStepResult
                    {
                        StepName = "Analyze",
                        StepOrder = 1,
                        Output = "partial output",
                        TokensUsed = 95,
                        DurationMs = 30000,
                        Success = true
                    }
                ])
            });
        await db.SaveChangesAsync();

        var sut = new WorkflowService(db, Log.ForContext<WorkflowServiceTests>());

        var runs = await sut.GetRecentRunsAsync(workflow.Id, 2);

        runs.Should().HaveCount(2);
        runs[0].Status.Should().Be("failed");
        runs[0].FinalOutput.Should().Be("partial output");
        runs[0].DurationMs.Should().Be(30000);
        runs[0].StepResults.Should().ContainSingle();
        runs[0].StepResults[0].StepName.Should().Be("Analyze");
        runs[1].Status.Should().Be("completed");
    }

    [Fact]
    public async Task GetRecentRunsAsync_tolerates_invalid_step_output_json()
    {
        using var db = _dbFactory.CreateContext();

        var workflow = new WorkflowEntity
        {
            Name = "Analysis",
            Category = "Analysis",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            IsBuiltIn = false,
            IsEnabled = true
        };

        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();

        db.WorkflowRuns.Add(new WorkflowRunEntity
        {
            WorkflowId = workflow.Id,
            Status = "completed",
            StartedAt = new DateTime(2026, 4, 23, 14, 30, 0, DateTimeKind.Utc),
            CompletedAt = new DateTime(2026, 4, 23, 14, 31, 0, DateTimeKind.Utc),
            StepsCompleted = 1,
            TotalSteps = 1,
            StepOutputsJson = "{not-json}"
        });
        await db.SaveChangesAsync();

        var sut = new WorkflowService(db, Log.ForContext<WorkflowServiceTests>());

        var runs = await sut.GetRecentRunsAsync(workflow.Id);

        runs.Should().ContainSingle();
        runs[0].StepResults.Should().BeEmpty();
    }

    // -- SaveWorkflowAsync --

    [Fact]
    public async Task SaveWorkflowAsync_creates_a_workflow_with_its_steps_in_list_order()
    {
        using var db = _dbFactory.CreateContext();

        var created = await Sut(db).SaveWorkflowAsync(
            null, "  My Flow  ", "  does things  ", "  Research  ", [NewStep("Analyze"), NewStep("Draft")]);

        using var verify = _dbFactory.CreateContext();
        var stored = await verify.Workflows.Include(w => w.Steps).SingleAsync();
        stored.Id.Should().Be(created.Id);
        stored.Name.Should().Be("My Flow");
        stored.Description.Should().Be("does things");
        stored.Category.Should().Be("Research");
        stored.IsBuiltIn.Should().BeFalse();
        stored.IsEnabled.Should().BeTrue();
        stored.RunCount.Should().Be(0);
        stored.Steps.OrderBy(s => s.StepOrder).Select(s => (s.StepOrder, s.Name))
            .Should().Equal((1, "Analyze"), (2, "Draft"));
    }

    [Fact]
    public async Task SaveWorkflowAsync_replaces_the_steps_of_an_existing_workflow()
    {
        using var db = _dbFactory.CreateContext();
        var sut = Sut(db);
        var workflow = await sut.SaveWorkflowAsync(
            null, "Flow", null, "Custom", [NewStep("One"), NewStep("Two"), NewStep("Three")]);

        await sut.SaveWorkflowAsync(workflow.Id, "Renamed", "new", "Writing", [NewStep("Three"), NewStep("Four")]);

        using var verify = _dbFactory.CreateContext();
        var stored = await verify.Workflows.Include(w => w.Steps).SingleAsync();
        stored.Name.Should().Be("Renamed");
        stored.Description.Should().Be("new");
        stored.Category.Should().Be("Writing");
        stored.Steps.OrderBy(s => s.StepOrder).Select(s => s.Name).Should().Equal("Three", "Four");
        (await verify.WorkflowSteps.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SaveWorkflowAsync_that_fails_leaves_the_workflow_and_its_steps_as_they_were()
    {
        using var db = _dbFactory.CreateContext();
        var sut = Sut(db);
        var workflow = await sut.SaveWorkflowAsync(null, "Flow", null, "Custom", [NewStep("One"), NewStep("Two")]);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse_step BEFORE INSERT ON workflow_steps WHEN NEW.Name = 'Refused' " +
            "BEGIN SELECT RAISE(ABORT, 'refused'); END");

        var act = () => sut.SaveWorkflowAsync(
            workflow.Id, "Renamed", null, "Custom", [NewStep("Accepted"), NewStep("Refused")]);
        await act.Should().ThrowAsync<DbUpdateException>();

        // An unrelated save on the same context must not write the rejected edit after all.
        db.Workflows.Add(NewWorkflow("Another", "Custom"));
        await db.SaveChangesAsync();

        (await sut.GetWorkflowAsync(workflow.Id))!.Steps.Select(s => s.Name).Should().BeEquivalentTo("One", "Two");
        using var verify = _dbFactory.CreateContext();
        var stored = await verify.Workflows.Include(w => w.Steps).SingleAsync(w => w.Id == workflow.Id);
        stored.Name.Should().Be("Flow");
        stored.Steps.Select(s => s.Name).Should().BeEquivalentTo("One", "Two");
    }

    [Theory]
    [InlineData("", "Research")]
    [InlineData("   ", "Research")]
    [InlineData("Name", "")]
    [InlineData("Name", "   ")]
    public async Task SaveWorkflowAsync_rejects_a_blank_name_or_category(string name, string category)
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).SaveWorkflowAsync(null, name, null, category, [NewStep("One")]);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task SaveWorkflowAsync_throws_when_the_workflow_is_gone()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).SaveWorkflowAsync(99999, "Flow", null, "Custom", [NewStep("One")]);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // -- GetWorkflowAsync / GetAllWorkflowsAsync --

    [Fact]
    public async Task GetWorkflowAsync_returns_workflow_with_steps_ordered()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Flow", "Custom");
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 2, Name = "Third", StepType = "AiPrompt", PromptTemplate = "x" });
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 0, Name = "First", StepType = "AiPrompt", PromptTemplate = "x" });
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 1, Name = "Second", StepType = "AiPrompt", PromptTemplate = "x" });
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();

        var loaded = await Sut(db).GetWorkflowAsync(workflow.Id);

        loaded.Should().NotBeNull();
        loaded!.Steps.OrderBy(s => s.StepOrder).Select(s => s.Name)
            .Should().ContainInOrder("First", "Second", "Third");
    }

    [Fact]
    public async Task GetWorkflowAsync_returns_null_when_missing()
    {
        using var db = _dbFactory.CreateContext();
        (await Sut(db).GetWorkflowAsync(99999)).Should().BeNull();
    }

    [Fact]
    public async Task GetAllWorkflowsAsync_orders_by_category_then_name()
    {
        using var db = _dbFactory.CreateContext();
        db.Workflows.AddRange(
            NewWorkflow("Bravo", "Analysis"),
            NewWorkflow("Alpha", "Analysis"),
            NewWorkflow("Gamma", "Research"));
        await db.SaveChangesAsync();

        var all = await Sut(db).GetAllWorkflowsAsync();

        all.Select(w => w.Name).Should().ContainInOrder("Alpha", "Bravo", "Gamma");
    }

    [Fact]
    public async Task GetAllWorkflowsAsync_can_exclude_built_in()
    {
        using var db = _dbFactory.CreateContext();
        db.Workflows.AddRange(
            NewWorkflow("Built", "Analysis", isBuiltIn: true),
            NewWorkflow("Custom", "Analysis", isBuiltIn: false));
        await db.SaveChangesAsync();

        var all = await Sut(db).GetAllWorkflowsAsync(includeBuiltIn: false);

        all.Should().ContainSingle().Which.Name.Should().Be("Custom");
    }

    // -- GetRecentRunsAsync: argument guards, clamping, null step JSON --

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetRecentRunsAsync_rejects_non_positive_workflow_id(long workflowId)
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).GetRecentRunsAsync(workflowId);
        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task GetRecentRunsAsync_clamps_count_to_bounds()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Flow", "Custom");
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();
        for (var i = 0; i < 30; i++)
        {
            db.WorkflowRuns.Add(new WorkflowRunEntity
            {
                WorkflowId = workflow.Id,
                Status = "completed",
                StartedAt = new DateTime(2026, 4, 23, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i),
            });
        }
        await db.SaveChangesAsync();
        var sut = Sut(db);

        (await sut.GetRecentRunsAsync(workflow.Id, maxCount: 1000)).Should().HaveCount(25); // upper clamp
        (await sut.GetRecentRunsAsync(workflow.Id, maxCount: 0)).Should().HaveCount(1);      // lower clamp
    }

    [Fact]
    public async Task GetRecentRunsAsync_handles_null_step_output_json()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Flow", "Custom");
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();
        db.WorkflowRuns.Add(new WorkflowRunEntity
        {
            WorkflowId = workflow.Id,
            Status = "running",
            StartedAt = new DateTime(2026, 4, 23, 0, 0, 0, DateTimeKind.Utc),
            CompletedAt = null,
            StepOutputsJson = null,
        });
        await db.SaveChangesAsync();

        var runs = await Sut(db).GetRecentRunsAsync(workflow.Id);

        runs.Should().ContainSingle();
        runs[0].StepResults.Should().BeEmpty();
        runs[0].DurationMs.Should().BeNull(); // no CompletedAt
    }

    // -- UpdateWorkflowAsync --

    [Fact]
    public async Task UpdateWorkflowAsync_rejects_null()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).UpdateWorkflowAsync(null!);
        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task UpdateWorkflowAsync_throws_when_missing()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).UpdateWorkflowAsync(NewWorkflow("Ghost", "Custom", id: 99999));
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task UpdateWorkflowAsync_applies_changes()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Old", "Custom");
        workflow.UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();

        await Sut(db).UpdateWorkflowAsync(new WorkflowEntity
        {
            Id = workflow.Id,
            Name = "New Name",
            Description = "New Desc",
            Category = "Writing",
            Icon = "\uE700",
            IsEnabled = false,
        });

        var reloaded = await _dbFactory.CreateContext().Workflows.FirstAsync(w => w.Id == workflow.Id);
        reloaded.Name.Should().Be("New Name");
        reloaded.Category.Should().Be("Writing");
        reloaded.IsEnabled.Should().BeFalse();
        reloaded.UpdatedAt.Should().BeAfter(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    // -- DeleteWorkflowAsync --

    [Fact]
    public async Task DeleteWorkflowAsync_missing_is_no_op()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).DeleteWorkflowAsync(99999);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task DeleteWorkflowAsync_rejects_built_in()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Seeded", "Analysis", isBuiltIn: true);
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();

        var act = () => Sut(db).DeleteWorkflowAsync(workflow.Id);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task DeleteWorkflowAsync_cascades_steps_and_runs()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Doomed", "Custom");
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 0, Name = "S", StepType = "AiPrompt", PromptTemplate = "x" });
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();
        db.WorkflowRuns.Add(new WorkflowRunEntity
        {
            WorkflowId = workflow.Id,
            Status = "completed",
            StartedAt = new DateTime(2026, 4, 23, 0, 0, 0, DateTimeKind.Utc),
        });
        await db.SaveChangesAsync();

        await Sut(db).DeleteWorkflowAsync(workflow.Id);

        await using var verify = _dbFactory.CreateContext();
        (await verify.Workflows.CountAsync()).Should().Be(0);
        (await verify.WorkflowSteps.CountAsync()).Should().Be(0);
        (await verify.WorkflowRuns.CountAsync()).Should().Be(0);
    }

    // -- Export / Import --

    [Fact]
    public async Task ExportWorkflowAsJsonAsync_throws_when_missing()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).ExportWorkflowAsJsonAsync(99999);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Export_then_import_round_trips_workflow_and_steps()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Roundtrip", "Research");
        workflow.Description = "desc";
        workflow.Icon = "\uE82D";
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 0, Name = "Analyze", StepType = "AiPrompt", PromptTemplate = "{{input}}" });
        workflow.Steps.Add(new WorkflowStepEntity { StepOrder = 1, Name = "Draft", StepType = "AiPrompt", PromptTemplate = "{{previous_output}}", TemperatureOverride = 0.7 });
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();
        var sut = Sut(db);

        var json = await sut.ExportWorkflowAsJsonAsync(workflow.Id);
        json.Should().Contain("Analyze").And.Contain("Draft");

        var imported = await sut.ImportWorkflowFromJsonAsync(json);

        imported.Id.Should().NotBe(workflow.Id);
        imported.IsBuiltIn.Should().BeFalse();
        imported.Name.Should().Be("Roundtrip");
        imported.Category.Should().Be("Research");
        imported.Steps.Should().HaveCount(2);
        imported.Steps.OrderBy(s => s.StepOrder).Last().TemperatureOverride.Should().Be(0.7);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ImportWorkflowFromJsonAsync_rejects_blank_json(string json)
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).ImportWorkflowFromJsonAsync(json);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task ImportWorkflowFromJsonAsync_wraps_invalid_json()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).ImportWorkflowFromJsonAsync("{ not valid json");
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ImportWorkflowFromJsonAsync_throws_on_null_payload()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).ImportWorkflowFromJsonAsync("null");
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ImportWorkflowFromJsonAsync_requires_a_name()
    {
        using var db = _dbFactory.CreateContext();
        var act = () => Sut(db).ImportWorkflowFromJsonAsync("""{"name":"","steps":[]}""");
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ImportWorkflowFromJsonAsync_applies_defaults_for_missing_fields()
    {
        using var db = _dbFactory.CreateContext();

        var imported = await Sut(db).ImportWorkflowFromJsonAsync(
            """{"name":"Imported Flow","steps":[{"stepOrder":0},{"stepOrder":1,"name":"Named Step"}]}""");

        imported.Category.Should().Be("Custom"); // default when category omitted
        imported.Steps.Should().HaveCount(2);
        var ordered = imported.Steps.OrderBy(s => s.StepOrder).ToArray();
        ordered[0].Name.Should().Be("Step 1");       // default name
        ordered[0].StepType.Should().Be("AiPrompt");  // default type
        ordered[0].PromptTemplate.Should().BeEmpty(); // default template
        ordered[1].Name.Should().Be("Named Step");
    }

    // -- SeedBuiltInWorkflowsAsync --

    [Fact]
    public async Task SeedBuiltInWorkflowsAsync_seeds_four_templates_when_empty()
    {
        using var db = _dbFactory.CreateContext();

        await Sut(db).SeedBuiltInWorkflowsAsync();

        await using var verify = _dbFactory.CreateContext();
        (await verify.Workflows.CountAsync(w => w.IsBuiltIn)).Should().Be(4);
        (await verify.WorkflowSteps.CountAsync()).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task SeedBuiltInWorkflowsAsync_is_idempotent()
    {
        using var db = _dbFactory.CreateContext();
        db.Workflows.Add(NewWorkflow("Existing", "Analysis", isBuiltIn: true));
        await db.SaveChangesAsync();

        await Sut(db).SeedBuiltInWorkflowsAsync();

        (await _dbFactory.CreateContext().Workflows.CountAsync(w => w.IsBuiltIn)).Should().Be(1);
    }

    [Fact]
    public async Task SeedBuiltInWorkflowsAsync_email_step_names_the_tweet_thread_it_actually_receives()
    {
        using var db = _dbFactory.CreateContext();

        await Sut(db).SeedBuiltInWorkflowsAsync();

        await using var verify = _dbFactory.CreateContext();
        var steps = await verify.WorkflowSteps
            .Where(step => step.Workflow.Name == "Content Repurpose")
            .OrderBy(step => step.StepOrder)
            .ToListAsync();

        steps[1].Name.Should().Be("Tweet Thread");
        steps[2].Name.Should().Be("Professional Email");
        steps[2].PromptTemplate.Should().Contain("Tweet thread:\n{{previous_output}}");
        steps[2].PromptTemplate.Should().NotContain("Core message");
    }

    [Fact]
    public async Task SeedBuiltInWorkflowsAsync_repairs_the_shipped_email_prompt_but_keeps_user_edits()
    {
        using var db = _dbFactory.CreateContext();
        var shipped = NewWorkflow("Content Repurpose", "Writing", isBuiltIn: true);
        shipped.Steps.Add(new WorkflowStepEntity
        {
            StepOrder = 2,
            Name = "Professional Email",
            StepType = "AiPrompt",
            PromptTemplate = WorkflowTemplate.LegacyContentRepurposeEmailTemplate,
        });
        var edited = NewWorkflow("Content Repurpose", "Writing", isBuiltIn: true);
        edited.Steps.Add(new WorkflowStepEntity
        {
            StepOrder = 2,
            Name = "Professional Email",
            StepType = "AiPrompt",
            PromptTemplate = "My own email prompt\n{{previous_output}}",
        });
        db.Workflows.AddRange(shipped, edited);
        await db.SaveChangesAsync();

        await Sut(db).SeedBuiltInWorkflowsAsync();

        await using var verify = _dbFactory.CreateContext();
        (await verify.WorkflowSteps.SingleAsync(step => step.WorkflowId == shipped.Id))
            .PromptTemplate.Should().Be(WorkflowTemplate.ContentRepurposeEmailTemplate);
        (await verify.WorkflowSteps.SingleAsync(step => step.WorkflowId == edited.Id))
            .PromptTemplate.Should().Be("My own email prompt\n{{previous_output}}");
    }

    [Fact]
    public async Task ReconcileInterruptedRunsAsync_marks_runs_left_running_as_interrupted()
    {
        using var db = _dbFactory.CreateContext();
        var workflow = NewWorkflow("Wf", "Custom");
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync();

        var started = new DateTime(2026, 4, 23, 14, 0, 0, DateTimeKind.Utc);
        db.WorkflowRuns.AddRange(
            new WorkflowRunEntity { WorkflowId = workflow.Id, Status = "running", StartedAt = started, TotalSteps = 3 },
            new WorkflowRunEntity { WorkflowId = workflow.Id, Status = "completed", StartedAt = started, CompletedAt = started.AddMinutes(1) },
            new WorkflowRunEntity { WorkflowId = workflow.Id, Status = "cancelled", StartedAt = started, CompletedAt = started.AddMinutes(1) });
        await db.SaveChangesAsync();

        var reconciled = await Sut(db).ReconcileInterruptedRunsAsync();

        reconciled.Should().Be(1);
        await using var verify = _dbFactory.CreateContext();
        var runs = await verify.WorkflowRuns.OrderBy(run => run.Id).ToListAsync();
        runs[0].Status.Should().Be("failed");
        runs[0].ErrorMessage.Should().StartWith("Interrupted");
        runs[0].CompletedAt.Should().NotBeNull();
        runs[1].Status.Should().Be("completed");
        runs[2].Status.Should().Be("cancelled");
        (await verify.WorkflowRuns.CountAsync(run => run.Status == "running")).Should().Be(0);
    }

    private WorkflowService Sut(AgentXDbContext db) => new(db, Log.ForContext<WorkflowServiceTests>());

    private static WorkflowStepEntity NewStep(string name) =>
        new() { Name = name, StepType = "AiPrompt", PromptTemplate = "{{input}}" };

    private static WorkflowEntity NewWorkflow(string name, string category, bool isBuiltIn = false, long id = 0) => new()
    {
        Id = id,
        Name = name,
        Category = category,
        IsBuiltIn = isBuiltIn,
        IsEnabled = true,
        CreatedAt = new DateTime(2026, 4, 23, 14, 0, 0, DateTimeKind.Utc),
        UpdatedAt = new DateTime(2026, 4, 23, 14, 0, 0, DateTimeKind.Utc),
    };

    private static string SerializeSteps(IReadOnlyList<WorkflowStepResult> steps)
    {
        return JsonSerializer.Serialize(steps, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
    }
}
