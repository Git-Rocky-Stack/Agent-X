using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using AgentX.App.Services;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Export;
using AgentX.Core.Services.Export.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Workflows;
using AgentX.Core.Services.Workflows.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class WorkflowBuilderViewModel : ObservableObject, IDisposable
{
    /// <summary>The built-in templates that have a guide, by their (stored, English) workflow name.</summary>
    private static readonly IReadOnlyDictionary<string, TemplateGuideId> TemplateGuideIds =
        new Dictionary<string, TemplateGuideId>(StringComparer.OrdinalIgnoreCase)
        {
            ["Summarize & Act"] = TemplateGuideId.SummarizeAndAct,
            ["Research Brief"] = TemplateGuideId.ResearchBrief,
            ["Document Review"] = TemplateGuideId.DocumentReview,
            ["Content Repurpose"] = TemplateGuideId.ContentRepurpose
        };

    private const string TokensField = "Tokens", DurationField = "DurationMs";
    private const string CompletedStatus = "completed", FailedStatus = "failed", CancelledStatus = "cancelled";

    private enum TemplateGuideId
    {
        SummarizeAndAct,
        ResearchBrief,
        DocumentReview,
        ContentRepurpose
    }

    // -- Services ---------------------------------------------
    private readonly IWorkflowService _workflowService;
    private readonly IWorkflowEngine _workflowEngine;
    private readonly IDocumentService _documentService;
    private readonly IExportService? _exportService;
    private readonly IWorkflowLaunchService? _workflowLaunchService;
    private readonly IOperationsDrillInService? _operationsDrillInService;
    private readonly IAppPathService _appPaths;
    private readonly ILocalizationService _localization;

    // -- Page State -------------------------------------------
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private bool _isRunning;

    /// <summary>Why the page opened as it did, when another page sent the reader here.</summary>
    [ObservableProperty] private string _arrivalText = string.Empty;

    // -- How the last actions ended, each shown beside its key ----
    /// <summary>Reading, importing and deleting workflows.</summary>
    [ObservableProperty] private Outcome? _listOutcome;

    /// <summary>The open workflow's own keys, and a save, which leads back to it.</summary>
    [ObservableProperty] private Outcome? _workflowOutcome;

    /// <summary>A save that did not work; the editor stays open.</summary>
    [ObservableProperty] private Outcome? _saveOutcome;
    [ObservableProperty] private Outcome? _runOutcome;

    /// <summary>Saving, copying or exporting the result on screen.</summary>
    [ObservableProperty] private Outcome? _resultOutcome;

    /// <summary>Set when the earlier runs could not be read.</summary>
    [ObservableProperty] private Outcome? _historyOutcome;

    // -- Workflow List ----------------------------------------
    public ObservableCollection<WorkflowListItem> Workflows { get; } = new();
    [ObservableProperty] private WorkflowListItem? _selectedWorkflow;
    public ObservableCollection<WorkflowRunHistoryDisplayItem> RecentRuns { get; } = new();

    // -- Editor State -----------------------------------------
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveWorkflowCommand))]
    private string _editName = string.Empty;

    [ObservableProperty] private string _editDescription = string.Empty;
    [ObservableProperty] private string _editCategory = "Custom";
    public ObservableCollection<WorkflowStepItem> EditSteps { get; } = new();

    /// <summary>What the editor holds, when that is not the workflow the list shows: a template's copy.</summary>
    [ObservableProperty] private string _editorNote = string.Empty;

    // -- Runner State -----------------------------------------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunSelectedWorkflow))]
    private string _runInput = string.Empty;

    [ObservableProperty] private string _runOutput = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunProgressText))]
    private int _runProgress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunProgressText))]
    private int _runTotalSteps;

    [ObservableProperty] private long _runTotalTokens;
    [ObservableProperty] private double _runDurationMs;

    /// <summary>Why the stored run on screen failed, as it was recorded.</summary>
    [ObservableProperty] private string _runErrorMessage = string.Empty;

    /// <summary>Which stored run is on screen; empty for the run just made here.</summary>
    [ObservableProperty] private string _runResultContextText = string.Empty;

    /// <summary>
    /// True while the result surface shows a stored run (opened from Recent Runs or Operations)
    /// rather than an execution started here. Code checks this, not the translated
    /// <see cref="RunResultContextText"/>.
    /// </summary>
    [ObservableProperty] private bool _isShowingStoredRun;

    public ObservableCollection<StepOutputItem> StepOutputs { get; } = new();

    public NavigateHandler? NavigateRequested { get; set; }

    /// <summary>Asks before a workflow is deleted; set by the page.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    // -- Category Options -------------------------------------
    /// <summary>The stored category values the editor offers, in the order of <see cref="CategoryOptions"/>.</summary>
    public List<string> Categories { get; } = new() { "Custom", "Research", "Writing", "Analysis", "Productivity" };

    /// <summary>
    /// Display names for the category dropdown, one per entry of <see cref="Categories"/>. The
    /// dropdown binds <see cref="SelectedCategoryIndex"/>, so the names are shown in the user's
    /// language while <see cref="EditCategory"/> keeps the stored value.
    /// </summary>
    public List<string> CategoryOptions { get; }

    /// <summary>
    /// Index of <see cref="EditCategory"/> in <see cref="Categories"/>, bound two-way by the
    /// dropdown; -1 when the workflow has a category the editor does not offer, which then stays.
    /// </summary>
    public int SelectedCategoryIndex
    {
        get => Categories.IndexOf(EditCategory);
        set
        {
            if (value >= 0 && value < Categories.Count)
            {
                EditCategory = Categories[value];
            }
        }
    }

    public List<string> StepTypes { get; } = [.. WorkflowStepSettings.StepTypes];

    /// <summary>
    /// Display names for the step type dropdown, one per entry of <see cref="StepTypes"/>; each
    /// step binds its <see cref="WorkflowStepItem.SelectedStepTypeIndex"/>.
    /// </summary>
    public List<string> StepTypeOptions { get; }
    public bool HasSelectedWorkflow => SelectedWorkflow is not null;
    public long SelectedWorkflowId => SelectedWorkflow?.Id ?? 0;
    public string SelectedWorkflowName => SelectedWorkflow?.Name ?? string.Empty;

    /// <summary>What the selected workflow does: a template's guide says it best, otherwise its description.</summary>
    public string SelectedWorkflowSummary =>
        SelectedTemplateGuide?.Summary ?? SelectedWorkflow?.Description ?? string.Empty;

    /// <summary>A template is copied before it is changed; the user's own workflows are edited and deleted.</summary>
    public bool IsSelectedWorkflowBuiltIn => SelectedWorkflow is { IsBuiltIn: true };
    public bool IsSelectedWorkflowOwn => SelectedWorkflow is { IsBuiltIn: false };
    public bool CanRunSelectedWorkflow => SelectedWorkflow is not null && !IsRunning && !string.IsNullOrWhiteSpace(RunInput);
    public bool ShowWorkflowStarterEmptyState => !IsEditing && !HasSelectedWorkflow;
    public bool ShowWorkflowRunnerSection => !IsEditing && HasSelectedWorkflow;
    public bool ShowRunResults => ShowWorkflowRunnerSection && (HasRunOutputOrError || HasStepOutputs);

    /// <summary>
    /// False while the editor is open or a workflow runs: the list and every key that opens
    /// something else then wait, so neither the edits nor the run lose their workflow.
    /// </summary>
    public bool CanChangeWorkflowSelection => !IsEditing && !IsRunning;
    public bool HasRecentRuns => RecentRuns.Count > 0;
    public bool ShowRecentRunsEmptyState => HasSelectedWorkflow && !HasRecentRuns && HistoryOutcome is null;
    public bool HasStepOutputs => StepOutputs.Count > 0;
    public bool HasRunOutput => !string.IsNullOrWhiteSpace(RunOutput);
    public bool HasRunOutputOrError => HasRunOutput || !string.IsNullOrWhiteSpace(RunErrorMessage);
    public bool CanSaveCurrentResultToVault => !IsRunning && HasRunOutput;
    public string RunProgressText => _localization.GetString("WfBuilder_RunDetailSteps", RunProgress, RunTotalSteps);
    public bool HasSelectedTemplateGuide => SelectedTemplateGuide is not null;
    public string SelectedTemplateGuideSummary => SelectedTemplateGuide?.Summary ?? string.Empty;
    public string SelectedTemplateGuideBestFor => SelectedTemplateGuide?.BestFor ?? string.Empty;
    public string SelectedTemplateGuideOutcome => SelectedTemplateGuide?.Outcome ?? string.Empty;
    public IReadOnlyList<WorkflowTemplateGuideExampleItem> SelectedTemplateGuideExamples =>
        SelectedTemplateGuide?.Examples ?? Array.Empty<WorkflowTemplateGuideExampleItem>();
    public bool HasSelectedTemplateGuideExamples => SelectedTemplateGuideExamples.Count > 0;

    private CancellationTokenSource? _runCts;

    /// <summary>
    /// The stored status word and start of the run on screen, which its saved and exported files
    /// name. They come from the run and not from the moment of saving, so that saving it twice
    /// gives the same document, and the second one is recognised.
    /// </summary>
    private string _shownRunStatus = CompletedStatus;
    private DateTime _shownRunStartedAt = DateTime.UtcNow;
    private OperationsWorkflowRunDrillInRequest? _pendingOperationsRunRequest;

    /// <summary>
    /// The workflow the editor is editing, captured when editing starts; null while composing a
    /// new workflow. Save writes to this workflow, never to whatever the list selection became.
    /// </summary>
    private long? _editingWorkflowId;

    public WorkflowBuilderViewModel(
        IWorkflowService workflowService,
        IWorkflowEngine workflowEngine,
        IDocumentService documentService,
        ILocalizationService localization,
        IExportService? exportService = null,
        IWorkflowLaunchService? workflowLaunchService = null,
        IOperationsDrillInService? operationsDrillInService = null,
        IAppPathService? appPathService = null)
    {
        _workflowService = workflowService;
        _workflowEngine = workflowEngine;
        _documentService = documentService;
        _exportService = exportService;
        _workflowLaunchService = workflowLaunchService;
        _operationsDrillInService = operationsDrillInService;
        // Falls back to the real %LOCALAPPDATA%/AgentX paths when not supplied; tests inject a
        // disposable temp root so workflow-result artifacts never land in the real profile (AX-QA-011).
        _appPaths = appPathService ?? new AppPathService();
        _localization = localization;
        CategoryOptions = Categories.Select(category => CategoryName(localization, category)).ToList();
        StepTypeOptions = StepTypes.Select(stepType => StepTypeName(localization, stepType)).ToList();

        RecentRuns.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasRecentRuns));
            OnPropertyChanged(nameof(ShowRecentRunsEmptyState));
        };

        StepOutputs.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasStepOutputs));
            OnPropertyChanged(nameof(ShowRunResults));
        };

        EditSteps.CollectionChanged += (_, _) => SaveWorkflowCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSaveCurrentResultToVault))]
    private async Task SaveCurrentResultToVaultAsync()
    {
        ResultOutcome = await SaveWorkflowResultToVaultAsync(BuildCurrentResultArtifact());
        if (ResultOutcome.IsDone)
        {
            LeaveFocusedWorkflowRunOnScreen();
        }
    }

    [RelayCommand]
    private async Task SaveHistoricalRunToVaultAsync(WorkflowRunHistoryDisplayItem? run)
    {
        if (run is not { HasOutput: true })
        {
            return;
        }

        run.Outcome = await SaveWorkflowResultToVaultAsync(BuildHistoricalRunArtifact(run));
        if (run.Outcome.IsDone)
        {
            LeaveFocusedWorkflowRun(run);
        }
    }

    [RelayCommand]
    private void OpenKnowledgeVault()
    {
        NavigateRequested?.Invoke("KnowledgeVault");
    }

    public async Task ExportCurrentResultAsync(ExportOptions options)
    {
        if (!HasRunOutput)
        {
            return;
        }

        ResultOutcome = await ExportWorkflowResultAsync(BuildCurrentResultArtifact(), options);
        if (ResultOutcome.IsDone)
        {
            LeaveFocusedWorkflowRunOnScreen();
        }
    }

    public async Task ExportHistoricalRunAsync(WorkflowRunHistoryDisplayItem run, ExportOptions options)
    {
        if (!run.HasOutput)
        {
            return;
        }

        run.Outcome = await ExportWorkflowResultAsync(BuildHistoricalRunArtifact(run), options);
        if (run.Outcome.IsDone)
        {
            LeaveFocusedWorkflowRun(run);
        }
    }

    public async Task InitializeAsync()
    {
        try
        {
            await _workflowService.SeedBuiltInWorkflowsAsync();
        }
        catch (Exception ex)
        {
            // The user's own workflows can still be read.
            Log.Error(ex, "Failed to add the built-in workflows");
        }

        await LoadWorkflowsAsync();
        ApplyPendingWorkflowLaunchRequest();
        ApplyPendingOperationsWorkflowRunRequest();
    }

    /// <summary>
    /// Brings the list up to date row by row. Emptying it would take the selection along, and
    /// with the selection the result on screen.
    /// </summary>
    private async Task LoadWorkflowsAsync()
    {
        try
        {
            var selectedId = SelectedWorkflow?.Id;
            var workflows = await _workflowService.GetAllWorkflowsAsync();

            for (var i = 0; i < workflows.Count; i++)
            {
                var workflow = workflows[i];
                var row = Workflows.FirstOrDefault(item => item.Id == workflow.Id);
                if (row is null)
                {
                    row = new WorkflowListItem { Id = workflow.Id, IsBuiltIn = workflow.IsBuiltIn };
                    Workflows.Insert(i, row);
                }
                else if (Workflows.IndexOf(row) != i)
                {
                    Workflows.Move(Workflows.IndexOf(row), i);
                }

                row.Name = workflow.Name;
                row.Description = workflow.Description ?? string.Empty;
                row.Category = workflow.Category;
                row.CategoryLabel = CategoryName(_localization, workflow.Category);
                row.StepCount = workflow.Steps.Count;
                row.RunCount = workflow.RunCount;
            }

            while (Workflows.Count > workflows.Count)
            {
                Workflows.RemoveAt(Workflows.Count - 1);
            }

            SelectedWorkflow = Workflows.FirstOrDefault(row => row.Id == selectedId);
            OnPropertyChanged(nameof(SelectedWorkflowName));
            OnPropertyChanged(nameof(SelectedWorkflowSummary));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load workflows");
            ListOutcome = Outcome.Failed(_localization.GetString("WfBuilder_LoadWorkflowsFailed"));
        }
    }

    [RelayCommand(CanExecute = nameof(CanChangeWorkflowSelection))]
    private void CreateWorkflow()
    {
        // The default names are what the new workflow and step are saved as, so they are
        // in the UI language. The category is a stored value and stays as it is.
        EditName = _localization.GetString("WfBuilder_NewWorkflowName");
        EditDescription = string.Empty;
        EditCategory = "Custom";
        EditSteps.Clear();
        EditSteps.Add(new WorkflowStepItem(_localization)
        {
            StepOrder = 1,
            Name = DefaultStepName(1),
            StepType = "AiPrompt",
            PromptTemplate = "{{input}}"
        });

        OpenEditor(editingId: null, note: string.Empty);
    }

    /// <summary>
    /// Opens a workflow in the editor. A built-in one is opened as a copy, which is stored only
    /// by Save, so Cancel leaves nothing behind.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanChangeWorkflowSelection))]
    private async Task EditWorkflowAsync(long workflowId)
    {
        try
        {
            var workflow = await _workflowService.GetWorkflowAsync(workflowId)
                ?? throw new InvalidOperationException($"Workflow {workflowId} not found");

            if (workflow.IsBuiltIn)
            {
                LoadIntoEditor(workflow, CopyName(workflow.Name));
                OpenEditor(editingId: null, _localization.GetString("WfBuilder_CopyOfTemplate", workflow.Name));
            }
            else
            {
                LoadIntoEditor(workflow, workflow.Name);
                OpenEditor(workflow.Id, note: string.Empty);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open workflow {Id} in the editor", workflowId);
            WorkflowOutcome = Outcome.Failed(_localization.GetString("WfBuilder_OpenWorkflowFailed"));
        }
    }

    private void OpenEditor(long? editingId, string note)
    {
        _editingWorkflowId = editingId;
        EditorNote = note;
        SaveOutcome = null;
        WorkflowOutcome = null;
        IsEditing = true;
    }

    public async Task<string?> GetWorkflowExportJsonAsync(long workflowId)
    {
        try
        {
            return await _workflowService.ExportWorkflowAsJsonAsync(workflowId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to export workflow {Id}", workflowId);
            WorkflowOutcome = Outcome.Failed(_localization.GetString("WfBuilder_ExportWorkflowFailed"));
            return null;
        }
    }

    /// <summary>Fills the editor with a workflow's fields and steps, under the given name.</summary>
    private void LoadIntoEditor(WorkflowEntity workflow, string name)
    {
        EditName = name;
        EditDescription = workflow.Description ?? string.Empty;
        EditCategory = workflow.Category;
        EditSteps.Clear();

        foreach (var step in workflow.Steps.OrderBy(s => s.StepOrder))
        {
            EditSteps.Add(new WorkflowStepItem(_localization)
            {
                Id = step.Id,
                // Numbered by place: templates store orders from 0, saved workflows from 1.
                StepOrder = EditSteps.Count + 1,
                Name = step.Name,
                StepType = step.StepType,
                PromptTemplate = step.PromptTemplate,
                ModelOverride = step.ModelOverride,
                TemperatureOverride = step.TemperatureOverride,
                MaxTokensOverride = step.MaxTokensOverride,
                ConfigJson = step.ConfigJson
            });
        }
    }

    /// <summary>A name for a copy that no listed workflow has yet: "X Copy", then "X Copy 2" and so on.</summary>
    private string CopyName(string sourceName)
    {
        var name = _localization.GetString("WfBuilder_CopyName", sourceName);

        for (var number = 2; Workflows.Any(workflow => string.Equals(workflow.Name, name, StringComparison.OrdinalIgnoreCase)); number++)
        {
            name = _localization.GetString("WfBuilder_CopyNameNumbered", sourceName, number);
        }

        return name;
    }

    private bool CanSaveWorkflow => !string.IsNullOrWhiteSpace(EditName) && EditSteps.Count > 0;

    [RelayCommand(CanExecute = nameof(CanSaveWorkflow))]
    private async Task SaveWorkflowAsync()
    {
        // Settings the engine cannot use are reported at their step; saving them would only
        // move the failure to the next run.
        if (EditSteps.FirstOrDefault(step => step.HasConfigError) is { } stepWithBadSettings)
        {
            SaveOutcome = Outcome.Failed(_localization.GetString("WfBuilder_FixStepSettings", stepWithBadSettings.StepOrder));
            return;
        }

        long savedId;
        try
        {
            savedId = await StoreEditedWorkflowAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save workflow");
            SaveOutcome = Outcome.Failed(_localization.GetString("WfBuilder_SaveWorkflowFailed"));
            return;
        }

        _editingWorkflowId = null;
        IsEditing = false;
        await LoadWorkflowsAsync();
        SelectedWorkflow = Workflows.FirstOrDefault(row => row.Id == savedId) ?? SelectedWorkflow;
        WorkflowOutcome = Outcome.Done(_localization.GetString("WfBuilder_WorkflowSaved"));
    }

    /// <summary>Writes what the editor holds to the workflow it was opened for, or to a new one.</summary>
    private async Task<long> StoreEditedWorkflowAsync()
    {
        WorkflowEntity workflow;
        if (_editingWorkflowId is { } editingId)
        {
            workflow = await _workflowService.GetWorkflowAsync(editingId)
                ?? throw new InvalidOperationException($"Workflow {editingId} not found");
            workflow.Name = EditName;
            workflow.Description = EditDescription;
            workflow.Category = EditCategory;
            workflow.UpdatedAt = DateTime.UtcNow;
            workflow.Steps.Clear();
            await _workflowService.UpdateWorkflowAsync(workflow);
        }
        else
        {
            workflow = await _workflowService.CreateWorkflowAsync(EditName, EditDescription, EditCategory);
        }

        for (var i = 0; i < EditSteps.Count; i++)
        {
            var step = EditSteps[i];
            await _workflowService.AddStepAsync(workflow.Id, new WorkflowStepEntity
            {
                WorkflowId = workflow.Id,
                StepOrder = i + 1,
                Name = step.Name,
                StepType = step.StepType,
                PromptTemplate = step.PromptTemplate,
                ModelOverride = step.ModelOverride,
                TemperatureOverride = step.TemperatureOverride,
                MaxTokensOverride = step.MaxTokensOverride,
                ConfigJson = SavedConfigJson(step)
            });
        }

        return workflow.Id;
    }

    /// <summary>The settings a step is saved with: a cleared settings box saves no settings.</summary>
    private static string? SavedConfigJson(WorkflowStepItem step) =>
        string.IsNullOrWhiteSpace(step.ConfigJson) ? null : step.ConfigJson;

    [RelayCommand]
    private void CancelEdit()
    {
        _editingWorkflowId = null;
        IsEditing = false;
        EditSteps.Clear();
    }

    [RelayCommand]
    private void AddStep()
    {
        var nextOrder = EditSteps.Count + 1;
        EditSteps.Add(new WorkflowStepItem(_localization)
        {
            StepOrder = nextOrder,
            Name = DefaultStepName(nextOrder),
            StepType = "AiPrompt",
            PromptTemplate = "{{previous_output}}"
        });
    }

    /// <summary>The name a new step starts with.</summary>
    private string DefaultStepName(int stepNumber) => _localization.GetString("WfBuilder_DefaultStepName", stepNumber);

    [RelayCommand]
    private void RemoveStep(WorkflowStepItem step)
    {
        EditSteps.Remove(step);
        // Reorder remaining steps
        for (int i = 0; i < EditSteps.Count; i++)
        {
            EditSteps[i].StepOrder = i + 1;
        }
    }

    [RelayCommand]
    private void MoveStepUp(WorkflowStepItem step)
    {
        var index = EditSteps.IndexOf(step);
        if (index > 0)
        {
            EditSteps.Move(index, index - 1);
            for (int i = 0; i < EditSteps.Count; i++)
                EditSteps[i].StepOrder = i + 1;
        }
    }

    [RelayCommand]
    private void MoveStepDown(WorkflowStepItem step)
    {
        var index = EditSteps.IndexOf(step);
        if (index < EditSteps.Count - 1)
        {
            EditSteps.Move(index, index + 1);
            for (int i = 0; i < EditSteps.Count; i++)
                EditSteps[i].StepOrder = i + 1;
        }
    }

    [RelayCommand(CanExecute = nameof(CanChangeWorkflowSelection))]
    private async Task DeleteWorkflowAsync(long workflowId)
    {
        var name = Workflows.FirstOrDefault(row => row.Id == workflowId)?.Name ?? string.Empty;
        var confirmed = await new ConfirmationRequest(
            _localization.GetString("WfBuilder_DeleteConfirmTitle"),
            _localization.GetString("WfBuilder_DeleteConfirmMessage", name),
            _localization.GetString("WfBuilder_DeleteConfirmButton"),
            _localization.GetString("WfBuilder_DialogCancel")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await _workflowService.DeleteWorkflowAsync(workflowId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete workflow {Id}", workflowId);
            WorkflowOutcome = Outcome.Failed(_localization.GetString("WfBuilder_DeleteWorkflowFailed"));
            return;
        }

        ListOutcome = Outcome.Done(_localization.GetString("WfBuilder_WorkflowDeleted"), name);
        await LoadWorkflowsAsync();
    }

    [RelayCommand]
    private async Task RunWorkflowAsync(long workflowId)
    {
        ClearFocusedWorkflowRunLanding();
        ClearRunInspection();
        IsRunning = true;
        RunOutcome = Outcome.Working(_localization.GetString("WfBuilder_RunStatusRunning"));

        using var stop = new CancellationTokenSource();
        _runCts = stop;
        try
        {
            RunOutcome = await ExecuteAsync(workflowId, stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            RunOutcome = CancelledOutcome(StepOutputs.Count(step => step.Success));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Workflow execution failed");
            RunOutcome = Outcome.Failed(_localization.GetString("WfBuilder_ExecutionFailed"));
        }
        finally
        {
            _runCts = null;
            IsRunning = false;
        }

        await LoadWorkflowsAsync();
        if (SelectedWorkflow is { } workflow)
        {
            await LoadRecentRunsAsync(workflow);
            _shownRunStartedAt = RecentRuns.FirstOrDefault()?.StartedAt ?? _shownRunStartedAt;
        }
    }

    private async Task<Outcome> ExecuteAsync(long workflowId, CancellationToken ct)
    {
        var workflow = await _workflowService.GetWorkflowAsync(workflowId)
            ?? throw new InvalidOperationException($"Workflow {workflowId} not found");
        if (workflow.Steps.Count == 0)
        {
            return Outcome.Failed(_localization.GetString("WfBuilder_NoSteps"));
        }

        RunTotalSteps = workflow.Steps.Count;
        _shownRunStartedAt = DateTime.UtcNow;
        var progress = new Progress<WorkflowStepResult>(step =>
        {
            RunProgress = StepOutputs.Count + 1;
            ShowStepOutput(step);
        });

        var result = await _workflowEngine.ExecuteWorkflowAsync(workflowId, RunInput, progress, ct);

        _shownRunStatus = result switch
        {
            { WasCancelled: true } => CancelledStatus,
            { Success: true } => CompletedStatus,
            _ => FailedStatus
        };
        RunOutput = result.FinalOutput;
        RunTotalTokens = result.TotalTokensUsed;
        RunDurationMs = result.TotalDurationMs;

        if (result.WasCancelled)
        {
            return CancelledOutcome(result.Steps.Count(step => step.Success));
        }

        return result.Success
            ? Outcome.Done(_localization.GetString("WfBuilder_WorkflowCompleted", FormatHelper.FormatDuration(result.TotalDurationMs)))
            : Outcome.Failed(_localization.GetString("WfBuilder_StepFailed", result.Steps.Count));
    }

    private Outcome CancelledOutcome(int finishedSteps) =>
        Outcome.Stopped(_localization.GetString("WfBuilder_WorkflowCancelled", finishedSteps));

    [RelayCommand]
    private async Task CancelRunAsync()
    {
        _runCts?.Cancel();
        await (_workflowEngine?.CancelExecutionAsync() ?? Task.CompletedTask);
    }

    [RelayCommand]
    private async Task ImportWorkflowAsync(string json)
    {
        WorkflowEntity workflow;
        try
        {
            workflow = await _workflowService.ImportWorkflowFromJsonAsync(json);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            Log.Warning(ex, "The pasted text is not a workflow");
            ListOutcome = Outcome.Failed(_localization.GetString("WfBuilder_ImportInvalidJson"));
            return;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to import workflow");
            ListOutcome = Outcome.Failed(_localization.GetString("WfBuilder_ImportFailed"));
            return;
        }

        ListOutcome = Outcome.Done(_localization.GetString("WfBuilder_WorkflowImported"), workflow.Name);
        await LoadWorkflowsAsync();
        SelectedWorkflow = Workflows.FirstOrDefault(row => row.Id == workflow.Id);
    }

    public void Dispose()
    {
        _runCts?.Cancel();
    }

    [RelayCommand(CanExecute = nameof(CanChangeWorkflowSelection))]
    private void OpenHistoricalRun(WorkflowRunHistoryDisplayItem? run)
    {
        if (run is null)
        {
            return;
        }

        ClearFocusedWorkflowRunLanding();
        ApplyHistoricalRun(run);
    }

    [RelayCommand]
    private void DismissFocusedWorkflowRunLanding() => ClearFocusedWorkflowRunLanding();

    partial void OnSelectedWorkflowChanged(WorkflowListItem? oldValue, WorkflowListItem? newValue)
    {
        if (oldValue?.Id != newValue?.Id)
        {
            // The result on screen, and what was said about it, belong to the other workflow.
            ClearRunInspection();
            WorkflowOutcome = null;
            HistoryOutcome = null;
            RecentRuns.Clear();
        }

        OnPropertyChanged(nameof(HasSelectedWorkflow));
        OnPropertyChanged(nameof(SelectedWorkflowId));
        OnPropertyChanged(nameof(SelectedWorkflowName));
        OnPropertyChanged(nameof(SelectedWorkflowSummary));
        OnPropertyChanged(nameof(IsSelectedWorkflowBuiltIn));
        OnPropertyChanged(nameof(IsSelectedWorkflowOwn));
        OnPropertyChanged(nameof(CanRunSelectedWorkflow));
        OnPropertyChanged(nameof(ShowWorkflowStarterEmptyState));
        OnPropertyChanged(nameof(ShowWorkflowRunnerSection));
        OnPropertyChanged(nameof(ShowRunResults));
        OnPropertyChanged(nameof(ShowRecentRunsEmptyState));
        NotifySelectedTemplateGuideChanged();

        if (_pendingOperationsRunRequest is null || newValue?.Id != _pendingOperationsRunRequest.WorkflowId)
        {
            ClearFocusedWorkflowRunLanding();
        }

        if (newValue is not null)
        {
            _ = LoadRecentRunsAsync(newValue);
        }
    }

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRunSelectedWorkflow));
        OnPropertyChanged(nameof(CanSaveCurrentResultToVault));
        SaveCurrentResultToVaultCommand.NotifyCanExecuteChanged();
        NotifyCanChangeWorkflowSelection();
    }

    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowWorkflowStarterEmptyState));
        OnPropertyChanged(nameof(ShowWorkflowRunnerSection));
        OnPropertyChanged(nameof(ShowRunResults));
        NotifyCanChangeWorkflowSelection();
    }

    private void NotifyCanChangeWorkflowSelection()
    {
        OnPropertyChanged(nameof(CanChangeWorkflowSelection));
        CreateWorkflowCommand.NotifyCanExecuteChanged();
        EditWorkflowCommand.NotifyCanExecuteChanged();
        DeleteWorkflowCommand.NotifyCanExecuteChanged();
        OpenHistoricalRunCommand.NotifyCanExecuteChanged();
    }

    partial void OnHistoryOutcomeChanged(Outcome? value) => OnPropertyChanged(nameof(ShowRecentRunsEmptyState));

    partial void OnEditCategoryChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedCategoryIndex));
    }

    partial void OnRunOutputChanged(string value)
    {
        OnPropertyChanged(nameof(HasRunOutput));
        OnPropertyChanged(nameof(HasRunOutputOrError));
        OnPropertyChanged(nameof(ShowRunResults));
        OnPropertyChanged(nameof(CanSaveCurrentResultToVault));
        SaveCurrentResultToVaultCommand.NotifyCanExecuteChanged();
    }

    partial void OnRunErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasRunOutputOrError));
        OnPropertyChanged(nameof(ShowRunResults));
    }

    private async Task LoadRecentRunsAsync(WorkflowListItem workflow)
    {
        try
        {
            var runs = await _workflowService.GetRecentRunsAsync(workflow.Id);
            if (SelectedWorkflow?.Id != workflow.Id)
            {
                return; // Another workflow was picked while these were read.
            }

            RecentRuns.Clear();
            foreach (var run in runs)
            {
                RecentRuns.Add(new WorkflowRunHistoryDisplayItem(run, _localization));
            }

            HistoryOutcome = null;
            ApplyPendingOperationsRunFocus(workflow.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load recent runs for workflow {WorkflowId}", workflow.Id);
            HistoryOutcome = Outcome.Failed(_localization.GetString("WfBuilder_LoadRecentRunsFailed"));
        }
    }

    private void ClearRunInspection()
    {
        RunOutcome = null;
        ResultOutcome = null;
        _shownRunStatus = CompletedStatus;
        RunErrorMessage = string.Empty;
        RunOutput = string.Empty;
        RunProgress = 0;
        RunTotalSteps = 0;
        RunTotalTokens = 0;
        RunDurationMs = 0;
        RunResultContextText = string.Empty;
        IsShowingStoredRun = false;
        StepOutputs.Clear();
    }

    private void NotifySelectedTemplateGuideChanged()
    {
        OnPropertyChanged(nameof(HasSelectedTemplateGuide));
        OnPropertyChanged(nameof(SelectedTemplateGuideSummary));
        OnPropertyChanged(nameof(SelectedTemplateGuideBestFor));
        OnPropertyChanged(nameof(SelectedTemplateGuideOutcome));
        OnPropertyChanged(nameof(SelectedTemplateGuideExamples));
        OnPropertyChanged(nameof(HasSelectedTemplateGuideExamples));
    }

    private void ApplyPendingWorkflowLaunchRequest()
    {
        var request = _workflowLaunchService?.ConsumePendingRequest();
        if (request is null)
        {
            return;
        }

        IsEditing = false;
        ClearRunInspection();
        RunInput = request.InputText;

        if (!string.IsNullOrWhiteSpace(request.RecommendedWorkflowName))
        {
            var recommendedWorkflow = Workflows.FirstOrDefault(workflow =>
                string.Equals(
                    workflow.Name,
                    request.RecommendedWorkflowName,
                    StringComparison.OrdinalIgnoreCase));

            if (recommendedWorkflow is not null)
            {
                SelectedWorkflow = recommendedWorkflow;
            }
        }

        ArrivalText = request.SourceLabel;
    }

    private void ApplyPendingOperationsWorkflowRunRequest()
    {
        var request = _operationsDrillInService?.ConsumePendingWorkflowRunRequest();
        if (request is null)
        {
            return;
        }

        ClearFocusedWorkflowRunLanding();
        _pendingOperationsRunRequest = request;

        var workflow = Workflows.FirstOrDefault(item => item.Id == request.WorkflowId);
        if (workflow is null)
        {
            ArrivalText = _localization.GetString("WfBuilder_RequestedRunUnavailable");
            _pendingOperationsRunRequest = null;
            return;
        }

        SelectedWorkflow = workflow;
    }

    private void ApplyPendingOperationsRunFocus(long workflowId)
    {
        if (_pendingOperationsRunRequest is null || _pendingOperationsRunRequest.WorkflowId != workflowId)
        {
            return;
        }

        foreach (var run in RecentRuns)
        {
            run.IsFocused = run.RunId == _pendingOperationsRunRequest.RunId;
        }

        var focusedRun = RecentRuns.FirstOrDefault(run => run.RunId == _pendingOperationsRunRequest.RunId);
        if (focusedRun is null)
        {
            ClearFocusedWorkflowRunLanding();
            ArrivalText = _localization.GetString("WfBuilder_RequestedRunNotInHistory");
            _pendingOperationsRunRequest = null;
            return;
        }

        var currentIndex = RecentRuns.IndexOf(focusedRun);
        if (currentIndex > 0)
        {
            RecentRuns.Move(currentIndex, 0);
        }

        ApplyHistoricalRun(focusedRun);
        ArrivalText = _pendingOperationsRunRequest.SourceLabel;
        _pendingOperationsRunRequest = null;
    }

    private void ClearFocusedWorkflowRunLanding()
    {
        ArrivalText = string.Empty;

        foreach (var run in RecentRuns)
        {
            run.IsFocused = false;
        }
    }

    /// <summary>The run Operations opened has been dealt with, so the note about it goes.</summary>
    private void LeaveFocusedWorkflowRun(WorkflowRunHistoryDisplayItem run)
    {
        if (run.IsFocused)
        {
            ClearFocusedWorkflowRunLanding();
        }
    }

    private void LeaveFocusedWorkflowRunOnScreen()
    {
        if (IsShowingStoredRun)
        {
            ClearFocusedWorkflowRunLanding();
        }
    }

    private WorkflowTemplateGuideContent? SelectedTemplateGuide
    {
        get
        {
            if (SelectedWorkflow is not { IsBuiltIn: true })
            {
                return null;
            }

            return FindTemplateGuide(SelectedWorkflow.Name);
        }
    }

    /// <summary>The guide for a built-in template, in the UI language, or null when it has none.</summary>
    private WorkflowTemplateGuideContent? FindTemplateGuide(string workflowName) =>
        TemplateGuideIds.TryGetValue(workflowName, out var id) ? BuildTemplateGuide(id) : null;

    private WorkflowTemplateGuideContent BuildTemplateGuide(TemplateGuideId id) => id switch
    {
        TemplateGuideId.SummarizeAndAct => new(
            _localization.GetString("WfBuilder_GuideSummarizeActSummary"),
            _localization.GetString("WfBuilder_GuideSummarizeActBestFor"),
            _localization.GetString("WfBuilder_GuideSummarizeActOutcome"),
            [
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideSummarizeActExample1")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideSummarizeActExample2")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideSummarizeActExample3"))
            ]),

        TemplateGuideId.ResearchBrief => new(
            _localization.GetString("WfBuilder_GuideResearchBriefSummary"),
            _localization.GetString("WfBuilder_GuideResearchBriefBestFor"),
            _localization.GetString("WfBuilder_GuideResearchBriefOutcome"),
            [
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideResearchBriefExample1")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideResearchBriefExample2")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideResearchBriefExample3"))
            ]),

        TemplateGuideId.DocumentReview => new(
            _localization.GetString("WfBuilder_GuideDocumentReviewSummary"),
            _localization.GetString("WfBuilder_GuideDocumentReviewBestFor"),
            _localization.GetString("WfBuilder_GuideDocumentReviewOutcome"),
            [
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideDocumentReviewExample1")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideDocumentReviewExample2")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideDocumentReviewExample3"))
            ]),

        TemplateGuideId.ContentRepurpose => new(
            _localization.GetString("WfBuilder_GuideContentRepurposeSummary"),
            _localization.GetString("WfBuilder_GuideContentRepurposeBestFor"),
            _localization.GetString("WfBuilder_GuideContentRepurposeOutcome"),
            [
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideContentRepurposeExample1")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideContentRepurposeExample2")),
                new WorkflowTemplateGuideExampleItem(_localization.GetString("WfBuilder_GuideContentRepurposeExample3"))
            ]),

        _ => throw new ArgumentOutOfRangeException(nameof(id), id, null)
    };

    private TextArtifactExportItem BuildCurrentResultArtifact() => BuildWorkflowResultArtifact(
        RunOutput,
        _shownRunStartedAt,
        WorkflowRunHistoryDisplayItem.StatusName(_localization, _shownRunStatus),
        RunTotalTokens,
        RunDurationMs);

    private TextArtifactExportItem BuildHistoricalRunArtifact(WorkflowRunHistoryDisplayItem run) => BuildWorkflowResultArtifact(
        run.FinalOutput,
        run.StartedAt,
        run.StatusText,
        run.TotalTokensUsed,
        run.DurationMs);

    /// <summary>Says which stored run is on screen.</summary>
    private string ShowingStoredRunText(WorkflowRunHistoryDisplayItem run) =>
        _localization.GetString("WfBuilder_ShowingStoredRun", run.StartedAtText);

    /// <summary>
    /// The name shown for a stored workflow category. The categories the editor offers are
    /// translated; any other category (an imported workflow can bring its own) is shown as stored.
    /// </summary>
    internal static string CategoryName(ILocalizationService localization, string category) => category switch
    {
        "Custom" => localization.GetString("WfBuilder_CategoryCustom"),
        "Research" => localization.GetString("WfBuilder_CategoryResearch"),
        "Writing" => localization.GetString("WfBuilder_CategoryWriting"),
        "Analysis" => localization.GetString("WfBuilder_CategoryAnalysis"),
        "Productivity" => localization.GetString("WfBuilder_CategoryProductivity"),
        _ => category
    };

    /// <summary>The step type as the editor names it, in the UI language.</summary>
    internal static string StepTypeName(ILocalizationService localization, string stepType) => stepType switch
    {
        WorkflowStepSettings.AiPrompt => localization.GetString("WfBuilder_StepTypeAiPrompt"),
        WorkflowStepSettings.DocumentLookup => localization.GetString("WfBuilder_StepTypeDocumentLookup"),
        WorkflowStepSettings.TextTransform => localization.GetString("WfBuilder_StepTypeTextTransform"),
        WorkflowStepSettings.ConditionalBranch => localization.GetString("WfBuilder_StepTypeConditionalBranch"),
        WorkflowStepSettings.OutputFormat => localization.GetString("WfBuilder_StepTypeOutputFormat"),
        _ => stepType
    };

    /// <summary>
    /// The artifact a result is saved or exported as. Its metadata names, title and file name
    /// stay as they are; the status, which the page shows too, is in the UI language.
    /// </summary>
    private TextArtifactExportItem BuildWorkflowResultArtifact(
        string resultText,
        DateTime startedAt,
        string status,
        long totalTokensUsed,
        double? durationMs)
    {
        var normalizedWorkflowName = string.IsNullOrWhiteSpace(SelectedWorkflowName)
            ? "Workflow"
            : SelectedWorkflowName.Trim();
        var timestamp = startedAt.ToLocalTime().ToString("yyyy-MM-dd_HHmmss");

        var metadata = new Dictionary<string, string>
        {
            ["Workflow"] = normalizedWorkflowName,
            ["Captured"] = startedAt.ToLocalTime().ToString("yyyy-MM-dd h:mm tt", CultureInfo.InvariantCulture),
            ["Status"] = status
        };

        if (totalTokensUsed > 0)
        {
            metadata[TokensField] = totalTokensUsed.ToString();
        }

        if (durationMs is double duration && duration > 0)
        {
            metadata[DurationField] = $"{duration:F0}";
        }

        return new TextArtifactExportItem
        {
            Title = $"{normalizedWorkflowName} Result {timestamp}",
            Content = resultText.Trim(),
            Metadata = metadata
        };
    }

    private async Task<Outcome> SaveWorkflowResultToVaultAsync(TextArtifactExportItem artifact)
    {
        try
        {
            var tempDir = Path.Combine(_appPaths.GetTempPath(), "WorkflowResults");
            Directory.CreateDirectory(tempDir);

            var safeFileName = PathHelper.SanitizeFileName(artifact.Title);
            var tempFilePath = Path.Combine(tempDir, $"{safeFileName}.txt");

            var fileContent = BuildWorkflowResultDocumentContent(artifact);

            await File.WriteAllTextAsync(tempFilePath, fileContent);

            // Imports of connector items allow the same text twice, so the question is asked here
            var hash = await HashHelper.ComputeFileHashAsync(tempFilePath);
            if (await _documentService.GetDocumentByHashAsync(hash) is { } saved)
            {
                return Outcome.Done(_localization.GetString("WfBuilder_AlreadyInVault"), saved.FileName);
            }

            var document = await _documentService.ImportExternalContentAsync(
                tempFilePath,
                fileTypeOverride: "WorkflowResult",
                displayName: $"{safeFileName}.txt",
                sourceUrl: null,
                collectionId: null,
                ct: default);
            return Outcome.Done(_localization.GetString("WfBuilder_SavedToVault"), document.FileName);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save workflow result to vault");
            return Outcome.Failed(_localization.GetString("WfBuilder_SaveResultToVaultFailed"));
        }
    }

    private async Task<Outcome> ExportWorkflowResultAsync(TextArtifactExportItem artifact, ExportOptions options)
    {
        var result = _exportService is null
            ? ExportResult.Fail("No export service")
            : await _exportService.ExportTextArtifactAsync(artifact, options);
        if (result.Success)
        {
            return Outcome.Done(_localization.GetString("Export_ExportedTo", Path.GetFileName(result.FilePath) ?? string.Empty));
        }

        Log.Error("Failed to export a workflow result: {Reason}", result.ErrorMessage);
        return Outcome.Failed(_localization.GetString("Export_Failed"));
    }

    private static string BuildWorkflowResultDocumentContent(TextArtifactExportItem artifact)
    {
        // How long the run took and what it cost are no part of what it found
        var metadataLines = artifact.Metadata?
            .Where(pair => pair.Key is not (TokensField or DurationField))
            .Select(pair => $"{pair.Key}: {pair.Value}")
            .ToArray() ?? Array.Empty<string>();

        return string.Join(
            Environment.NewLine,
            metadataLines
                .Concat(
                [
                    string.Empty,
                    "Result",
                    "------",
                    artifact.Content
                ]));
    }

    private void ApplyHistoricalRun(WorkflowRunHistoryDisplayItem run)
    {
        ClearRunInspection();
        _shownRunStatus = run.Status;
        _shownRunStartedAt = run.StartedAt;
        RunErrorMessage = run.ErrorMessage;
        RunOutput = run.FinalOutput;
        RunProgress = run.StepsCompleted;
        RunTotalSteps = run.TotalSteps;
        RunTotalTokens = run.TotalTokensUsed;
        RunDurationMs = run.DurationMs ?? 0;
        IsShowingStoredRun = true;
        foreach (var step in run.StepResults)
        {
            ShowStepOutput(step);
        }

        RunResultContextText = ShowingStoredRunText(run);
    }

    private void ShowStepOutput(WorkflowStepResult step) => StepOutputs.Add(new StepOutputItem
    {
        StepOrder = StepOutputs.Count + 1,
        StepName = step.StepName,
        Output = step.Output,
        TokensUsed = step.TokensUsed,
        Success = step.Success,
        ErrorMessage = step.ErrorMessage ?? string.Empty
    });
}

