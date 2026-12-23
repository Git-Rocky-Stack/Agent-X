using System.ComponentModel;
using AgentX.App.Services;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.OAuth;
using AgentX.Core.Services.Plugins.Calendar.Models;
using AgentX.Core.Services.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// What the Calendar and Email pages have in common: the Google and Microsoft accounts, the
/// schedule, saving, and a sync on request. A page adds its own settings and its own service.
/// </summary>
public abstract partial class ConnectorSettingsViewModel : ObservableObject
{
    private readonly int _defaultIntervalIndex;

    protected ConnectorSettingsViewModel(
        ISettingsService settingsService,
        IOAuthService oauthService,
        IBuiltinConnectorLifecycleService connectorLifecycle,
        ILogger logger,
        ILocalizationService localization,
        int defaultIntervalMinutes)
    {
        SettingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        OAuth = oauthService ?? throw new ArgumentNullException(nameof(oauthService));
        Lifecycle = connectorLifecycle ?? throw new ArgumentNullException(nameof(connectorLifecycle));
        Log = (logger ?? throw new ArgumentNullException(nameof(logger))).ForContext(GetType());
        Localization = localization ?? throw new ArgumentNullException(nameof(localization));

        _defaultIntervalIndex = SyncIntervalOptions.IndexOf(defaultIntervalMinutes);
        _syncIntervalMinutes = defaultIntervalMinutes;
        _syncIntervalIndex = _defaultIntervalIndex;

        var notConnected = DescribeConnection(null, Localization).StatusText;
        _googleStatusText = notConnected;
        _microsoftStatusText = notConnected;
        _lastSyncTime = Localization.GetString("Connector_NotSyncedYet");
        _nextSyncTime = Localization.GetString("Connector_ScheduleOff");
    }

    protected ISettingsService SettingsService { get; }

    protected IOAuthService OAuth { get; }

    protected IBuiltinConnectorLifecycleService Lifecycle { get; }

    protected ILogger Log { get; }

    protected ILocalizationService Localization { get; }

    // -- What a page adds -------------------------------------------------------

    /// <summary>The access asked of Google when connecting.</summary>
    protected abstract string GoogleScopes { get; }

    /// <summary>
    /// The access asked of Microsoft when connecting. It must contain offline_access: without it
    /// Microsoft issues no refresh token, and the connector loses access when the first access
    /// token expires.
    /// </summary>
    protected abstract string MicrosoftScopes { get; }

    /// <summary>What the last sync since Agent-X started did, if there was one.</summary>
    protected abstract SyncResult? LastSyncResult { get; }

    /// <summary>Shows the saved settings.</summary>
    protected abstract void Show(AppSettings settings);

    /// <summary>What Save would store, in a form that can be compared.</summary>
    protected abstract object CurrentChoices { get; }

    /// <summary>Stores what the page shows and lets the connector pick it up.</summary>
    protected abstract Task PersistAsync();

    protected abstract Task<SyncResult> SyncAsync();

    /// <summary>Reads what depends on the connected accounts, once at the start and after connecting one.</summary>
    protected virtual Task LoadFromAccountsAsync() => Task.CompletedTask;

    // -- Accounts ---------------------------------------------------------------

    [ObservableProperty] private bool _isGoogleConnected;
    [ObservableProperty] private bool _isMicrosoftConnected;
    [ObservableProperty] private string _googleStatusText;
    [ObservableProperty] private string _microsoftStatusText;

    /// <summary>Why connecting or disconnecting did not work. A connection that did shows at its account.</summary>
    [ObservableProperty] private Outcome? _accountOutcome;

    // -- Sync -------------------------------------------------------------------

    [ObservableProperty] private bool _isSyncing;
    [ObservableProperty] private string _syncStatusText = string.Empty;
    [ObservableProperty] private string _lastSyncTime;
    [ObservableProperty] private string _nextSyncTime;

