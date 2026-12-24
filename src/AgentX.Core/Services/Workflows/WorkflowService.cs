using System.Text.Json;
using System.Text.Json.Serialization;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Workflows.Models;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace AgentX.Core.Services.Workflows;

/// <summary>
/// EF Core-backed implementation of <see cref="IWorkflowService"/>.
/// Manages all workflow and step persistence, JSON import/export,
/// and built-in workflow seeding.
/// </summary>
public class WorkflowService : IWorkflowService
{
    private readonly AgentXDbContext _db;
    private readonly ILogger _log;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions _stepResultJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public WorkflowService(AgentXDbContext db, ILogger logger)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _log = logger?.ForContext<WorkflowService>()
               ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<WorkflowEntity> SaveWorkflowAsync(
        long? workflowId,
        string name,
        string? description,
        string category,
        IReadOnlyList<WorkflowStepEntity> steps,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentNullException.ThrowIfNull(steps);

        // Held from the read to the save, so no other save on the shared context can write the
        // workflow while its old steps are gone and the new ones are not there yet.
        using var gate = _db.EnterDatabaseGate();

        var now = DateTime.UtcNow;
        WorkflowEntity workflow;
        if (workflowId is { } id)
        {
            workflow = await _db.Workflows
                .Include(w => w.Steps)
                .FirstOrDefaultAsync(w => w.Id == id, ct)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Workflow {id} not found.");
        }
        else
        {
            workflow = new WorkflowEntity { IsBuiltIn = false, IsEnabled = true, CreatedAt = now };
            _db.Workflows.Add(workflow);
        }

        workflow.Name = name.Trim();
        workflow.Description = description?.Trim();
        workflow.Category = category.Trim();
        workflow.UpdatedAt = now;

        var previousSteps = workflow.Steps.ToList();
        workflow.Steps.Clear();
        for (var i = 0; i < steps.Count; i++)
        {
            steps[i].StepOrder = i + 1;
            workflow.Steps.Add(steps[i]);
        }

        try
        {
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The context has undone its pending changes, but not the step list: left as it is, the
            // next save on the shared context would write the rejected steps after all.
            workflow.Steps.Clear();
            foreach (var step in previousSteps)
            {
                workflow.Steps.Add(step);
            }

            _log.Error(ex, "Failed to save workflow {WorkflowId} '{Name}'", workflowId, name);
            throw;
        }

        _log.Information(
            "Saved workflow {WorkflowId} '{Name}' with {StepCount} steps",
            workflow.Id, workflow.Name, steps.Count);

        return workflow;
    }