// ===================================================================
// VIEW MODELS for list items and step display
// ===================================================================

public partial class WorkflowListItem : ObservableObject
{
    [ObservableProperty] private long _id;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _category = "Custom";

    /// <summary>
    /// The category as the list shows it, in the user's language. <see cref="Category"/> keeps
    /// the stored value.
    /// </summary>
    [ObservableProperty] private string _categoryLabel = string.Empty;

    [ObservableProperty] private bool _isBuiltIn;
    [ObservableProperty] private int _stepCount;
    [ObservableProperty] private int _runCount;

    /// <summary>What a screen reader says for this row.</summary>
    public override string ToString() => Name;
}

public partial class WorkflowStepItem : ObservableObject
{
    private readonly ILocalizationService _localization;
    private WorkflowStepSettingsProblem? _configProblem;
    private string _configError = string.Empty;

    /// <param name="localization">Translates the settings hint and error.</param>
    public WorkflowStepItem(ILocalizationService localization)
    {
        _localization = localization;
    }

    [ObservableProperty] private long _id;
    [ObservableProperty] private int _stepOrder;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _stepType = WorkflowStepSettings.AiPrompt;
    [ObservableProperty] private string _promptTemplate = string.Empty;
    [ObservableProperty] private string? _modelOverride;
    [ObservableProperty] private double? _temperatureOverride;
    [ObservableProperty] private int? _maxTokensOverride;

