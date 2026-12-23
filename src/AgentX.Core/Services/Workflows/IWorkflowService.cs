using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Workflows.Models;

namespace AgentX.Core.Services.Workflows;

/// <summary>
/// Manages workflow persistence and lifecycle. Provides CRUD operations
/// for workflows and their steps, JSON import/export, and built-in
/// workflow seeding via EF Core.
/// </summary>
public interface IWorkflowService
{
    /// <summary>
    /// Saves a workflow and its steps in one write: either all of it is stored, or the workflow
    /// stays as it was. The given steps replace the stored ones and are numbered from 1 in the
    /// order of the list.
    /// </summary>
    /// <param name="workflowId">The workflow to change, or null to create a new one.</param>
    /// <param name="name">The display name for the workflow.</param>
    /// <param name="description">Optional description of what the workflow does.</param>
    /// <param name="category">The category for grouping (e.g., Custom, Research, Writing, Analysis).</param>
    /// <param name="steps">All steps of the workflow, as new entities, in execution order.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The stored workflow with its steps.</returns>
    /// <exception cref="ArgumentException">The name or the category is empty.</exception>
    /// <exception cref="InvalidOperationException">The workflow to change does not exist.</exception>
    Task<WorkflowEntity> SaveWorkflowAsync(
        long? workflowId,
        string name,
        string? description,
        string category,
        IReadOnlyList<WorkflowStepEntity> steps,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves a workflow by ID, including all of its steps ordered by <see cref="WorkflowStepEntity.StepOrder"/>.
    /// </summary>
    /// <param name="workflowId">The ID of the workflow to retrieve.</param>
    /// <returns>The workflow entity with steps loaded, or null if not found.</returns>
    Task<WorkflowEntity?> GetWorkflowAsync(long workflowId);

    /// <summary>
    /// Returns all workflows, optionally including built-in templates.
    /// Results are ordered by category, then by name.
    /// </summary>
    /// <param name="includeBuiltIn">When true (default), built-in workflows are included in results.</param>
    /// <returns>A read-only list of all matching workflows.</returns>
    Task<IReadOnlyList<WorkflowEntity>> GetAllWorkflowsAsync(bool includeBuiltIn = true);

    /// <summary>
    /// Returns recent persisted runs for a single workflow, newest first.
    /// The results are shaped for read-only inspection in the UI.
    /// </summary>
    /// <param name="workflowId">The workflow whose recent runs should be returned.</param>
    /// <param name="maxCount">Maximum number of runs to return. Defaults to 8.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<WorkflowRunHistoryItem>> GetRecentRunsAsync(
        long workflowId,
        int maxCount = 8,
        CancellationToken ct = default);

    /// <summary>
    /// Updates an existing workflow's metadata (name, description, category, icon, enabled state).
    /// Does not modify the workflow's steps; <see cref="SaveWorkflowAsync"/> does.
    /// </summary>
    /// <param name="workflow">The workflow entity with updated property values.</param>
    Task UpdateWorkflowAsync(WorkflowEntity workflow);

    /// <summary>
    /// Permanently deletes a workflow and all of its steps and run history.
    /// Built-in workflows cannot be deleted.
    /// </summary>
    /// <param name="workflowId">The ID of the workflow to delete.</param>
    Task DeleteWorkflowAsync(long workflowId);

    /// <summary>
    /// Exports a workflow and all its steps as a JSON string suitable for
    /// sharing, backup, or importing into another instance.
    /// </summary>
    /// <param name="workflowId">The ID of the workflow to export.</param>
    /// <returns>A JSON string representing the workflow and its steps.</returns>
    Task<string> ExportWorkflowAsJsonAsync(long workflowId);

    /// <summary>
    /// Imports a workflow from a JSON string previously exported by
    /// <see cref="ExportWorkflowAsJsonAsync"/>. The imported workflow is
    /// created as a new non-built-in workflow with a fresh ID.
    /// </summary>
    /// <param name="json">The JSON string to import.</param>
    /// <returns>The newly created workflow entity.</returns>
    Task<WorkflowEntity> ImportWorkflowFromJsonAsync(string json);

    /// <summary>
    /// Seeds the database with built-in workflow templates if none exist.
    /// This method is idempotent: calling it multiple times has no additional effect
    /// once the built-in workflows have been created. It also repairs known defects in
    /// previously seeded built-in templates that the user has not changed.
    /// </summary>
    Task SeedBuiltInWorkflowsAsync();

    /// <summary>
    /// Marks runs left in the "running" state by a previous process (the app closed or
    /// crashed mid-run) as failed with an "interrupted" message, so they stop showing as
    /// active jobs. Call only when no workflow is executing in this process, for example
    /// at startup; the workflow engine also calls it before its first execution.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The number of runs that were marked as interrupted.</returns>
    Task<int> ReconcileInterruptedRunsAsync(CancellationToken ct = default);
}
