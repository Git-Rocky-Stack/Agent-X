using System.Collections.ObjectModel;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Backup;
using AgentX.Core.Services.Backup.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class BackupRestoreViewModel : ObservableObject
{
    private readonly IBackupService _backupService;
    private readonly ISettingsService _settingsService;
    private readonly ILocalizationService _localization;
    private readonly IAppRestart _appRestart;

    public BackupRestoreViewModel(
        IBackupService backupService,
        ISettingsService settingsService,
        ILocalizationService localization,
        IAppRestart appRestart)
    {
        _backupService = backupService;
        _settingsService = settingsService;
        _localization = localization;
        _appRestart = appRestart;
    }

    /// <summary>Asks before something is replaced or deleted. The page supplies it.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    /// <summary>
    /// Asks for the password of an encrypted backup and answers null when the user cancels. The
    /// argument says why the last answer did not do, null the first time. The page supplies it.
    /// </summary>
    public Func<string?, Task<string?>>? AskForPasswordAsync { get; set; }

    // -- What a backup would hold -----------------------------
    private BackupSizeEstimate _estimate = new();

    [ObservableProperty] private bool _hasEstimate;
    [ObservableProperty] private string _databaseSize = string.Empty;
    [ObservableProperty] private string _webPagesSize = string.Empty;
    [ObservableProperty] private string _totalSize = string.Empty;
    [ObservableProperty] private string _documentCount = string.Empty;

    // -- Create -----------------------------------------------
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateBackupCommand))]
    private string _backupDestination = string.Empty;

    [ObservableProperty] private bool _useEncryption;
    [ObservableProperty] private string _encryptionPassword = string.Empty;

    /// <summary>
    /// Whether the pages saved by Web Import go into the backup. They are the only documents
    /// Agent-X keeps as files; the text of every other document is in the database.
    /// </summary>
    [ObservableProperty] private bool _includeWebPages = true;

    [ObservableProperty] private string _backupNotes = string.Empty;
    [ObservableProperty] private Outcome? _createOutcome;

    // -- Restore ----------------------------------------------
    public ObservableCollection<BackupHistoryItem> Backups { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreFileCommand))]
    private string _restoreFilePath = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    private bool _isRestoring;

    [ObservableProperty] private Outcome? _restoreOutcome;

    // -- Progress of the backup or restore that is running ----
    [ObservableProperty] private int _progressPercent;
    [ObservableProperty] private string _progressText = string.Empty;

    // -- Schedule ---------------------------------------------
    private ScheduleValues? _savedSchedule;

    /// <summary>False when the saved schedule could not be read: showing "off" would then be a guess.</summary>
    [ObservableProperty] private bool _hasSchedule;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveScheduleCommand))]
    private bool _scheduledBackupEnabled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveScheduleCommand))]
    private int _scheduledIntervalHours = 168;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveScheduleCommand))]
    private int _maxBackupsToKeep = 5;

    /// <summary>Folder for scheduled backups; empty uses the Agent-X data folder.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveScheduleCommand))]
    private string _scheduledBackupDestination = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveScheduleCommand))]
    private bool _scheduledBackupUseEncryption;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveScheduleCommand))]
    private string _scheduledBackupPassword = string.Empty;

    [ObservableProperty] private Outcome? _scheduleOutcome;

    public async Task InitializeAsync()
    {
        if (BackupDestination.Length == 0)
        {
            BackupDestination = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AgentX Backups");
        }

        await LoadBackupsAsync();
        await EstimateSizeAsync();
        await LoadScheduleAsync();
    }

    private async Task LoadBackupsAsync()
    {
        try
        {
            var backups = await _backupService.GetBackupHistoryAsync();
            Backups.Clear();
            foreach (var backup in backups)
            {
                Backups.Add(new BackupHistoryItem
                {
                    Id = backup.Id,
                    FilePath = backup.FilePath,
                    FileName = backup.FileName,
                    When = FormatHelper.DateAndTime(backup.CreatedAt),
                    Size = FormatMegabytes(backup.SizeMB),
                    Kind = DescribeBackupType(backup.BackupType),
                    Notes = backup.Notes ?? string.Empty,
                    IsMissing = !File.Exists(backup.FilePath)
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load backup history");
            RestoreOutcome = Outcome.Failed(_localization.GetString("Backup_LoadFailed"));
        }
    }

    /// <summary>
    /// The name shown for a stored backup type ("manual" or "scheduled"). Any other type is
    /// shown as stored.
    /// </summary>
    private string DescribeBackupType(string backupType) => backupType switch
    {
        "manual" => _localization.GetString("Backup_TypeManual"),
        "scheduled" => _localization.GetString("Backup_TypeScheduled"),
        _ => backupType
    };

    private static string FormatMegabytes(double megabytes) =>
        FormatHelper.FormatBytes((long)Math.Round(megabytes * 1024 * 1024));

    private async Task EstimateSizeAsync()
    {
        try
        {
            _estimate = await _backupService.EstimateBackupSizeAsync();
            ShowEstimate();
            HasEstimate = true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to estimate backup size");
        }
    }

    private void ShowEstimate()
    {
        DocumentCount = Figures.Grouped(_estimate.DocumentCount);
        DatabaseSize = FormatMegabytes(_estimate.DatabaseSizeMB);
        WebPagesSize = FormatMegabytes(_estimate.DocumentsSizeMB);
        TotalSize = FormatMegabytes(IncludeWebPages ? _estimate.TotalEstimatedMB : _estimate.DatabaseSizeMB);
    }

    partial void OnIncludeWebPagesChanged(bool value) => ShowEstimate();

    private bool CanCreateBackup() => !string.IsNullOrWhiteSpace(BackupDestination);

    [RelayCommand(CanExecute = nameof(CanCreateBackup))]
    private async Task CreateBackupAsync()
    {
        CreateOutcome = null;

        // An empty password used to produce an unencrypted backup although encryption was checked.
        if (UseEncryption && string.IsNullOrWhiteSpace(EncryptionPassword))
        {
            CreateOutcome = Outcome.Failed(_localization.GetString("Backup_PasswordRequired"));
            return;
        }

        ProgressPercent = 0;
        ProgressText = _localization.GetString("Backup_Creating");

        try
        {
            Directory.CreateDirectory(BackupDestination);

            var result = await _backupService.CreateBackupAsync(
                new BackupOptions
                {
                    DestinationPath = BackupDestination,
                    EncryptionPassword = UseEncryption ? EncryptionPassword : null,
                    IncludeDocuments = IncludeWebPages,
                    Notes = string.IsNullOrWhiteSpace(BackupNotes) ? null : BackupNotes.Trim(),
                    BackupType = "manual"
                },
                ShowProgress());

            if (!result.Success)
            {
                CreateOutcome = Outcome.Failed(_localization.GetString("Backup_Failed"));
                return;
            }

            var created = _localization.GetString("Backup_Created", FormatMegabytes(result.SizeMB));
            CreateOutcome = result.SkippedFiles.Count == 0
                ? Outcome.Done(created)
                : Outcome.Partly(created, _localization.GetString("Backup_Skipped", string.Join(", ", result.SkippedFiles)));
            BackupNotes = string.Empty;
            await LoadBackupsAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Backup creation failed");
            CreateOutcome = Outcome.Failed(_localization.GetString("Backup_Failed"));
        }
    }

    private Progress<BackupProgress> ShowProgress() => new(progress => ProgressPercent = progress.PercentComplete);

    private bool CanRestoreFile() => !string.IsNullOrWhiteSpace(RestoreFilePath);

    /// <summary>Restores the file the user chose.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreFile))]
    private Task RestoreFileAsync() => RestoreAsync(RestoreFilePath);

    /// <summary>Restores one of the listed backups.</summary>
    [RelayCommand]
    private Task RestoreBackupAsync(BackupHistoryItem? backup) =>
        backup is null ? Task.CompletedTask : RestoreAsync(backup.FilePath);

    /// <summary>
    /// Checks the file, asks, and replaces the whole database with it. A wrong password is asked
    /// for again. Nothing is said when the user cancels: nothing happened.
    /// </summary>
    private async Task RestoreAsync(string filePath)
    {
        if (IsRestoring)
        {
            return;
        }

        IsRestoring = true;
        RestoreOutcome = null;
        ProgressPercent = 0;
        ProgressText = _localization.GetString("Backup_Checking");

        try
        {
            if (!await _backupService.ValidateBackupAsync(filePath))
            {
                RestoreOutcome = Outcome.Failed(_localization.GetString("Backup_InvalidFile"));
                return;
            }

            var isEncrypted = await _backupService.IsEncryptedBackupAsync(filePath);
            var request = new ConfirmationRequest(
                _localization.GetString("Backup_RestoreConfirmTitle"),
                _localization.GetString("Backup_RestoreConfirmMessage"),
                _localization.GetString("Backup_RestoreButton"),
                _localization.GetString("Backup_CancelButton"));
            if (!await request.IsConfirmedByAsync(ConfirmDestructiveActionAsync))
            {
                return;
            }

            string? problem = null;
            while (true)
            {
                string? password = null;
                if (isEncrypted)
                {
                    password = AskForPasswordAsync is null ? null : await AskForPasswordAsync(problem);
                    if (string.IsNullOrEmpty(password))
                    {
                        return;
                    }
                }

                ProgressText = _localization.GetString("Backup_Restoring");
                var result = await _backupService.RestoreFromBackupAsync(filePath, password, ShowProgress());
                if (isEncrypted && result.Problem == RestoreProblem.WrongPassword)
                {
                    problem = _localization.GetString("Backup_WrongPassword");
                    continue;
                }

                RestoreOutcome = Describe(result);
                IsRestartNeeded |= result.Success;
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Restore failed");
            RestoreOutcome = Outcome.Failed(_localization.GetString("Backup_RestoreFailed"));
        }
        finally
        {
            IsRestoring = false;
        }
    }

    /// <summary>Whether the app still runs on the data a restore has replaced.</summary>
    [ObservableProperty] private bool _isRestartNeeded;

    private bool CanRestart => !IsRestoring;

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartAsync() => _appRestart.RestartAsync();

    private Outcome Describe(RestoreResult result)
    {
        if (result.Success)
        {
            // Search caches, vector indexes and open pages still hold the replaced data, and the
            // restored database's schema is upgraded at startup.
            return Outcome.Partly(
                _localization.GetString("Backup_RestoreCompletedRestart"),
                _localization.GetString(
                    "Backup_RestoreSummary",
                    Figures.Grouped(result.RestoredConversationCount),
                    Figures.Grouped(result.RestoredDocumentCount),
                    Figures.Grouped(result.RestoredWorkflowCount)));
        }

        return Outcome.Failed(result.Problem switch
        {
            RestoreProblem.NotABackup => _localization.GetString("Backup_InvalidFile"),
            RestoreProblem.MadeElsewhere => _localization.GetString("Backup_MadeElsewhere"),
            RestoreProblem.DatabaseInUse => _localization.GetString("Backup_DatabaseInUse"),
            RestoreProblem.PreviousDatabaseNotPutBack => _localization.GetString(
                "Backup_PreviousKept", result.PreviousDatabasePath ?? string.Empty),
            _ => _localization.GetString("Backup_RestoreFailed")
        });
    }

    [RelayCommand]
    private async Task DeleteBackupAsync(BackupHistoryItem? backup)
    {
        if (backup is null)
        {
            return;
        }

        var request = new ConfirmationRequest(
            _localization.GetString("Backup_DeleteConfirmTitle"),
            _localization.GetString("Backup_DeleteConfirmMessage", backup.FileName),
            _localization.GetString("Backup_DeleteButton"),
            _localization.GetString("Backup_CancelButton"));
        if (!await request.IsConfirmedByAsync(ConfirmDestructiveActionAsync))
        {
            return;
        }

        RestoreOutcome = null;
        try
        {
            await _backupService.DeleteBackupAsync(backup.Id);
            Backups.Remove(backup);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete backup {Id}", backup.Id);
            RestoreOutcome = Outcome.Failed(_localization.GetString("Backup_DeleteFailed"));
        }
    }

    // --- Schedule (AppSettings.BackupSchedule) ---

    private ScheduleValues CurrentSchedule => new(
        ScheduledBackupEnabled,
        ScheduledIntervalHours,
        MaxBackupsToKeep,
        ScheduledBackupDestination?.Trim() ?? string.Empty,
        ScheduledBackupUseEncryption,
        ScheduledBackupUseEncryption ? ScheduledBackupPassword : string.Empty);

    /// <summary>Shows the schedule saved in settings (settings.json backupSchedule).</summary>
    private async Task LoadScheduleAsync()
    {
        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            var schedule = settings.BackupSchedule ?? new BackupScheduleConfig();

            // A hand-edited file can hold values the page cannot show; BackupService clamps
            // them the same way when it runs the schedule.
            ScheduledBackupEnabled = schedule.Enabled;
            ScheduledIntervalHours = ClampInterval(schedule.IntervalHours);
            MaxBackupsToKeep = Math.Max(0, schedule.MaxBackupsToKeep);
            ScheduledBackupDestination = schedule.DestinationPath ?? string.Empty;
            ScheduledBackupPassword = schedule.EncryptionPassword ?? string.Empty;
            ScheduledBackupUseEncryption = !string.IsNullOrEmpty(schedule.EncryptionPassword);
            RememberSchedule();
            ScheduleOutcome = null;
            HasSchedule = true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the backup schedule");
            HasSchedule = false;
            ScheduleOutcome = Outcome.Failed(_localization.GetString("Backup_ScheduleLoadFailed"));
        }
    }

    private static int ClampInterval(int hours) => Math.Clamp(hours, 1, BackupScheduleConfig.MaxIntervalHours);

    private void RememberSchedule()
    {
        _savedSchedule = CurrentSchedule;
        SaveScheduleCommand.NotifyCanExecuteChanged();
    }

    private bool HasScheduleChanges() => _savedSchedule != CurrentSchedule;

    /// <summary>
    /// Saves the schedule through the settings service and applies it at once: an enabled
    /// schedule (re)starts the scheduled-backup loop with the saved values, a disabled one stops
    /// it. Nothing is saved when encryption is on without a password or the folder cannot be
    /// created, because every scheduled backup would then fail without telling anyone.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasScheduleChanges))]
    private async Task SaveScheduleAsync()
    {
        ScheduleOutcome = null;

        if (ScheduledBackupUseEncryption && string.IsNullOrWhiteSpace(ScheduledBackupPassword))
        {
            ScheduleOutcome = Outcome.Failed(_localization.GetString("Backup_SchedulePasswordRequired"));
            return;
        }

        // A cleared number field leaves a value no schedule can have
        ScheduledIntervalHours = ClampInterval(ScheduledIntervalHours);
        MaxBackupsToKeep = Math.Max(0, MaxBackupsToKeep);
        var schedule = CurrentSchedule;

        if (schedule.Destination.Length > 0)
        {
            try
            {
                Directory.CreateDirectory(schedule.Destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Log.Warning(ex, "The folder for scheduled backups cannot be created");
                ScheduleOutcome = Outcome.Failed(_localization.GetString("Backup_ScheduleFolderInvalid"));
                return;
            }
        }

        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            settings.BackupSchedule = new BackupScheduleConfig
            {
                Enabled = schedule.Enabled,
                IntervalHours = schedule.IntervalHours,
                MaxBackupsToKeep = schedule.MaxBackupsToKeep,
                DestinationPath = schedule.Destination,
                EncryptionPassword = schedule.UseEncryption ? schedule.Password : null,
            };
            await _settingsService.SaveSettingsAsync(settings);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save the backup schedule");
            ScheduleOutcome = Outcome.Failed(_localization.GetString("Backup_ScheduleNotSaved"));
            return;
        }

        ScheduledBackupDestination = schedule.Destination;
        RememberSchedule();

        try
        {
            if (schedule.Enabled)
            {
                await _backupService.StartScheduledBackupsAsync();
                ScheduleOutcome = Outcome.Done(
                    _localization.GetString("Backup_ScheduleSaved"), _localization.GetString("Backup_ScheduleSavedOn"));
            }
            else
            {
                _backupService.StopScheduledBackups();
                ScheduleOutcome = Outcome.Done(
                    _localization.GetString("Backup_ScheduleSaved"), _localization.GetString("Backup_ScheduleSavedOff"));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The backup schedule was saved but could not be applied");
            ScheduleOutcome = Outcome.Failed(_localization.GetString("Backup_ScheduleNotApplied"));
        }
    }

    private sealed record ScheduleValues(
        bool Enabled, int IntervalHours, int MaxBackupsToKeep, string Destination, bool UseEncryption, string Password);
}

/// <summary>A backup Agent-X has made, as its row shows it.</summary>
public sealed class BackupHistoryItem
{
    public long Id { get; init; }

    public string FilePath { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    public string When { get; init; } = string.Empty;

    public string Size { get; init; } = string.Empty;

    /// <summary>Made by hand or on schedule, in the user's language.</summary>
    public string Kind { get; init; } = string.Empty;

    public string Notes { get; init; } = string.Empty;

    /// <summary>True when the file is no longer where it was written, so there is nothing to restore.</summary>
    public bool IsMissing { get; init; }

    public override string ToString() => When;
}