    /// <summary>
    /// Step-specific settings as JSON (lookup collection, transform, branch condition, output
    /// format), edited in the step's settings box and checked by <see cref="WorkflowStepSettings"/>.
    /// </summary>
    [ObservableProperty] private string? _configJson;

    /// <summary>The settings box's text: <see cref="ConfigJson"/>, with no settings as empty text.</summary>
    public string ConfigText
    {
        get => ConfigJson ?? string.Empty;
        set => ConfigJson = value;
    }

    /// <summary>
    /// Position of <see cref="StepType"/> among the offered types, bound two-way by the dropdown;
    /// -1 when an imported step has a type the editor does not offer, which then stays.
    /// </summary>
    public int SelectedStepTypeIndex
    {
        get
        {
            for (var i = 0; i < WorkflowStepSettings.StepTypes.Count; i++)
            {
                if (WorkflowStepSettings.StepTypes[i] == StepType) return i;
            }

            return -1;
        }
        set
        {
            if (value >= 0 && value < WorkflowStepSettings.StepTypes.Count)
            {
                StepType = WorkflowStepSettings.StepTypes[value];
            }
        }
    }

    /// <summary>True when the step's type reads settings, which is when the settings box is shown.</summary>
    public bool HasSettings => WorkflowStepSettings.HasSettings(StepType);

