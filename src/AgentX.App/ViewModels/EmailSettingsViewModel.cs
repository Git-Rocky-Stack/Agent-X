using System.Collections.ObjectModel;
using AgentX.App.Services;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.OAuth;
using AgentX.Core.Services.Plugins.Calendar.Models;
using AgentX.Core.Services.Plugins.Email;
using AgentX.Core.Services.Plugins.Email.Models;
using AgentX.Core.Services.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>The Email page: which mail is brought into the vault, and from which folders.</summary>
public sealed partial class EmailSettingsViewModel : ConnectorSettingsViewModel
{
    private readonly IEmailService _emailService;

    public EmailSettingsViewModel(
        ISettingsService settingsService,
        IOAuthService oauthService,
        IEmailService emailService,
        IBuiltinConnectorLifecycleService connectorLifecycle,
        ILogger logger,
        ILocalizationService localization)
        : base(settingsService, oauthService, connectorLifecycle, logger, localization, defaultIntervalMinutes: 10)
    {
        _emailService = emailService ?? throw new ArgumentNullException(nameof(emailService));

        Folders.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFolders));
            OnPropertyChanged(nameof(ShowNoFoldersHint));
            OnPropertyChanged(nameof(IsFolderSelectionEmpty));
        };
    }

    [ObservableProperty] private int _maxMessagesPerSync = 50;
    [ObservableProperty] private int _syncDaysBack = 30;
    [ObservableProperty] private bool _includeAttachmentNames = true;

    /// <summary>A product name, the same in every language.</summary>
    public override string GoogleAccountName => "Gmail";

    public override string MicrosoftAccountName => Localization.GetString("EmailSet_AccountOutlook");

    protected override string GoogleScopes =>
        "https://www.googleapis.com/auth/gmail.readonly https://www.googleapis.com/auth/userinfo.profile";

    protected override string MicrosoftScopes => "offline_access Mail.Read User.Read";

    protected override SyncResult? LastSyncResult => _emailService.LastSyncResult;

    /// <summary>
    /// The mail folders of the connected accounts, and whether each is synced. The selection is
    /// saved per folder id and applies to every account with that id: Gmail and Outlook both
    /// report their inbox as <see cref="IEmailProvider.InboxFolderId"/>, so one entry stands for
    /// both inboxes.
    /// </summary>
    public ObservableCollection<EmailFolderSelectionItem> Folders { get; } = new();

    [ObservableProperty]
    private bool _isLoadingFolders;

    /// <summary>Why the folders could not be read; the list then shows the ones read before.</summary>
    [ObservableProperty]
    private Outcome? _folderOutcome;

    /// <summary>True when the connected accounts reported at least one folder.</summary>
    public bool HasFolders => Folders.Count > 0;

    /// <summary>
    /// True when there is no folder to show and none is being read, so the page can say how to
    /// get some without flashing that hint while the list loads.
    /// </summary>
    public bool ShowNoFoldersHint => !HasFolders && !IsLoadingFolders;

    /// <summary>True when folders are listed but none is selected, so a sync would read no mail.</summary>
    public bool IsFolderSelectionEmpty => Folders.Count > 0 && !Folders.Any(folder => folder.IsSelected);

    protected override void Show(AppSettings settings)
    {
        IsSyncEnabled = settings.EmailConnector.EnableEmailSync;
        SyncIntervalMinutes = settings.EmailConnector.SyncIntervalMinutes;
        MaxMessagesPerSync = settings.EmailConnector.MessagesPerSync;
        SyncDaysBack = settings.EmailConnector.DaysBackToSync;
        IncludeAttachmentNames = settings.EmailConnector.IncludeAttachmentMetadata;
    }

    protected override object CurrentChoices =>
        (IsSyncEnabled, SyncIntervalMinutes, MaxMessagesPerSync, SyncDaysBack, IncludeAttachmentNames,
            string.Join('\n', Folders.Where(folder => folder.IsSelected != folder.WasSelected).Select(folder => folder.Id)));

    protected override Task LoadFromAccountsAsync() => RefreshFoldersAsync();

    protected override Task<SyncResult> SyncAsync() => _emailService.SyncMessagesAsync();

    /// <summary>
    /// Lists the folders of the connected accounts. A folder already on the page keeps its check,
    /// even when that change is not saved yet; a folder new to the page shows its saved setting.
    /// When the accounts cannot be read the list stays as it was.
    /// </summary>
    [RelayCommand]
    private async Task RefreshFoldersAsync()
    {
        IsLoadingFolders = true;
        FolderOutcome = null;

        try
        {
            var syncSettings = await _emailService.GetSyncSettingsAsync();
            var folders = await _emailService.ListAvailableFoldersAsync();
            ApplyFolders(folders ?? [], syncSettings.EnabledFolders);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The mail folders could not be listed");
            FolderOutcome = Outcome.Failed(Localization.GetString("EmailSet_FoldersFailed"));
        }
        finally
        {
            IsLoadingFolders = false;
        }
    }

    // -- Private helpers ---------------------------------------------------------

    /// <summary>
    /// Replaces the folder list with <paramref name="folders"/>: one entry per folder id, the
    /// inbox first and the rest by name.
    /// </summary>
    private void ApplyFolders(IReadOnlyList<EmailFolderInfo> folders, IReadOnlyDictionary<string, bool> savedSelection)
    {
        var shownSelection = Folders.ToDictionary(folder => folder.Id, folder => folder.IsSelected, StringComparer.Ordinal);

        var items = folders
            .Where(folder => !string.IsNullOrWhiteSpace(folder.Id))
            .GroupBy(folder => folder.Id, StringComparer.Ordinal)
            .Select(reports =>
            {
                var wasSelected = savedSelection.TryGetValue(reports.Key, out var saved) && saved;
                var isSelected = shownSelection.TryGetValue(reports.Key, out var shown) ? shown : wasSelected;
                return new EmailFolderSelectionItem(
                    reports.Key, ReadableName(reports), AccountNames(reports), isSelected, OnFolderSelectionChanged)
                {
                    WasSelected = wasSelected,
                };
            })
            .OrderBy(item => item.Id == IEmailProvider.InboxFolderId ? 0 : 1)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        Folders.Clear();
        foreach (var item in items)
            Folders.Add(item);
    }

    private void OnFolderSelectionChanged() => OnPropertyChanged(nameof(IsFolderSelectionEmpty));

    /// <summary>
    /// The folder's name, preferring one that is not all capitals: Gmail names its system labels
    /// by their ids ("INBOX"), while Outlook reports "Inbox" for the same shared entry.
    /// </summary>
    private static string ReadableName(IEnumerable<EmailFolderInfo> reports)
    {
        var names = reports.Select(folder => string.IsNullOrWhiteSpace(folder.Name) ? folder.Id : folder.Name).ToList();
        return names.FirstOrDefault(name => name.Any(char.IsLower)) ?? names[0];
    }

    /// <summary>The accounts that report a folder, by product name ("Gmail", "Outlook").</summary>
    private static string AccountNames(IEnumerable<EmailFolderInfo> reports) =>
        string.Join(", ", reports
            .Select(folder => folder.SourceProvider switch
            {
                "google" => "Gmail",
                "microsoft" => "Outlook",
                var other => other,
            })
            .Distinct(StringComparer.Ordinal));

    protected override async Task PersistAsync()
    {
        var settings = await SettingsService.GetSettingsAsync();

        settings.EmailConnector.EnableEmailSync = IsSyncEnabled;
        settings.EmailConnector.SyncIntervalMinutes = SyncIntervalMinutes;
        settings.EmailConnector.MessagesPerSync = MaxMessagesPerSync;
        settings.EmailConnector.DaysBackToSync = SyncDaysBack;
        settings.EmailConnector.IncludeAttachmentMetadata = IncludeAttachmentNames;

        await SettingsService.SaveSettingsAsync(settings);

        var syncSettings = await _emailService.GetSyncSettingsAsync();
        syncSettings.SyncIntervalMinutes = SyncIntervalMinutes;
        syncSettings.MaxMessagesPerSync = MaxMessagesPerSync;
        syncSettings.SyncDaysBack = SyncDaysBack;
        syncSettings.IncludeAttachmentNames = IncludeAttachmentNames;

        if (Folders.Count > 0)
        {
            // Each listed folder is saved as checked, an empty selection included (the page warns
            // about it). A folder not listed now, such as one of an account that could not be
            // reached, keeps its saved setting.
            foreach (var folder in Folders)
            {
                syncSettings.EnabledFolders[folder.Id] = folder.IsSelected;
                folder.WasSelected = folder.IsSelected;
            }
        }
        else if (!syncSettings.EnabledFolders.Any(kv => kv.Value))
        {
            // No folders to choose from yet: the inbox, as by default.
            syncSettings.EnabledFolders[IEmailProvider.InboxFolderId] = true;
        }

        await _emailService.UpdateSyncSettingsAsync(syncSettings);
        await Lifecycle.RefreshAsync();
    }

    partial void OnIsLoadingFoldersChanged(bool value) => OnPropertyChanged(nameof(ShowNoFoldersHint));
}

/// <summary>
/// One mail folder on the Email settings page: its id, a readable name, the accounts that have
/// it, and whether it is synced.
/// </summary>
public sealed partial class EmailFolderSelectionItem : ObservableObject
{
    private readonly Action _selectionChanged;

    public EmailFolderSelectionItem(string id, string name, string accounts, bool isSelected, Action selectionChanged)
    {
        Id = id;
        Name = name;
        Accounts = accounts;
        _isSelected = isSelected;
        _selectionChanged = selectionChanged;
    }

    /// <summary>The folder id the sync settings are keyed by.</summary>
    public string Id { get; }

    public string Name { get; }

    /// <summary>The accounts that have this folder, such as "Gmail" or "Gmail, Outlook".</summary>
    public string Accounts { get; }

    [ObservableProperty] private bool _isSelected;

    /// <summary>The stored choice, which Save replaces with <see cref="IsSelected"/>.</summary>
    public bool WasSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => _selectionChanged();
}