    /// <summary>Why the page could not be loaded or the sync did not run. What a sync did is in <see cref="SyncStatusText"/>.</summary>
    [ObservableProperty] private Outcome? _syncOutcome;

    // -- Settings ---------------------------------------------------------------

    /// <summary>Whether the connector syncs on its schedule.</summary>
    [ObservableProperty] private bool _isSyncEnabled;

    [ObservableProperty] private int _syncIntervalMinutes;

    /// <summary>Position of the interval in <see cref="SyncIntervalOptions"/>.</summary>
    [ObservableProperty] private int _syncIntervalIndex;

    [ObservableProperty] private Outcome? _saveOutcome;

    public List<int> SyncIntervalOptions { get; } = [5, 10, 15, 30, 60];

    /// <summary>True while an account, a save or a sync is being worked on.</summary>
    [ObservableProperty] private bool _isLoading;

    public async Task InitializeAsync()
    {
        IsLoading = true;
        SyncOutcome = null;

        try
        {
            Show(await SettingsService.GetSettingsAsync());
            MarkSaved();

            SyncIntervalIndex = SyncIntervalOptions.IndexOf(SyncIntervalMinutes);
            if (SyncIntervalIndex < 0)
                SyncIntervalIndex = _defaultIntervalIndex;

            UpdateNextSyncTime();
            if (LastSyncResult is { } last)
                ShowSyncResult(last);

            await CheckConnectionStatusAsync();
            await LoadFromAccountsAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The connector settings could not be loaded");
            SyncOutcome = Outcome.Failed(Localization.GetString("Connector_LoadFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private Task ConnectGoogleAsync() =>
        ConnectAsync("google", GoogleScopes, () => Localization.GetString("OAuthApp_GoogleNotSetUp"));

    [RelayCommand]
    private Task ConnectMicrosoftAsync() =>
        ConnectAsync("microsoft", MicrosoftScopes, () => Localization.GetString("OAuthApp_MicrosoftNotSetUp"));

    private async Task ConnectAsync(string provider, string scopes, Func<string> notSetUp)
    {
        IsLoading = true;
        AccountOutcome = null;

        try
        {
            Log.Information("Connecting the {Provider} account", provider);
            await OAuth.AuthorizeAsync(provider, scopes: scopes);
            await CheckConnectionStatusAsync();
            await LoadFromAccountsAsync();
            Log.Information("The {Provider} account is connected", provider);
        }
        catch (OperationCanceledException)
        {
            // The browser was closed, or nobody signed in within the time allowed.
            Log.Warning("No sign-in arrived for the {Provider} account", provider);
            AccountOutcome = Outcome.Stopped(Localization.GetString("Connector_NoSignIn"));
        }
        catch (OAuthProviderNotConfiguredException ex)
        {
            Log.Warning(ex, "The {Provider} sign-in is not set up", provider);
            AccountOutcome = Outcome.Failed(notSetUp());
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The {Provider} account could not be connected", provider);
            AccountOutcome = Outcome.Failed(Localization.GetString("Connector_ConnectFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private Task DisconnectGoogleAsync() => DisconnectAsync("google");

    [RelayCommand]
    private Task DisconnectMicrosoftAsync() => DisconnectAsync("microsoft");

    private async Task DisconnectAsync(string provider)
    {
        IsLoading = true;
        AccountOutcome = null;

        try
        {
            await OAuth.RevokeAsync(provider);
            await CheckConnectionStatusAsync();
            Log.Information("The {Provider} account is disconnected", provider);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The {Provider} account could not be disconnected", provider);
            AccountOutcome = Outcome.Failed(Localization.GetString("Connector_DisconnectFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>What <see cref="CurrentChoices"/> was when it was last read or stored; null before that.</summary>
    private object? _savedChoices;

    private bool HasChanges => _savedChoices is not null && !CurrentChoices.Equals(_savedChoices);

    private void MarkSaved()
    {
        _savedChoices = CurrentChoices;
        SaveSettingsCommand.NotifyCanExecuteChanged();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName != nameof(SaveOutcome))
        {
            OnChoiceChanged();
        }
    }

    /// <summary>Save is live while there is something to save, and what the last save said is over then.</summary>
    protected void OnChoiceChanged()
    {
        if (SaveOutcome is { IsDone: true } && HasChanges)
        {
            SaveOutcome = null;
        }

        SaveSettingsCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(HasChanges))]
    private async Task SaveSettingsAsync()
    {
        IsLoading = true;
        SaveOutcome = null;

        try
        {
            await PersistAsync();
            MarkSaved();
            Log.Information("The connector settings are saved");
            SaveOutcome = Outcome.Done(Localization.GetString("Connector_Saved"));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The connector settings could not be saved");
            SaveOutcome = Outcome.Failed(Localization.GetString("Connector_SaveFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        if (IsSyncing)
            return;

        var shownBefore = SyncStatusText;
        IsSyncing = true;
        IsLoading = true;
        SyncOutcome = null;
        SyncStatusText = Localization.GetString("Connector_Syncing");

        try
        {
            // The sync reads what is stored, so what the page shows is stored first. The schedule
            // stays as it was set: one sync by hand does not ask for more of them.
            await PersistAsync();
            MarkSaved();

            var result = await SyncAsync();
            ShowSyncResult(result);
            Log.Information(
                "Manual sync completed. Added={Added} Updated={Updated} Skipped={Skipped} Failed={Failed}",
                result.ItemsAdded, result.ItemsUpdated, result.ItemsSkipped, result.ItemsFailed);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The manual sync failed");
            // The display keeps what the last finished sync did.
            SyncStatusText = shownBefore;
            SyncOutcome = Outcome.Failed(Localization.GetString("Connector_SyncFailed"));
        }
        finally
        {
            IsSyncing = false;
            IsLoading = false;
        }
    }

    private async Task CheckConnectionStatusAsync()
    {
        (IsGoogleConnected, GoogleStatusText) =
            DescribeConnection(await OAuth.GetCredentialAsync("google"), Localization);
        (IsMicrosoftConnected, MicrosoftStatusText) =
            DescribeConnection(await OAuth.GetCredentialAsync("microsoft"), Localization);
    }

    /// <summary>
    /// A stored credential without a refresh token stops working when its access token
    /// expires, so it is reported as needing a reconnect (the Connect button stays offered)
    /// rather than as connected.
    /// </summary>
    internal static (bool IsConnected, string StatusText) DescribeConnection(
        OAuthCredential? credential, ILocalizationService localization) =>
        credential switch
        {
            null => (false, localization.GetString("Connector_StatusNotConnected")),
            { RequiresReauthorization: true } => (false, localization.GetString("Connector_StatusReconnectRequired")),
            _ => (true, localization.GetString("Connector_StatusConnected")),
        };

    partial void OnIsSyncEnabledChanged(bool value) => UpdateNextSyncTime();

    partial void OnSyncIntervalMinutesChanged(int value) => UpdateNextSyncTime();

    partial void OnSyncIntervalIndexChanged(int value)
    {
        if (value >= 0 && value < SyncIntervalOptions.Count)
            SyncIntervalMinutes = SyncIntervalOptions[value];
    }

    private void UpdateNextSyncTime() =>
        NextSyncTime = IsSyncEnabled
            ? Localization.GetString("Connector_EveryMinutes", SyncIntervalMinutes)
            : Localization.GetString("Connector_ScheduleOff");

    private void ShowSyncResult(SyncResult result)
    {
        LastSyncTime = FormatHelper.DateAndTime(result.CompletedAt == default ? DateTime.UtcNow : result.CompletedAt);
        SyncStatusText = Localization.GetString(
            "Connector_SyncResult", result.ItemsAdded, result.ItemsUpdated, result.ItemsSkipped, result.ItemsFailed);
    }
}