    /// <summary>Settings that work for the step's type, shown in the empty settings box.</summary>
    public string ConfigExample => WorkflowStepSettings.Example(StepType);

    /// <summary>What the step's type reads from its settings.</summary>
    public string ConfigHint => DescribeSettings(StepType);

    /// <summary>What is wrong with the settings, or empty when the step can use them.</summary>
    public string ConfigError => _configError;

    /// <summary>True when the engine cannot use the settings as written; the workflow is then not saved.</summary>
    public bool HasConfigError => _configProblem is not null;

    partial void OnStepTypeChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedStepTypeIndex));
        OnPropertyChanged(nameof(HasSettings));
        OnPropertyChanged(nameof(ConfigExample));
        OnPropertyChanged(nameof(ConfigHint));
        CheckSettings();
    }

    partial void OnConfigJsonChanged(string? value)
    {
        OnPropertyChanged(nameof(ConfigText));
        CheckSettings();
    }

    private void CheckSettings()
    {
        _configProblem = WorkflowStepSettings.Validate(StepType, ConfigJson);
        _configError = _configProblem is null ? string.Empty : DescribeProblem(_configProblem);
        OnPropertyChanged(nameof(ConfigError));
        OnPropertyChanged(nameof(HasConfigError));
    }

    private string DescribeSettings(string? stepType)
    {
        switch (stepType)
        {
            case WorkflowStepSettings.DocumentLookup:
                return _localization.GetString("WfBuilder_StepSettingsHintDocumentLookup");

            case WorkflowStepSettings.TextTransform:
                var transforms = string.Join(", ", WorkflowStepSettings.TextTransforms);
                return _localization.GetString("WfBuilder_StepSettingsHintTextTransform", transforms);

            case WorkflowStepSettings.ConditionalBranch:
                var conditions = string.Join(", ", WorkflowStepSettings.Conditions);
                return _localization.GetString("WfBuilder_StepSettingsHintConditionalBranch", conditions);

            case WorkflowStepSettings.OutputFormat:
                var formats = string.Join(", ", WorkflowStepSettings.OutputFormats);
                return _localization.GetString("WfBuilder_StepSettingsHintOutputFormat", formats);

            default:
                return string.Empty;
        }
    }

    private string DescribeProblem(WorkflowStepSettingsProblem problem)
    {
        var setting = problem.Setting ?? string.Empty;
        var value = problem.Value ?? string.Empty;
        var choices = string.Join(", ", problem.Choices);
        var example = problem.Example ?? string.Empty;

        return problem.Kind switch
        {
            WorkflowStepSettingsProblemKind.Required => _localization.GetString("WfBuilder_StepSettingsRequired"),

            WorkflowStepSettingsProblemKind.InvalidJson => _localization.GetString("WfBuilder_StepSettingsInvalidJson", problem.Line, problem.Position),

            WorkflowStepSettingsProblemKind.NotAnObject => _localization.GetString("WfBuilder_StepSettingsNotAnObject", example),

            WorkflowStepSettingsProblemKind.UnknownSetting => _localization.GetString("WfBuilder_StepSettingsUnknownSetting", setting, choices),

            WorkflowStepSettingsProblemKind.NotText => _localization.GetString("WfBuilder_StepSettingsNotText", setting),

            WorkflowStepSettingsProblemKind.NotAWholeNumber => _localization.GetString("WfBuilder_StepSettingsNotAWholeNumber", setting, example),

            WorkflowStepSettingsProblemKind.UnknownChoice => _localization.GetString("WfBuilder_StepSettingsUnknownChoice", setting, value, choices),

            WorkflowStepSettingsProblemKind.InvalidPattern => _localization.GetString("WfBuilder_StepSettingsInvalidPattern", setting),

            _ => string.Empty,
        };
    }
}

