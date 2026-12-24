using System.Collections.ObjectModel;
using AgentX.App.Services;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Plugins;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class PluginManagerViewModel : ObservableObject
{
    // -- Services ---------------------------------------------------------
    private readonly IPluginService _pluginService;
    private readonly ILocalizationService _localization;
    private readonly IOperationsDrillInService _operationsDrillInService;

    // -- Page Properties --------------------------------------------------
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private int _pluginCount;

    /// <summary>How the last install ended.</summary>
    [ObservableProperty] private Outcome? _installOutcome;

    /// <summary>Why the list could not be read, or how the last uninstall or change to the selected plugins ended.</summary>
    [ObservableProperty] private Outcome? _listOutcome;

    /// <summary>Why the open plugin could not be switched on or off. Its switch shows a change that worked.</summary>
    [ObservableProperty] private Outcome? _switchOutcome;

    // -- Multi-Select State -----------------------------------------------
    [ObservableProperty] private bool _isMultiSelectMode;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private long _focusedPluginId;
    [ObservableProperty] private string _focusedPluginSourceLabel = string.Empty;

    public ObservableCollection<PluginDisplayItem> Plugins { get; } = new();

    /// <summary>The plugin the page shows in full; null while none is open. Its row is lit.</summary>
    [ObservableProperty] private PluginDisplayItem? _openPlugin;

    /// <summary>
    /// Raised when the ViewModel needs the View to show a file picker.
    /// The View subscribes to this and provides the selected file path back.
    /// </summary>
    public event Func<Task<string?>>? FilePickerRequested;

    /// <summary>
    /// Asks the user to confirm an uninstall and answers true when they do. The page supplies
    /// it (a ContentDialog). While it is unset, Uninstall removes nothing.
    /// </summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    // -- Constructor ------------------------------------------------------
    /// <param name="pluginService">Plugin install, uninstall and state changes.</param>
    /// <param name="localization">Every text the page shows: status lines, errors, labels and the uninstall confirmations.</param>
    /// <param name="operationsDrillInService">Focus requests from the Operations page.</param>
    public PluginManagerViewModel(
        IPluginService pluginService,
        ILocalizationService localization,
        IOperationsDrillInService operationsDrillInService)
    {
        _pluginService = pluginService;
        _localization = localization;
        _operationsDrillInService = operationsDrillInService;
        Log.Debug("PluginManagerViewModel created with services");
    }

    // -- Initialization ---------------------------------------------------
    public async Task InitializeAsync()
    {
        Log.Information("PluginManager initializing...");
        InstallOutcome = null;
        ListOutcome = null;
        SwitchOutcome = null;
        await LoadPluginsAsync();
    }

    // -- Load Plugins -----------------------------------------------------
    private async Task LoadPluginsAsync()
    {
        IsLoading = true;

        try
        {
            var plugins = await _pluginService.GetInstalledPluginsAsync();

            // The rows are new objects: what was ticked and what was open is found again by id.
            var ticked = Ticked().Select(plugin => plugin.Id).ToHashSet();
            var openId = OpenPlugin?.Id;

            Plugins.Clear();

            foreach (var plugin in plugins)
            {
                var item = CreateDisplayItem(plugin);
                item.IsSelected = ticked.Contains(item.Id);
                Plugins.Add(item);
            }

            PluginCount = Plugins.Count;
            CountTicked();

            ApplyPendingOperationsRequest();
            OpenPlugin = Plugins.FirstOrDefault(plugin => plugin.Id == (FocusedPluginId > 0 ? FocusedPluginId : openId));

            Log.Information("Loaded {Count} plugins", PluginCount);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load plugins");
            ListOutcome = Outcome.Failed(_localization.GetString("Plugin_LoadFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    // -- Refresh Command --------------------------------------------------
    [RelayCommand]
    private async Task RefreshPluginsAsync()
    {
        Log.Debug("Refresh plugins requested");
        ListOutcome = null;
        await LoadPluginsAsync();
    }

    // -- Install Plugin Command -------------------------------------------
    [RelayCommand]
    private async Task InstallPluginAsync()
    {
        Log.Debug("Install plugin requested");
        InstallOutcome = null;

        try
        {
            // Ask the View to show the file picker and return the selected path
            var packagePath = FilePickerRequested is not null
                ? await FilePickerRequested.Invoke()
                : null;

            if (string.IsNullOrWhiteSpace(packagePath))
            {
                Log.Debug("Install cancelled: no file selected");
                return;
            }

            InstallOutcome = Outcome.Working(_localization.GetString("Plugin_Installing"));

            var installed = await _pluginService.InstallPluginAsync(packagePath);

            // Add the newly installed plugin to the collection
            Plugins.Add(CreateDisplayItem(installed));
            PluginCount = Plugins.Count;

            InstallOutcome = Outcome.Done(
                _localization.GetString("Plugin_InstallSucceeded", installed.Name),
                _localization.GetString("Plugin_InstallSucceededDetail"));
            Log.Information("Plugin installed: {PluginName} v{Version} (ID: {Id})",
                installed.Name, installed.Version, installed.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to install plugin");
            InstallOutcome = Outcome.Failed(DescribeProblem(ex) ?? _localization.GetString("Plugin_InstallFailed"));
        }
    }

    // -- Uninstall Plugin Command -----------------------------------------
    /// <summary>
    /// Uninstalls a plugin once the user confirms: its folder, with any data it keeps there,
    /// and its record are deleted.
    /// </summary>
    [RelayCommand]
    private async Task UninstallPluginAsync(long id)
    {
        var target = Plugins.FirstOrDefault(p => p.Id == id);
        var pluginName = NameOf(id);

        var confirmed = await new ConfirmationRequest(
            _localization.GetString("Plugin_UninstallConfirmTitle"),
            _localization.GetString("Plugin_UninstallConfirmMessage", pluginName),
            _localization.GetString("Plugin_UninstallConfirmButton"),
            _localization.GetString("Plugin_ConfirmCancelButton")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            Log.Information("Uninstall of plugin ID {PluginId} was not confirmed", id);
            return;
        }

        Log.Information("Uninstalling plugin ID: {PluginId}", id);
        ListOutcome = Outcome.Working(_localization.GetString("Plugin_Uninstalling", pluginName));

        try
        {
            var result = await _pluginService.UninstallPluginAsync(id);

            // Remove from local collection
            if (target is not null)
            {
                Plugins.Remove(target);
                CountTicked();
            }

            if (OpenPlugin?.Id == id)
            {
                OpenPlugin = null;
            }

            PluginCount = Plugins.Count;
            // Windows can still hold some of the files of a plugin that is gone.
            ListOutcome = DescribeUninstall(
                _localization.GetString("Plugin_UninstallSucceeded", pluginName),
                result.LeftoverDirectory);

            Log.Information("Plugin uninstalled: {PluginName} (ID: {PluginId})", pluginName, id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to uninstall plugin ID: {PluginId}", id);
            ListOutcome = Outcome.Failed(_localization.GetString("Plugin_UninstallFailed", pluginName));
        }
    }

    // -- Enable Plugin Command --------------------------------------------
    [RelayCommand]
    private async Task EnablePluginAsync(long id)
    {
        Log.Information("Enabling plugin ID: {PluginId}", id);
        SwitchOutcome = null;

        try
        {
            await _pluginService.EnablePluginAsync(id);

            // Update the local display item. The service stores the activation time in UTC, and
            // TimeAgo reads UTC: a local time here read "5h ago" west of UTC a moment after enabling.
            var target = Plugins.FirstOrDefault(p => p.Id == id);
            if (target is not null)
            {
                var activatedAt = DateTime.UtcNow;
                target.IsEnabled = true;
                target.LastActivatedAt = activatedAt;
                target.LastActivatedAtFormatted = FormatHelper.TimeAgoWithMonths(activatedAt);
            }

            if (id == FocusedPluginId)
            {
                ClearPluginFocus();
            }

            Log.Information("Plugin enabled: {PluginId}", id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to enable plugin ID: {PluginId}", id);
            SwitchOutcome = Outcome.Failed(DescribeProblem(ex) ?? _localization.GetString("Plugin_EnableFailed", NameOf(id)));
        }
    }

    // -- Disable Plugin Command -------------------------------------------
    [RelayCommand]
    private async Task DisablePluginAsync(long id)
    {
        Log.Information("Disabling plugin ID: {PluginId}", id);
        SwitchOutcome = null;

        try
        {
            await _pluginService.DisablePluginAsync(id);

            // Update the local display item
            var target = Plugins.FirstOrDefault(p => p.Id == id);
            if (target is not null)
            {
                target.IsEnabled = false;
            }

            Log.Information("Plugin disabled: {PluginId}", id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to disable plugin ID: {PluginId}", id);
            SwitchOutcome = Outcome.Failed(_localization.GetString("Plugin_DisableFailed", NameOf(id)));
        }
    }

    // -- The open plugin --------------------------------------------------

    [RelayCommand]
    private void ShowPlugin(PluginDisplayItem? plugin) => OpenPlugin = plugin;

    partial void OnOpenPluginChanged(PluginDisplayItem? oldValue, PluginDisplayItem? newValue)
    {
        if (oldValue?.Id != newValue?.Id)
        {
            // It was about the plugin that is left
            SwitchOutcome = null;
        }

        if (FocusedPluginId > 0 && newValue?.Id != FocusedPluginId)
        {
            // Leaving the plugin that Operations pointed at ends that landing
            ClearPluginFocus();
        }

        foreach (var item in Plugins)
        {
            item.IsCurrent = ReferenceEquals(item, newValue);
        }
    }

    // -- Multi-Select Commands --------------------------------------------

    /// <summary>The ticked rows are the selection, so a command never acts on a row without a tick.</summary>
    private List<PluginDisplayItem> Ticked() => Plugins.Where(plugin => plugin.IsSelected).ToList();

    private void CountTicked() => SelectedCount = Ticked().Count;

    /// <summary>
    /// Toggles multi-select mode on or off. When toggled off, all selections are cleared.
    /// </summary>
    [RelayCommand]
    private void ToggleMultiSelect()
    {
        IsMultiSelectMode = !IsMultiSelectMode;
        if (!IsMultiSelectMode)
        {
            TickAll(false);
        }
        Log.Debug("Multi-select mode toggled: {IsActive}", IsMultiSelectMode);
    }

    /// <summary>Ticks a plugin, or takes its tick away.</summary>
    [RelayCommand]
    private void TogglePluginSelection(long pluginId)
    {
        if (Plugins.FirstOrDefault(item => item.Id == pluginId) is { } plugin)
        {
            plugin.IsSelected = !plugin.IsSelected;
            CountTicked();
        }
    }

    /// <summary>Selects all listed plugins.</summary>
    [RelayCommand]
    private void SelectAllPlugins() => TickAll(true);

    private void TickAll(bool isSelected)
    {
        foreach (var plugin in Plugins)
        {
            plugin.IsSelected = isSelected;
        }

        CountTicked();
    }

    /// <summary>Enables the selected plugins.</summary>
    [RelayCommand]
    private async Task BulkEnableAsync()
    {
        if (SelectedCount == 0) return;

        var includesFocused = Ticked().Any(plugin => plugin.IsFocused);
        ListOutcome = Outcome.Working(_localization.GetString("Plugin_BulkEnabling", SelectedCount));

        var (changed, failed) = await ForEachSelectedAsync(_pluginService.EnablePluginAsync);
        if (includesFocused)
        {
            ClearPluginFocus();
        }

        ListOutcome = DescribeSelection(_localization.GetString("Plugin_BulkEnabled", changed), changed, failed);
    }

    /// <summary>Disables the selected plugins.</summary>
    [RelayCommand]
    private async Task BulkDisableAsync()
    {
        if (SelectedCount == 0) return;

        ListOutcome = Outcome.Working(_localization.GetString("Plugin_BulkDisabling", SelectedCount));

        var (changed, failed) = await ForEachSelectedAsync(_pluginService.DisablePluginAsync);
        ListOutcome = DescribeSelection(_localization.GetString("Plugin_BulkDisabled", changed), changed, failed);
    }

    /// <summary>
    /// Uninstalls the selected plugins once the user confirms, and ends the selecting.
    /// Without confirmation the selection is kept.
    /// </summary>
    [RelayCommand]
    private async Task BulkUninstallAsync()
    {
        if (SelectedCount == 0) return;

        var count = SelectedCount;
        var confirmed = await new ConfirmationRequest(
            _localization.GetString("Plugin_BulkUninstallConfirmTitle"),
            _localization.GetString("Plugin_BulkUninstallConfirmMessage", count),
            _localization.GetString("Plugin_UninstallConfirmButton"),
            _localization.GetString("Plugin_ConfirmCancelButton")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            Log.Information("Bulk uninstall of {Count} plugins was not confirmed", count);
            return;
        }

        ListOutcome = Outcome.Working(_localization.GetString("Plugin_BulkUninstalling", count));

        var leftovers = new List<string>();
        var (changed, failed) = await ForEachSelectedAsync(async id =>
        {
            var result = await _pluginService.UninstallPluginAsync(id);
            if (result.LeftoverDirectory is not null)
            {
                leftovers.Add(result.LeftoverDirectory);
            }
        });

        IsMultiSelectMode = false;
        var uninstalled = _localization.GetString("Plugin_BulkUninstalled", changed);
        ListOutcome = failed.Count > 0
            ? DescribeSelection(uninstalled, changed, failed)
            : DescribeUninstall(uninstalled, leftovers.Count > 0 ? string.Join("; ", leftovers) : null);
    }

    /// <summary>
    /// Carries out <paramref name="change"/> for every selected plugin, clears the selection and
    /// reads the list again. One plugin that fails does not hold up the others.
    /// </summary>
    private async Task<(int Changed, IReadOnlyList<string> Failed)> ForEachSelectedAsync(Func<long, Task> change)
    {
        var changed = 0;
        var failed = new List<string>();
        foreach (var plugin in Ticked())
        {
            try
            {
                await change(plugin.Id);
                changed++;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "The change to the selected plugin {PluginId} failed", plugin.Id);
                failed.Add(plugin.Name);
            }
        }

        TickAll(false);
        await LoadPluginsAsync();
        return (changed, failed);
    }

    private Outcome DescribeSelection(string done, int changed, IReadOnlyList<string> failed)
    {
        if (failed.Count == 0)
        {
            return Outcome.Done(done);
        }

        var notDone = _localization.GetString("Plugin_BulkFailed", string.Join(", ", failed));
        return changed == 0 ? Outcome.Failed(notDone) : Outcome.Partly(done, notDone);
    }

    private Outcome DescribeUninstall(string done, string? leftover) =>
        leftover is null
            ? Outcome.Done(done)
            : Outcome.Partly(done, _localization.GetString("Plugin_FilesLeft", leftover));

    /// <summary>What the user can do about it, or null when only the log can tell.</summary>
    private string? DescribeProblem(Exception ex) => ex is PluginException problem
        ? problem.Problem switch
        {
            PluginProblem.InvalidPackage => _localization.GetString("Plugin_ProblemInvalidPackage"),
            PluginProblem.AlreadyInstalled => _localization.GetString("Plugin_ProblemAlreadyInstalled", problem.Subject),
            PluginProblem.NeedsNewerApp => _localization.GetString("Plugin_ProblemNeedsNewerApp", problem.Subject),
            PluginProblem.NeedsOtherPlugins => _localization.GetString("Plugin_ProblemNeedsOtherPlugins", problem.Subject),
            _ => null,
        }
        : null;

    private string NameOf(long id) =>
        Plugins.FirstOrDefault(plugin => plugin.Id == id)?.Name ?? _localization.GetString("Plugin_FallbackName", id);

    // -- Helpers ----------------------------------------------------------

    /// <summary>
    /// Creates a <see cref="PluginDisplayItem"/> from a <see cref="PluginEntity"/>.
    /// </summary>
    private PluginDisplayItem CreateDisplayItem(PluginEntity entity) => new()
    {
        Id = entity.Id,
        PluginId = entity.PluginId,
        Name = entity.Name,
        Version = entity.Version,
        Author = entity.Author,
        Description = entity.Description,
        PluginType = entity.PluginType,
        TypeLabel = DescribeType(entity.PluginType),
        InstallPath = entity.InstallPath,
        IsEnabled = entity.IsEnabled,
        InstalledAt = entity.InstalledAt,
        InstalledAtFormatted = FormatHelper.TimeAgoWithMonths(entity.InstalledAt),
        LastActivatedAt = entity.LastActivatedAt,
        LastActivatedAtFormatted = entity.LastActivatedAt.HasValue
            ? FormatHelper.TimeAgoWithMonths(entity.LastActivatedAt.Value)
            : _localization.GetString("Plugin_NeverActivated"),
        SettingsJson = entity.SettingsJson,
        ReadmeContent = entity.ReadmeContent
    };

    /// <summary>What the plugin adds, in the user's language. A type this build does not know is an extension.</summary>
    private string DescribeType(string? pluginType) =>
        Enum.TryParse<PluginType>(pluginType, ignoreCase: true, out var type)
            ? type switch
            {
                PluginType.DocumentProcessor => _localization.GetString("Plugin_TypeDocumentProcessor"),
                PluginType.AiProvider => _localization.GetString("Plugin_TypeAiProvider"),
                PluginType.QuickAction => _localization.GetString("Plugin_TypeQuickAction"),
                PluginType.WorkflowStep => _localization.GetString("Plugin_TypeWorkflowStep"),
                PluginType.DataConnector => _localization.GetString("Plugin_TypeDataConnector"),
                PluginType.Theme => _localization.GetString("Plugin_TypeTheme"),
                _ => _localization.GetString("Plugin_TypeExtension")
            }
            : _localization.GetString("Plugin_TypeExtension");

    private void ApplyPendingOperationsRequest()
    {
        var request = _operationsDrillInService.ConsumePendingPluginRequest();
        if (request is not null && request.PluginId > 0)
        {
            FocusedPluginId = request.PluginId;
            FocusedPluginSourceLabel = request.SourceLabel;
        }

        if (FocusedPluginId <= 0 || string.IsNullOrWhiteSpace(FocusedPluginSourceLabel))
        {
            ClearPluginFocus();
            return;
        }

        var target = Plugins.FirstOrDefault(plugin => plugin.Id == FocusedPluginId);
        if (target is null)
        {
            ClearPluginFocus();
            return;
        }

        foreach (var plugin in Plugins)
        {
            plugin.IsFocused = plugin.Id == FocusedPluginId;
        }

        if (Plugins.Remove(target))
        {
            Plugins.Insert(0, target);
        }
    }

    [RelayCommand]
    private void DismissFocusedPluginLanding()
    {
        ClearPluginFocus();
    }

    private void ClearPluginFocus()
    {
        foreach (var plugin in Plugins)
        {
            plugin.IsFocused = false;
        }

        FocusedPluginId = 0;
        FocusedPluginSourceLabel = string.Empty;
    }
}

// -- Display Item ----------------------------------------------------------

/// <summary>
/// Observable wrapper around <see cref="PluginEntity"/> fields for data-binding
/// in the Plugin Manager UI. Each property is observable so the UI reflects
/// real-time state changes (e.g. enable/disable toggling).
/// </summary>
public partial class PluginDisplayItem : ObservableObject
{
    [ObservableProperty] private long _id;
    [ObservableProperty] private string _pluginId = string.Empty;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _version = string.Empty;
    [ObservableProperty] private string _author = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _pluginType = string.Empty;
    [ObservableProperty] private string _installPath = string.Empty;
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private DateTime _installedAt;
    [ObservableProperty] private string _installedAtFormatted = string.Empty;
    [ObservableProperty] private DateTime? _lastActivatedAt;

    /// <summary>When the plugin was last enabled, or the view model's localized "Never".</summary>
    [ObservableProperty] private string _lastActivatedAtFormatted = string.Empty;
    [ObservableProperty] private string? _settingsJson;
    [ObservableProperty] private string? _readmeContent;
    [ObservableProperty] private bool _isFocused;

    /// <summary>Whether this is the plugin open in the detail panel. Lights its row in the list.</summary>
    [ObservableProperty] private bool _isCurrent;

    /// <summary>Whether this plugin is ticked in multi-select mode.</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>What the plugin adds, in the user's language.</summary>
    [ObservableProperty] private string _typeLabel = string.Empty;

    /// <summary>Whether the plugin stored any settings. An empty JSON object is none.</summary>
    public bool HasSettings => SettingsJson?.Trim() is { Length: > 2 };
}
