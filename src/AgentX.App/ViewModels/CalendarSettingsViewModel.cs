using AgentX.App.Services;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.OAuth;
using AgentX.Core.Services.Plugins.Calendar;
using AgentX.Core.Services.Plugins.Calendar.Models;
using AgentX.Core.Services.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>The Calendar page: which events are brought into the vault, and how much of each.</summary>
public sealed partial class CalendarSettingsViewModel : ConnectorSettingsViewModel
{
    private readonly ICalendarService _calendarService;

    public CalendarSettingsViewModel(
        ISettingsService settingsService,
        IOAuthService oauthService,
        ICalendarService calendarService,
        IBuiltinConnectorLifecycleService connectorLifecycle,
        ILogger logger,
        ILocalizationService localization)
        : base(settingsService, oauthService, connectorLifecycle, logger, localization, defaultIntervalMinutes: 15)
    {
        _calendarService = calendarService ?? throw new ArgumentNullException(nameof(calendarService));
    }

    [ObservableProperty] private int _daysPastToSync = 90;
    [ObservableProperty] private int _daysFutureToSync = 30;
    [ObservableProperty] private bool _includeAttendeeDetails = true;
    [ObservableProperty] private bool _includeDescriptions = true;

    public override string GoogleAccountName => Localization.GetString("CalSet_AccountGoogle");

    public override string MicrosoftAccountName => Localization.GetString("CalSet_AccountOutlook");

    protected override string GoogleScopes =>
        "https://www.googleapis.com/auth/calendar.readonly https://www.googleapis.com/auth/userinfo.profile";

    protected override string MicrosoftScopes => "offline_access Calendars.Read User.Read";

    protected override SyncResult? LastSyncResult => _calendarService.LastSyncResult;

    protected override void Show(AppSettings settings)
    {
        IsSyncEnabled = settings.CalendarConnector.EnableCalendarSync;
        SyncIntervalMinutes = settings.CalendarConnector.SyncIntervalMinutes;
        DaysPastToSync = settings.CalendarConnector.DaysPastToSync;
        DaysFutureToSync = settings.CalendarConnector.DaysFutureToSync;
        IncludeAttendeeDetails = settings.CalendarConnector.IncludeAttendeeDetails;
        IncludeDescriptions = settings.CalendarConnector.IncludeDescriptions;
    }

    protected override object CurrentChoices =>
        (IsSyncEnabled, SyncIntervalMinutes, DaysPastToSync, DaysFutureToSync, IncludeAttendeeDetails, IncludeDescriptions);

    protected override Task<SyncResult> SyncAsync() => _calendarService.SyncEventsAsync();

    protected override async Task PersistAsync()
    {
        var settings = await SettingsService.GetSettingsAsync();

        // ConflictResolution is left as stored: calendar sync only imports, so nothing reads it.
        settings.CalendarConnector.EnableCalendarSync = IsSyncEnabled;
        settings.CalendarConnector.SyncIntervalMinutes = SyncIntervalMinutes;
        settings.CalendarConnector.DaysPastToSync = DaysPastToSync;
        settings.CalendarConnector.DaysFutureToSync = DaysFutureToSync;
        settings.CalendarConnector.IncludeAttendeeDetails = IncludeAttendeeDetails;
        settings.CalendarConnector.IncludeDescriptions = IncludeDescriptions;

        await SettingsService.SaveSettingsAsync(settings);

        var syncSettings = await _calendarService.GetSyncSettingsAsync();
        syncSettings.SyncIntervalMinutes = SyncIntervalMinutes;
        syncSettings.DaysPastToSync = DaysPastToSync;
        syncSettings.DaysFutureToSync = DaysFutureToSync;
        syncSettings.IncludeAttendeeDetails = IncludeAttendeeDetails;
        syncSettings.IncludeDescriptions = IncludeDescriptions;

        if (!syncSettings.EnabledCalendars.Any(kv => kv.Value))
        {
            var calendars = await _calendarService.ListAvailableCalendarsAsync();
            foreach (var calendar in calendars.Where(c => !string.IsNullOrWhiteSpace(c.Id)))
            {
                syncSettings.EnabledCalendars[calendar.Id] = true;
            }
        }

        await _calendarService.UpdateSyncSettingsAsync(syncSettings);
        await Lifecycle.RefreshAsync();
    }
}