/// <summary>What one step of the run on screen produced, or why it did not.</summary>
public sealed class StepOutputItem
{
    public required int StepOrder { get; init; }
    public required string StepName { get; init; }
    public required string Output { get; init; }
    public required long TokensUsed { get; init; }
    public required bool Success { get; init; }
    public required string ErrorMessage { get; init; }
}

public sealed partial class WorkflowRunHistoryDisplayItem : ObservableObject
{
    private readonly ILocalizationService _localization;

    /// <param name="run">The stored run.</param>
    /// <param name="localization">Translates the status and details.</param>
    public WorkflowRunHistoryDisplayItem(WorkflowRunHistoryItem run, ILocalizationService localization)
    {
        _localization = localization;
        RunId = run.RunId;
        Status = run.Status;
        StartedAt = run.StartedAt;
        StartedAtText = FormatHelper.DateAndTime(run.StartedAt);
        FinalOutput = run.FinalOutput;
        ErrorMessage = run.ErrorMessage ?? string.Empty;
        StepsCompleted = run.StepsCompleted;
        TotalSteps = run.TotalSteps;
        TotalTokensUsed = run.TotalTokensUsed;
        DurationMs = run.DurationMs;
        StepResults = run.StepResults;
    }

    [ObservableProperty] private bool _isFocused;

