using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Backup;
using AgentX.Core.Services.Backup.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Settings;
using AgentX.Core.Validation;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

/// <summary>
/// The backup schedule (AppSettings.BackupSchedule) had no controls: users were told to edit
/// settings.json while Agent-X was closed, and a change applied at the next launch. The Backup
/// and Restore page now loads it, saves it through the settings service and starts or stops the
/// scheduled-backup loop at once.
/// </summary>
public sealed class BackupRestoreViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"agentx-bakvm-{Guid.NewGuid():N}");
    private readonly AppSettings _settings = new();
    private readonly Mock<ISettingsService> _settingsService = new();
    private readonly Mock<IBackupService> _backup = new();
    private readonly Mock<ILocalizationService> _localization = new();
    private readonly Mock<IAppRestart> _restart = new();

    public BackupRestoreViewModelTests()
    {
        Directory.CreateDirectory(_root);
        _settingsService.Setup(s => s.GetSettingsAsync()).ReturnsAsync(() => _settings);
        _backup.Setup(b => b.GetBackupHistoryAsync()).ReturnsAsync(Array.Empty<BackupEntity>());
        _backup.Setup(b => b.EstimateBackupSizeAsync()).ReturnsAsync(new BackupSizeEstimate());

        // Resource lookups come back as their keys (and arguments), so tests read which message the
        // page shows without depending on the English text.
        _localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => key);
        _localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"{key}: {string.Join(" ", args)}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private BackupRestoreViewModel CreateSut() =>
        new(_backup.Object, _settingsService.Object, _localization.Object, _restart.Object);

    [Fact]
    public async Task InitializeAsync_shows_the_saved_schedule()
    {
        _settings.BackupSchedule = new BackupScheduleConfig
        {
            Enabled = true,
            IntervalHours = 24,
            MaxBackupsToKeep = 9,
            DestinationPath = @"D:\AgentX Backups",
            EncryptionPassword = "s3cret",
        };
        var sut = CreateSut();

        await sut.InitializeAsync();

        sut.ScheduledBackupEnabled.Should().BeTrue();
        sut.ScheduledIntervalHours.Should().Be(24);
        sut.MaxBackupsToKeep.Should().Be(9);
        sut.ScheduledBackupDestination.Should().Be(@"D:\AgentX Backups");
        sut.ScheduledBackupUseEncryption.Should().BeTrue();
        sut.ScheduledBackupPassword.Should().Be("s3cret");
    }

    [Fact]
    public async Task InitializeAsync_clamps_hand_edited_values_the_page_cannot_show()
    {
        _settings.BackupSchedule = new BackupScheduleConfig { Enabled = true, IntervalHours = 0, MaxBackupsToKeep = -2 };
        var sut = CreateSut();

        await sut.InitializeAsync();

        sut.ScheduledIntervalHours.Should().Be(1);
        sut.MaxBackupsToKeep.Should().Be(0);
        sut.ScheduledBackupUseEncryption.Should().BeFalse();
    }

    [Fact]
    public async Task SaveSchedule_persists_the_schedule_and_starts_it_at_once()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        var destination = Path.Combine(_root, "scheduled");
        sut.ScheduledBackupEnabled = true;
        sut.ScheduledIntervalHours = 48;
        sut.MaxBackupsToKeep = 3;
        sut.ScheduledBackupDestination = "  " + destination + "  ";
        sut.ScheduledBackupUseEncryption = true;
        sut.ScheduledBackupPassword = "pw";

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        _settingsService.Verify(s => s.SaveSettingsAsync(_settings), Times.Once);
        _settings.BackupSchedule.Enabled.Should().BeTrue();
        _settings.BackupSchedule.IntervalHours.Should().Be(48);
        _settings.BackupSchedule.MaxBackupsToKeep.Should().Be(3);
        _settings.BackupSchedule.DestinationPath.Should().Be(destination);
        _settings.BackupSchedule.EncryptionPassword.Should().Be("pw");
        Directory.Exists(destination).Should().BeTrue("the folder is created when the schedule is saved");
        _backup.Verify(b => b.StartScheduledBackupsAsync(It.IsAny<CancellationToken>()), Times.Once);
        _backup.Verify(b => b.StopScheduledBackups(), Times.Never);
        sut.ScheduleOutcome.Should().Be(Outcome.Done("Backup_ScheduleSaved", "Backup_ScheduleSavedOn"));
    }

    [Fact]
    public async Task SaveSchedule_turned_off_persists_and_stops_the_running_schedule()
    {
        _settings.BackupSchedule = new BackupScheduleConfig { Enabled = true, IntervalHours = 24 };
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.ScheduledBackupEnabled = false;

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        _settings.BackupSchedule.Enabled.Should().BeFalse();
        _settingsService.Verify(s => s.SaveSettingsAsync(_settings), Times.Once);
        _backup.Verify(b => b.StopScheduledBackups(), Times.Once);
        _backup.Verify(b => b.StartScheduledBackupsAsync(It.IsAny<CancellationToken>()), Times.Never);
        sut.ScheduleOutcome.Should().Be(Outcome.Done("Backup_ScheduleSaved", "Backup_ScheduleSavedOff"));
    }

    [Fact]
    public async Task SaveSchedule_with_an_empty_folder_keeps_the_default_destination()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.ScheduledBackupEnabled = true;
        sut.ScheduledBackupDestination = "   ";

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        _settings.BackupSchedule.DestinationPath.Should().BeEmpty("BackupService then writes to the Agent-X data folder");
        _backup.Verify(b => b.StartScheduledBackupsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SaveSchedule_without_encryption_drops_a_typed_password()
    {
        _settings.BackupSchedule = new BackupScheduleConfig { Enabled = true, EncryptionPassword = "old" };
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.ScheduledBackupUseEncryption = false;

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        _settings.BackupSchedule.EncryptionPassword.Should().BeNull();
    }

    [Fact]
    public async Task SaveSchedule_with_encryption_but_no_password_saves_nothing()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.ScheduledBackupEnabled = true;
        sut.ScheduledBackupUseEncryption = true;
        sut.ScheduledBackupPassword = " ";

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        sut.ScheduleOutcome.Should().Be(Outcome.Failed("Backup_SchedulePasswordRequired"));
        _settingsService.Verify(s => s.SaveSettingsAsync(It.IsAny<AppSettings>()), Times.Never);
        _backup.Verify(b => b.StartScheduledBackupsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SaveSchedule_with_a_folder_that_cannot_be_created_saves_nothing()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        var file = Path.Combine(_root, "a-file");
        await File.WriteAllTextAsync(file, "x");
        sut.ScheduledBackupEnabled = true;
        sut.ScheduledBackupDestination = Path.Combine(file, "backups");

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        sut.ScheduleOutcome.Should().Be(Outcome.Failed("Backup_ScheduleFolderInvalid"));
        _settingsService.Verify(s => s.SaveSettingsAsync(It.IsAny<AppSettings>()), Times.Never);
        _backup.Verify(b => b.StartScheduledBackupsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SaveSchedule_rejected_by_the_settings_service_does_not_start_the_schedule()
    {
        _settingsService.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>()))
            .ThrowsAsync(new SettingsValidationException(new[]
            {
                new ValidationError("BackupSchedule.IntervalHours", "Backup interval must be between 1 and 720 hours. Got 0."),
            }));
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.ScheduledBackupEnabled = true;

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        sut.ScheduleOutcome.Should().Be(Outcome.Failed("Backup_ScheduleNotSaved"));
        _backup.Verify(b => b.StartScheduledBackupsAsync(It.IsAny<CancellationToken>()), Times.Never);
        _backup.Verify(b => b.StopScheduledBackups(), Times.Never);
    }

    [Fact]
    public async Task SaveSchedule_that_cannot_start_says_it_was_saved_but_not_applied()
    {
        _backup.Setup(b => b.StartScheduledBackupsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.ScheduledBackupEnabled = true;

        await sut.SaveScheduleCommand.ExecuteAsync(null);

        _settingsService.Verify(s => s.SaveSettingsAsync(_settings), Times.Once);
        sut.ScheduleOutcome.Should().Be(Outcome.Failed("Backup_ScheduleNotApplied"));
    }

    [Fact]
    public async Task SaveSchedule_is_offered_only_when_something_changed()
    {
        _settings.BackupSchedule = new BackupScheduleConfig { Enabled = true, IntervalHours = 24 };
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.SaveScheduleCommand.CanExecute(null).Should().BeFalse();

        sut.ScheduledBackupEnabled = false;
        sut.SaveScheduleCommand.CanExecute(null).Should().BeTrue();

        sut.ScheduledBackupEnabled = true;
        sut.SaveScheduleCommand.CanExecute(null).Should().BeFalse();

        sut.ScheduledIntervalHours = 48;
        await sut.SaveScheduleCommand.ExecuteAsync(null);
        sut.SaveScheduleCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task A_schedule_that_cannot_be_read_is_not_shown_as_off()
    {
        _settingsService.Setup(s => s.GetSettingsAsync()).ThrowsAsync(new IOException("locked"));
        var sut = CreateSut();

        await sut.InitializeAsync();

        sut.HasSchedule.Should().BeFalse();
        sut.ScheduleOutcome.Should().Be(Outcome.Failed("Backup_ScheduleLoadFailed"));
    }

    // -- Create ---------------------------------------------------------------

    [Fact]
    public async Task CreateBackup_reports_the_size_and_the_files_left_out()
    {
        SetupCreate(new BackupResult { Success = true, SizeMB = 0.04, SkippedFiles = { "WebImports/a.md", "WebImports/b.md" } });
        var sut = CreateEnglish();
        sut.BackupDestination = Path.Combine(_root, "manual");
        sut.BackupNotes = "before the move";

        await sut.CreateBackupCommand.ExecuteAsync(null);

        sut.CreateOutcome.Should().Be(Outcome.Partly(
            $"Backup created: {FormatHelper.FormatBytes(41943)}",
            "These files could not be read and are not in it: WebImports/a.md, WebImports/b.md"));
        sut.BackupNotes.Should().BeEmpty("the note belongs to the backup just made");
    }

    [Fact]
    public async Task CreateBackup_that_fails_says_what_to_check_and_leaves_the_reason_to_the_log()
    {
        SetupCreate(new BackupResult { Success = false, ErrorMessage = "Access to the path is denied." });
        var sut = CreateEnglish();
        sut.BackupDestination = Path.Combine(_root, "manual");

        await sut.CreateBackupCommand.ExecuteAsync(null);

        sut.CreateOutcome!.IsFailure.Should().BeTrue();
        sut.CreateOutcome.Text.Should().StartWith("The backup was not created.").And.NotContain("denied");
    }

    [Fact]
    public async Task The_chosen_folder_is_still_there_when_the_page_opens_again()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.BackupDestination = @"D:\Backups";

        await sut.InitializeAsync();

        sut.BackupDestination.Should().Be(@"D:\Backups");
    }

    [Fact]
    public async Task Leaving_the_web_pages_out_takes_them_off_the_total()
    {
        _backup.Setup(b => b.EstimateBackupSizeAsync())
            .ReturnsAsync(new BackupSizeEstimate { DatabaseSizeMB = 2, DocumentsSizeMB = 3, TotalEstimatedMB = 5 });
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.TotalSize.Should().Be(FormatHelper.FormatBytes(5 * 1024 * 1024));

        sut.IncludeWebPages = false;

        sut.TotalSize.Should().Be(FormatHelper.FormatBytes(2 * 1024 * 1024));
    }

    // -- The list of backups --------------------------------------------------

    [Fact]
    public async Task A_listed_backup_shows_when_how_large_and_what_for_in_the_users_language()
    {
        var made = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc);
        _backup.Setup(b => b.GetBackupHistoryAsync()).ReturnsAsync(new[]
        {
            new BackupEntity { Id = 1, FileName = "a.agentxbak", BackupType = "manual", CreatedAt = made, SizeMB = 1.5, Notes = "vor dem Umzug" },
            new BackupEntity { Id = 2, FileName = "b.agentxbak", BackupType = "scheduled" },
            new BackupEntity { Id = 3, FileName = "c.agentxbak", BackupType = "imported" },
        });
        var german = ReswLocalization.For("de");
        var sut = new BackupRestoreViewModel(_backup.Object, _settingsService.Object, german, _restart.Object);

        await sut.InitializeAsync();

        var first = sut.Backups[0];
        (first.When, first.Size, first.Notes).Should().Be(
            (FormatHelper.DateAndTime(made), FormatHelper.FormatBytes(1536 * 1024), "vor dem Umzug"));
        sut.Backups.Select(backup => backup.Kind).Should().Equal(
            german.GetString("Backup_TypeManual"), german.GetString("Backup_TypeScheduled"), "imported");
    }

    [Fact]
    public async Task A_backup_whose_file_is_gone_is_marked()
    {
        // Every row said "Valid" in green, whatever had become of the file.
        var present = Path.Combine(_root, "here.agentxbak");
        await File.WriteAllTextAsync(present, "x");
        _backup.Setup(b => b.GetBackupHistoryAsync()).ReturnsAsync(new[]
        {
            new BackupEntity { Id = 1, FilePath = present, IsValid = true },
            new BackupEntity { Id = 2, FilePath = Path.Combine(_root, "gone.agentxbak"), IsValid = true },
        });
        var sut = CreateSut();

        await sut.InitializeAsync();

        sut.Backups.Select(backup => backup.IsMissing).Should().Equal(false, true);
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    public async Task DeleteBackup_asks_first_and_keeps_the_row_when_it_did_not_work(bool confirmed, bool works, int left)
    {
        var delete = _backup.Setup(b => b.DeleteBackupAsync(1));
        if (works) delete.Returns(Task.CompletedTask); else delete.ThrowsAsync(new IOException("in use"));
        var sut = CreateSut();
        ConfirmationRequest? asked = null;
        sut.ConfirmDestructiveActionAsync = request =>
        {
            asked = request;
            return Task.FromResult(confirmed);
        };
        var backup = new BackupHistoryItem { Id = 1, FileName = "a.agentxbak" };
        sut.Backups.Add(backup);

        await sut.DeleteBackupCommand.ExecuteAsync(backup);

        asked!.Message.Should().Contain("a.agentxbak");
        sut.Backups.Should().HaveCount(left);
        _backup.Verify(b => b.DeleteBackupAsync(1), Times.Exactly(confirmed ? 1 : 0));
        sut.RestoreOutcome.Should().Be(confirmed && !works ? Outcome.Failed("Backup_DeleteFailed") : null);
    }

    // -- Restore --------------------------------------------------------------

    [Fact]
    public async Task Restore_asks_before_it_replaces_anything()
    {
        SetupRestore(new RestoreResult { Success = true });
        var sut = CreateSut();
        sut.ConfirmDestructiveActionAsync = _ => Task.FromResult(false);
        sut.RestoreFilePath = "a.agentxbak";

        await sut.RestoreFileCommand.ExecuteAsync(null);

        VerifyRestored(Times.Never());
        sut.RestoreOutcome.Should().BeNull("nothing happened");
        sut.IsRestoring.Should().BeFalse();
    }

    [Fact]
    public async Task Restore_of_a_file_that_is_no_backup_says_so_without_asking()
    {
        SetupRestore(new RestoreResult { Success = true }, isValid: false);
        var sut = CreateSut();
        sut.ConfirmDestructiveActionAsync = _ => throw new InvalidOperationException("not to be asked");
        sut.RestoreFilePath = "a.agentxbak";

        await sut.RestoreFileCommand.ExecuteAsync(null);

        VerifyRestored(Times.Never());
        sut.RestoreOutcome.Should().Be(Outcome.Failed("Backup_InvalidFile"));
    }

    [Fact]
    public async Task Restore_asks_for_the_password_again_when_it_was_wrong()
    {
        SetupRestore(new RestoreResult { Success = true, RestoredDocumentCount = 12, RequiresRestart = true }, isEncrypted: true);
        _backup.Setup(b => b.RestoreFromBackupAsync(
                It.IsAny<string>(), "wrong", It.IsAny<IProgress<BackupProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RestoreResult { Problem = RestoreProblem.WrongPassword });
        var sut = CreateSut();
        sut.ConfirmDestructiveActionAsync = _ => Task.FromResult(true);
        var problems = new List<string?>();
        sut.AskForPasswordAsync = problem =>
        {
            problems.Add(problem);
            return Task.FromResult<string?>(problem is null ? "wrong" : "right");
        };

        await sut.RestoreBackupCommand.ExecuteAsync(new BackupHistoryItem { FilePath = "a.agentxbak" });

        problems.Should().Equal(null, "Backup_WrongPassword");
        sut.RestoreOutcome.Should().Be(
            Outcome.Partly("Backup_RestoreCompletedRestart", "Backup_RestoreSummary: 0 12 0"));
    }

    [Fact]
    public async Task A_restored_backup_offers_the_restart_it_needs()
    {
        SetupRestore(new RestoreResult { Success = true });
        var sut = CreateSut();
        sut.ConfirmDestructiveActionAsync = _ => Task.FromResult(true);
        sut.RestoreFilePath = "a.agentxbak";
        sut.IsRestartNeeded.Should().BeFalse();

        await sut.RestoreFileCommand.ExecuteAsync(null);
        await sut.RestartCommand.ExecuteAsync(null);

        sut.IsRestartNeeded.Should().BeTrue();
        _restart.Verify(restart => restart.RestartAsync(), Times.Once);
    }

    [Fact]
    public async Task A_restart_waits_until_a_second_restore_has_ended()
    {
        SetupRestore(new RestoreResult { Success = true });
        var sut = CreateSut();
        bool? canRestart = null;
        sut.ConfirmDestructiveActionAsync = _ =>
        {
            canRestart = sut.RestartCommand.CanExecute(null);
            return Task.FromResult(true);
        };
        sut.RestoreFilePath = "a.agentxbak";

        await sut.RestoreFileCommand.ExecuteAsync(null);

        canRestart.Should().BeFalse();
        sut.RestartCommand.CanExecute(null).Should().BeTrue();
    }

    [Theory]
    [InlineData(RestoreProblem.NotABackup, "Backup_InvalidFile")]
    [InlineData(RestoreProblem.MadeElsewhere, "Backup_MadeElsewhere")]
    [InlineData(RestoreProblem.DatabaseInUse, "Backup_DatabaseInUse")]
    [InlineData(RestoreProblem.PreviousDatabaseNotPutBack, @"Backup_PreviousKept: C:\kept.db")]
    [InlineData(RestoreProblem.Other, "Backup_RestoreFailed")]
    public async Task Restore_that_fails_says_what_to_do_in_the_users_language(RestoreProblem problem, string expected)
    {
        SetupRestore(new RestoreResult { Problem = problem, ErrorMessage = "raw", PreviousDatabasePath = @"C:\kept.db" });
        var sut = CreateSut();
        sut.ConfirmDestructiveActionAsync = _ => Task.FromResult(true);
        sut.RestoreFilePath = "a.agentxbak";

        await sut.RestoreFileCommand.ExecuteAsync(null);

        sut.RestoreOutcome.Should().Be(Outcome.Failed(expected));
        sut.IsRestartNeeded.Should().BeFalse();
    }

    private BackupRestoreViewModel CreateEnglish() =>
        new(_backup.Object, _settingsService.Object, ReswLocalization.For(), _restart.Object);

    private void SetupCreate(BackupResult result) =>
        _backup.Setup(b => b.CreateBackupAsync(
                It.IsAny<BackupOptions>(), It.IsAny<IProgress<BackupProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private void SetupRestore(RestoreResult result, bool isValid = true, bool isEncrypted = false)
    {
        _backup.Setup(b => b.ValidateBackupAsync(It.IsAny<string>())).ReturnsAsync(isValid);
        _backup.Setup(b => b.IsEncryptedBackupAsync(It.IsAny<string>())).ReturnsAsync(isEncrypted);
        _backup.Setup(b => b.RestoreFromBackupAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IProgress<BackupProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
    }

    private void VerifyRestored(Times times) =>
        _backup.Verify(b => b.RestoreFromBackupAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IProgress<BackupProgress>>(), It.IsAny<CancellationToken>()), times);
}