    /// <inheritdoc />
    public async Task<WorkflowEntity?> GetWorkflowAsync(long workflowId)
    {
        try
        {
            var workflow = await _db.Workflows
                .Include(w => w.Steps.OrderBy(s => s.StepOrder))
                .FirstOrDefaultAsync(w => w.Id == workflowId);

            if (workflow is null)
            {
                _log.Warning("Workflow {WorkflowId} not found", workflowId);
            }

            return workflow;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to get workflow {WorkflowId}", workflowId);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkflowEntity>> GetAllWorkflowsAsync(bool includeBuiltIn = true)
    {
        try
        {
            var query = _db.Workflows
                .Include(w => w.Steps.OrderBy(s => s.StepOrder))
                .AsQueryable();

            if (!includeBuiltIn)
            {
                query = query.Where(w => !w.IsBuiltIn);
            }

            var workflows = await query
                .OrderBy(w => w.Category)
                .ThenBy(w => w.Name)
                .ToListAsync();

            _log.Debug(
                "Retrieved {Count} workflows (includeBuiltIn={IncludeBuiltIn})",
                workflows.Count, includeBuiltIn);

            return workflows;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to get all workflows");
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkflowRunHistoryItem>> GetRecentRunsAsync(
        long workflowId,
        int maxCount = 8,
        CancellationToken ct = default)
    {
        if (workflowId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(workflowId));
        }

        var boundedCount = Math.Clamp(maxCount, 1, 25);

        try
        {
            var runs = await _db.WorkflowRuns
                .AsNoTracking()
                .Where(run => run.WorkflowId == workflowId)
                .OrderByDescending(run => run.StartedAt)
                .Take(boundedCount)
                .ToListAsync(ct);

            return runs
                .Select(run => new WorkflowRunHistoryItem
                {
                    RunId = run.Id,
                    WorkflowId = run.WorkflowId,
                    Status = run.Status,
                    InitialInput = run.InitialInput ?? string.Empty,
                    FinalOutput = run.FinalOutput ?? string.Empty,
                    ErrorMessage = run.ErrorMessage,
                    StartedAt = run.StartedAt,
                    CompletedAt = run.CompletedAt,
                    StepsCompleted = run.StepsCompleted,
                    TotalSteps = run.TotalSteps,
                    TotalTokensUsed = run.TotalTokensUsed,
                    DurationMs = run.CompletedAt.HasValue
                        ? Math.Max(0, (run.CompletedAt.Value - run.StartedAt).TotalMilliseconds)
                        : null,
                    StepResults = DeserializeStepResults(run.StepOutputsJson)
                })
                .ToArray();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to get recent runs for workflow {WorkflowId}", workflowId);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task UpdateWorkflowAsync(WorkflowEntity workflow)
    {
        try
        {
            if (workflow is null)
            {
                throw new ArgumentNullException(nameof(workflow));
            }

            var existing = await _db.Workflows.FindAsync(workflow.Id);
            if (existing is null)
            {
                _log.Warning(
                    "Cannot update: workflow {WorkflowId} not found",
                    workflow.Id);
                throw new InvalidOperationException(
                    $"Workflow {workflow.Id} not found.");
            }

            existing.Name = workflow.Name;
            existing.Description = workflow.Description;
            existing.Category = workflow.Category;
            existing.Icon = workflow.Icon;
            existing.IsEnabled = workflow.IsEnabled;
            existing.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();

            _log.Information(
                "Updated workflow {WorkflowId} '{Name}'",
                existing.Id, existing.Name);
        }
        catch (ArgumentNullException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to update workflow {WorkflowId}", workflow?.Id);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task DeleteWorkflowAsync(long workflowId)
    {
        try
        {
            var workflow = await _db.Workflows.FindAsync(workflowId);
            if (workflow is null)
            {
                _log.Warning(
                    "Cannot delete: workflow {WorkflowId} not found",
                    workflowId);
                return;
            }

            if (workflow.IsBuiltIn)
            {
                _log.Warning(
                    "Cannot delete built-in workflow {WorkflowId} '{Name}'",
                    workflowId, workflow.Name);
                throw new InvalidOperationException(
                    $"Built-in workflow '{workflow.Name}' cannot be deleted.");
            }

            _db.Workflows.Remove(workflow);
            await _db.SaveChangesAsync();

            _log.Information(
                "Deleted workflow {WorkflowId} '{Name}' (cascade deletes steps and runs)",
                workflowId, workflow.Name);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to delete workflow {WorkflowId}", workflowId);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<string> ExportWorkflowAsJsonAsync(long workflowId)
    {
        try
        {
            var workflow = await _db.Workflows
                .Include(w => w.Steps.OrderBy(s => s.StepOrder))
                .FirstOrDefaultAsync(w => w.Id == workflowId);

            if (workflow is null)
            {
                _log.Warning(
                    "Cannot export: workflow {WorkflowId} not found",
                    workflowId);
                throw new InvalidOperationException(
                    $"Workflow {workflowId} not found.");
            }

            // Create a portable DTO that excludes navigation properties and internal IDs
            var exportData = new WorkflowExportDto
            {
                Name = workflow.Name,
                Description = workflow.Description,
                Icon = workflow.Icon,
                Category = workflow.Category,
                Steps = workflow.Steps
                    .OrderBy(s => s.StepOrder)
                    .Select(s => new WorkflowStepExportDto
                    {
                        StepOrder = s.StepOrder,
                        Name = s.Name,
                        StepType = s.StepType,
                        PromptTemplate = s.PromptTemplate,
                        ModelOverride = s.ModelOverride,
                        TemperatureOverride = s.TemperatureOverride,
                        MaxTokensOverride = s.MaxTokensOverride,
                        ConfigJson = s.ConfigJson,
                    })
                    .ToList(),
                ExportedAt = DateTime.UtcNow,
                Version = "1.0",
            };

            var json = JsonSerializer.Serialize(exportData, _jsonOptions);

            _log.Information(
                "Exported workflow {WorkflowId} '{Name}' ({StepCount} steps)",
                workflowId, workflow.Name, workflow.Steps.Count);

            return json;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to export workflow {WorkflowId}", workflowId);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<WorkflowEntity> ImportWorkflowFromJsonAsync(string json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException(
                    "JSON string must not be null or empty.",
                    nameof(json));
            }

            var importData = JsonSerializer.Deserialize<WorkflowExportDto>(json, _jsonOptions);

            if (importData is null)
            {
                throw new InvalidOperationException(
                    "Failed to deserialize workflow JSON: result was null.");
            }

            if (string.IsNullOrWhiteSpace(importData.Name))
            {
                throw new InvalidOperationException(
                    "Imported workflow must have a name.");
            }

            var now = DateTime.UtcNow;

            var workflow = new WorkflowEntity
            {
                Name = importData.Name,
                Description = importData.Description,
                Icon = importData.Icon,
                Category = importData.Category ?? "Custom",
                IsBuiltIn = false,
                IsEnabled = true,
                CreatedAt = now,
                UpdatedAt = now,
                RunCount = 0,
            };

            if (importData.Steps is not null)
            {
                foreach (var stepDto in importData.Steps.OrderBy(s => s.StepOrder))
                {
                    workflow.Steps.Add(new WorkflowStepEntity
                    {
                        StepOrder = stepDto.StepOrder,
                        Name = stepDto.Name ?? $"Step {stepDto.StepOrder + 1}",
                        StepType = stepDto.StepType ?? "AiPrompt",
                        PromptTemplate = stepDto.PromptTemplate ?? string.Empty,
                        ModelOverride = stepDto.ModelOverride,
                        TemperatureOverride = stepDto.TemperatureOverride,
                        MaxTokensOverride = stepDto.MaxTokensOverride,
                        ConfigJson = stepDto.ConfigJson,
                    });
                }
            }

            _db.Workflows.Add(workflow);
            await _db.SaveChangesAsync();

            _log.Information(
                "Imported workflow {WorkflowId} '{Name}' with {StepCount} steps",
                workflow.Id, workflow.Name, workflow.Steps.Count);

            return workflow;
        }
        catch (JsonException ex)
        {
            _log.Error(ex, "Failed to parse workflow JSON during import");
            throw new InvalidOperationException(
                "The provided JSON is not a valid workflow export.", ex);
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to import workflow from JSON");
            throw;
        }
    }

    private IReadOnlyList<WorkflowStepResult> DeserializeStepResults(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<WorkflowStepResult>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<WorkflowStepResult>>(json, _stepResultJsonOptions)
                ?? new List<WorkflowStepResult>();
        }
        catch (JsonException ex)
        {
            _log.Warning(ex, "Failed to deserialize workflow step outputs");
            return Array.Empty<WorkflowStepResult>();
        }
    }

    /// <summary>Error recorded on a run that a previous process left in the "running" state.</summary>
    internal const string InterruptedRunMessage =
        "Interrupted: Agent-X closed before this run finished.";

    /// <inheritdoc />
    public async Task<int> ReconcileInterruptedRunsAsync(CancellationToken ct = default)
    {
        try
        {
            var stale = await _db.WorkflowRuns
                .Where(run => run.Status == "running" || run.Status == "pending")
                .ToListAsync(ct);

            if (stale.Count == 0)
            {
                return 0;
            }

            var now = DateTime.UtcNow;
            foreach (var run in stale)
            {
                run.Status = "failed";
                run.ErrorMessage = InterruptedRunMessage;
                run.CompletedAt ??= now;
            }

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch
            {
                RevertUnsavedEdits(stale);
                throw;
            }

            _log.Warning(
                "Marked {Count} workflow run(s) left running by a previous session as interrupted",
                stale.Count);

            return stale.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error(ex, "Failed to reconcile interrupted workflow runs");
            throw;
        }
    }

    /// <inheritdoc />
    public async Task SeedBuiltInWorkflowsAsync()
    {
        try
        {
            var existingBuiltInCount = await _db.Workflows
                .CountAsync(w => w.IsBuiltIn);

            if (existingBuiltInCount > 0)
            {
                _log.Debug(
                    "Skipping seed: {Count} built-in workflows already exist",
                    existingBuiltInCount);
                await RepairBuiltInTemplatesAsync();
                return;
            }

            var templates = new List<WorkflowEntity>
            {
                WorkflowTemplate.SummarizeAndAct(),
                WorkflowTemplate.ResearchBrief(),
                WorkflowTemplate.DocumentReview(),
                WorkflowTemplate.ContentRepurpose(),
            };

            _db.Workflows.AddRange(templates);
            await _db.SaveChangesAsync();

            _log.Information(
                "Seeded {Count} built-in workflows with a total of {StepCount} steps",
                templates.Count,
                templates.Sum(t => t.Steps.Count));
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to seed built-in workflows");
            throw;
        }
    }

    /// <summary>
    /// Fixes defects in built-in templates seeded by earlier versions. A step is only
    /// rewritten while it still holds the exact text that shipped, so a user's own edit is
    /// never overwritten.
    /// </summary>
    private async Task RepairBuiltInTemplatesAsync()
    {
        var staleEmailSteps = await _db.WorkflowSteps
            .Where(step => step.Workflow.IsBuiltIn
                           && step.Workflow.Name == "Content Repurpose"
                           && step.PromptTemplate == WorkflowTemplate.LegacyContentRepurposeEmailTemplate)
            .ToListAsync();

        if (staleEmailSteps.Count == 0)
        {
            return;
        }

        foreach (var step in staleEmailSteps)
        {
            step.PromptTemplate = WorkflowTemplate.ContentRepurposeEmailTemplate;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch
        {
            RevertUnsavedEdits(staleEmailSteps);
            throw;
        }

        _log.Information(
            "Repaired the email step of the built-in Content Repurpose workflow ({Count} step(s))",
            staleEmailSteps.Count);
    }

    /// <summary>
    /// Restores the loaded values of entities whose save failed, so an unrelated later save on
    /// the shared context does not persist (or trip over) these half-applied edits.
    /// </summary>
    private void RevertUnsavedEdits(IEnumerable<object> entities)
    {
        foreach (var entity in entities)
        {
            var entry = _db.Entry(entity);
            if (entry.State == EntityState.Modified)
            {
                entry.CurrentValues.SetValues(entry.OriginalValues);
                entry.State = EntityState.Unchanged;
            }
        }
    }

    // -- Internal DTOs for JSON import/export (keep internal IDs out of JSON) --

    private sealed class WorkflowExportDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? Icon { get; set; }
        public string? Category { get; set; }
        public List<WorkflowStepExportDto>? Steps { get; set; }
        public DateTime ExportedAt { get; set; }
        public string Version { get; set; } = "1.0";
    }

    private sealed class WorkflowStepExportDto
    {
        public int StepOrder { get; set; }
        public string? Name { get; set; }
        public string? StepType { get; set; }
        public string? PromptTemplate { get; set; }
        public string? ModelOverride { get; set; }
        public double? TemperatureOverride { get; set; }
        public int? MaxTokensOverride { get; set; }
        public string? ConfigJson { get; set; }
    }
}