    /// <summary>How saving or exporting this run's result ended.</summary>
    [ObservableProperty] private Outcome? _outcome;

    public long RunId { get; }
    public string Status { get; }
    public DateTime StartedAt { get; }
    public string StartedAtText { get; }
    public string FinalOutput { get; }
    public string ErrorMessage { get; }
    public int StepsCompleted { get; }
    public int TotalSteps { get; }
    public long TotalTokensUsed { get; }
    public double? DurationMs { get; }
    public IReadOnlyList<WorkflowStepResult> StepResults { get; }
    public string StatusText => StatusName(_localization, Status);

    /// <summary>The name shown for a stored run status ("completed", "failed" and so on).</summary>
    internal static string StatusName(ILocalizationService localization, string status) => status switch
    {
        "completed" => localization.GetString("WfBuilder_RunStatusCompleted"),
        "failed" => localization.GetString("WfBuilder_RunStatusFailed"),
        "cancelled" => localization.GetString("WfBuilder_RunStatusCancelled"),
        "running" => localization.GetString("WfBuilder_RunStatusRunning"),
        _ => localization.GetString("WfBuilder_RunStatusPending")
    };

    public string DetailText
    {
        get
        {
            var detail = TotalTokensUsed > 0
                ? _localization.GetString("WfBuilder_RunDetailTokens", StepsCompleted, TotalSteps, TotalTokensUsed)
                : _localization.GetString("WfBuilder_RunDetailSteps", StepsCompleted, TotalSteps);

            return DurationMs is > 0 ? $"{detail}, {FormatHelper.FormatDuration(DurationMs.Value)}" : detail;
        }
    }

