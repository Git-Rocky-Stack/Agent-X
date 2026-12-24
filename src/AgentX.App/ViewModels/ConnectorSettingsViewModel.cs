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

        Credentials = new OAuthAppCredentialsViewModel(settingsService, oauthService, localization, logger);
        Credentials.PropertyChanged += OnCredentialsChanged;

        (_googleStatus, _googleStatusText) = Describe(AccountState.NotConnected, isSetUp: false, isSigningIn: false);
        (_microsoftStatus, _microsoftStatusText) = (_googleStatus, _googleStatusText);
        _lastSyncTime = Localization.GetString("Connector_NotSyncedYet");
        _nextSyncTime = Localization.GetString("Connector_ScheduleOff");
    }

    protected ISettingsService SettingsService { get; }

    protected IOAuthService OAuth { get; }

    protected IBuiltinConnectorLifecycleService Lifecycle { get; }

    protected ILogger Log { get; }

    protected ILocalizationService Localization { get; }

    // -- What a page adds -------------------------------------------------------

    /// <summary>What the page calls its Google account: Gmail, or Google Calendar.</summary>
    public abstract string GoogleAccountName { get; }

    /// <summary>What the page calls its Microsoft account.</summary>
    public abstract string MicrosoftAccountName { get; }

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

    private enum AccountState
    {
        NotConnected,

        /// <summary>
        /// A stored sign-in that cannot be renewed or read: it stops working when its access token
        /// expires, so Connect stays offered.
        /// </summary>
        NeedsReconnect,

        Connected,
    }

    private AccountState _googleState;
    private AccountState _microsoftState;

    /// <summary>The provider whose sign-in is open in the browser, if one is.</summary>
    private string? _signingInto;

    /// <summary>The user's own Google and Microsoft apps, through which an account signs in.</summary>
    public OAuthAppCredentialsViewModel Credentials { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccount))]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    private bool _isGoogleConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccount))]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    private bool _isMicrosoftConnected;

    /// <summary>Lamp word of the account.</summary>
    [ObservableProperty] private string _googleStatus;
    [ObservableProperty] private string _microsoftStatus;

    [ObservableProperty] private string _googleStatusText;
    [ObservableProperty] private string _microsoftStatusText;

    /// <summary>Why connecting or disconnecting did not work. A connection that did shows at its account.</summary>
    [ObservableProperty] private Outcome? _accountOutcome;

    public bool HasAccount => IsGoogleConnected || IsMicrosoftConnected;

    /// <summary>Asks before an account is disconnected. The page shows the dialog.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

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
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectGoogleCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConnectMicrosoftCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectGoogleCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectMicrosoftCommand))]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    private bool _isLoading;

    private bool IsIdle => !IsLoading;

    private bool CanConnectGoogle => IsIdle && Credentials.IsGoogleSetUp;

    private bool CanConnectMicrosoft => IsIdle && Credentials.IsMicrosoftSetUp;

    private bool CanSync => IsIdle && HasAccount;

    public async Task InitializeAsync()
    {
        IsLoading = true;
        SyncOutcome = null;

        try
        {
            // The page stays open behind the others, so a choice that is not saved yet is kept.
            if (!HasChanges)
            {
                Show(await SettingsService.GetSettingsAsync());

                SyncIntervalIndex = SyncIntervalOptions.IndexOf(SyncIntervalMinutes);
                if (SyncIntervalIndex < 0)
                    SyncIntervalIndex = _defaultIntervalIndex;

                MarkSaved();
            }

            UpdateNextSyncTime();
            if (LastSyncResult is { } last)
                ShowSyncResult(last);

            await Credentials.LoadAsync();
            await ReadAccountsAsync();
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

    [RelayCommand(CanExecute = nameof(CanConnectGoogle), IncludeCancelCommand = true)]
    private Task ConnectGoogleAsync(CancellationToken cancellationToken) =>
        ConnectAsync(
            OAuthProviderRegistry.ProviderIdGoogle, GoogleScopes, Localization.GetString("OAuthApp_GoogleNotSetUp"), cancellationToken);

    [RelayCommand(CanExecute = nameof(CanConnectMicrosoft), IncludeCancelCommand = true)]
    private Task ConnectMicrosoftAsync(CancellationToken cancellationToken) =>
        ConnectAsync(
            OAuthProviderRegistry.ProviderIdMicrosoft, MicrosoftScopes, Localization.GetString("OAuthApp_MicrosoftNotSetUp"), cancellationToken);

    private async Task ConnectAsync(string provider, string scopes, string notSetUp, CancellationToken cancellationToken)
    {
        IsLoading = true;
        AccountOutcome = null;
        _signingInto = provider;
        ShowAccounts();

        try
        {
            AccountOutcome = await SignInAsync(provider, scopes, notSetUp, cancellationToken);
            _signingInto = null;

            await ReadAccountsAsync();
            await LoadFromAccountsAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Signs in through the browser. Null when the account is connected or the user stopped waiting.</summary>
    private async Task<Outcome?> SignInAsync(
        string provider, string scopes, string notSetUp, CancellationToken cancellationToken)
    {
        try
        {
            Log.Information("Connecting the {Provider} account", provider);
            await OAuth.AuthorizeAsync(provider, scopes: scopes, cancellationToken: cancellationToken);
            Log.Information("The {Provider} account is connected", provider);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Log.Information("The sign-in for the {Provider} account was stopped", provider);
            return null;
        }
        catch (OperationCanceledException)
        {
            // The browser was closed, or nobody signed in within the time allowed.
            Log.Warning("No sign-in arrived for the {Provider} account", provider);
            return Outcome.Stopped(Localization.GetString("Connector_NoSignIn"));
        }
        catch (OAuthProviderNotConfiguredException ex)
        {
            Log.Warning(ex, "The {Provider} sign-in is not set up", provider);
            return Outcome.Failed(notSetUp);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The {Provider} account could not be connected", provider);
            return Outcome.Failed(Localization.GetString("Connector_ConnectFailed"));
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task DisconnectGoogleAsync() => DisconnectAsync(OAuthProviderRegistry.ProviderIdGoogle, GoogleAccountName);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task DisconnectMicrosoftAsync() => DisconnectAsync(OAuthProviderRegistry.ProviderIdMicrosoft, MicrosoftAccountName);

    private async Task DisconnectAsync(string provider, string accountName)
    {
        var request = new ConfirmationRequest(
            Localization.GetString("Connector_DisconnectConfirmTitle", accountName),
            Localization.GetString("Connector_DisconnectConfirmMessage"),
            Localization.GetString("Connector_DisconnectConfirmButton"),
            Localization.GetString("Connector_DisconnectCancelButton"));
        if (!await request.IsConfirmedByAsync(ConfirmDestructiveActionAsync))
        {
            return;
        }

        IsLoading = true;
        AccountOutcome = null;

        try
        {
            await OAuth.RevokeAsync(provider);
            Log.Information("The {Provider} account is disconnected", provider);

            await ReadAccountsAsync();
            await LoadFromAccountsAsync();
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

    [RelayCommand(CanExecute = nameof(CanSync))]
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

    private async Task ReadAccountsAsync()
    {
        _googleState = await ReadStateAsync(OAuthProviderRegistry.ProviderIdGoogle);
        _microsoftState = await ReadStateAsync(OAuthProviderRegistry.ProviderIdMicrosoft);
        ShowAccounts();
    }

    private async Task<AccountState> ReadStateAsync(string provider)
    {
        try
        {
            return await OAuth.GetCredentialAsync(provider) switch
            {
                null => AccountState.NotConnected,
                { RequiresReauthorization: true } => AccountState.NeedsReconnect,
                _ => AccountState.Connected,
            };
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The stored {Provider} sign-in cannot be read", provider);
            return AccountState.NeedsReconnect;
        }
    }

    private void ShowAccounts()
    {
        IsGoogleConnected = _googleState == AccountState.Connected;
        (GoogleStatus, GoogleStatusText) = Describe(
            _googleState, Credentials.IsGoogleSetUp, _signingInto == OAuthProviderRegistry.ProviderIdGoogle);

        IsMicrosoftConnected = _microsoftState == AccountState.Connected;
        (MicrosoftStatus, MicrosoftStatusText) = Describe(
            _microsoftState, Credentials.IsMicrosoftSetUp, _signingInto == OAuthProviderRegistry.ProviderIdMicrosoft);
    }

    /// <summary>The lamp word of an account and what is written beside the lamp: what it waits for, or that it works.</summary>
    private (string Status, string Text) Describe(AccountState state, bool isSetUp, bool isSigningIn) => state switch
    {
        _ when isSigningIn => ("awaiting", Localization.GetString("Connector_StatusSigningIn")),
        AccountState.Connected => ("connected", Localization.GetString("Connector_StatusConnected")),
        _ when !isSetUp => ("idle", Localization.GetString("Connector_StatusNotSetUp")),
        AccountState.NeedsReconnect => ("warning", Localization.GetString("Connector_StatusReconnectRequired")),
        _ => ("idle", Localization.GetString("Connector_StatusNotConnected")),
    };

    private void OnCredentialsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OAuthAppCredentialsViewModel.IsGoogleSetUp)
            or nameof(OAuthAppCredentialsViewModel.IsMicrosoftSetUp))
        {
            ShowAccounts();
            ConnectGoogleCommand.NotifyCanExecuteChanged();
            ConnectMicrosoftCommand.NotifyCanExecuteChanged();
        }
    }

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