    /// <summary>The first line of the result that says something, without its Markdown marks.</summary>
    public string PreviewText => FinalOutput
        .Split('\n')
        .Select(line => line.Trim().TrimStart('#', '>', '-', '*', ' ').Replace("**", string.Empty))
        .FirstOrDefault(line => line.Length > 0) ?? string.Empty;

    /// <summary>False for a run that ended before its first step: the row already says all there is.</summary>
    public bool HasSomethingToOpen => HasOutput || StepResults.Count > 0;

    public bool HasOutput => !string.IsNullOrWhiteSpace(FinalOutput);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
}

public sealed class WorkflowTemplateGuideContent
{
    public WorkflowTemplateGuideContent(
        string summary,
        string bestFor,
        string outcome,
        IReadOnlyList<WorkflowTemplateGuideExampleItem> examples)
    {
        Summary = summary;
        BestFor = bestFor;
        Outcome = outcome;
        Examples = examples;
    }

    public string Summary { get; }
    public string BestFor { get; }
    public string Outcome { get; }
    public IReadOnlyList<WorkflowTemplateGuideExampleItem> Examples { get; }
}

public sealed class WorkflowTemplateGuideExampleItem
{
    public WorkflowTemplateGuideExampleItem(string text)
    {
        Text = text;
    }

    public string Text { get; }
}
