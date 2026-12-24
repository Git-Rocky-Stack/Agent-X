using System.ComponentModel;
using System.Text.Json;
using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.AI.Routing;
using AgentX.Core.Services.Api;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Search;
using AgentX.Core.Services.Security;
using AgentX.Core.Services.Settings;
using AgentX.Core.Validation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IAiService _aiService;
    private readonly ICostTracker _costTracker;
    private readonly IThemeService _themeService;
    private readonly IModelRouterService _modelRouterService;
    private readonly IEncryptionStateFile _encryptionStateFile;
    private readonly IApiHostLifecycleService _apiHostLifecycle;
    private readonly ILocalizationService _localization;
    private readonly IDatabaseEncryptionManager _databaseEncryptionManager;
    private readonly IAppRestart _appRestart;
    private bool _encryptionChangeInFlight;

    // -- Active Provider --------------------------------------
    [ObservableProperty] private int _activeProviderIndex;
    [ObservableProperty] private string _activeProviderId = "local";

    /// <summary>The Built-in LLM block: GPU layers of the built-in model.</summary>
    public BuiltInModelSettingsViewModel BuiltInModel { get; } = new();

    // -- Ollama ------------------------------------------------
    [ObservableProperty] private string _ollamaEndpoint = "http://localhost:11434";
    [ObservableProperty] private string _defaultModel = "llama3.2";
    [ObservableProperty] private string _embeddingModel = "all-minilm";
    [ObservableProperty] private string _storagePath = string.Empty;
    [ObservableProperty] private Outcome? _ollamaConnection;

    // -- OpenAI ------------------------------------------------
    [ObservableProperty] private string _openAiApiKey = string.Empty;
    [ObservableProperty] private string _openAiEndpoint = "https://api.openai.com/v1/";
    [ObservableProperty] private string _openAiDefaultModel = "gpt-4o-mini";
    [ObservableProperty] private Outcome? _openAiConnection;

    // -- Anthropic ---------------------------------------------
    [ObservableProperty] private string _anthropicApiKey = string.Empty;
    [ObservableProperty] private string _anthropicEndpoint = "https://api.anthropic.com/v1/";
    [ObservableProperty] private string _anthropicDefaultModel = AgentX.Core.AI.Providers.AnthropicProvider.DefaultModelId;
    [ObservableProperty] private Outcome? _anthropicConnection;

    // -- Inference -------------------------------------------
    [ObservableProperty] private double _temperature = 0.7;
    [ObservableProperty] private int _maxTokens = 4096;
    [ObservableProperty] private int _contextWindow = 8192;

    // -- Indexing --------------------------------------------
    [ObservableProperty] private int _chunkSize = 512;
    [ObservableProperty] private int _chunkOverlap = 50;
    [ObservableProperty] private int _topKResults = 5;
    [ObservableProperty] private bool _autoIndexWatchFolders = true;

    /// <summary>The Watch Folders section next to the Auto-index watch folders switch.</summary>
    public WatchFolderSettingsViewModel WatchFolders { get; }

    // -- Appearance ------------------------------------------
    [ObservableProperty] private int _themeIndex;

    // Index into LanguageOptions: 0 follows Windows, then SupportedLanguages in order.
    [ObservableProperty] private int _languageIndex;
    private bool _loadingLanguage;

    // -- Cost Tracking ----------------------------------------
    [ObservableProperty] private string _totalCostDisplay = "$0.00";
    [ObservableProperty] private string _todayCostDisplay = "$0.00";
    [ObservableProperty] private string _totalTokensDisplay = "0";

    // -- Security Status ------------------------------------

    // -- Database Encryption -----------------------------------
    [ObservableProperty] private bool _encryptionEnabled;
    [ObservableProperty] private string _encryptionStatus = string.Empty;

    /// <summary>That the database is being encrypted, or why it was not. The state itself is <see cref="EncryptionStatus"/>.</summary>
    [ObservableProperty] private Outcome? _encryptionOutcome;

    // -- Multi-Model Routing ------------------------------
    [ObservableProperty] private bool _enableModelRouting;
    [ObservableProperty] private string _activeRoutingProfileId = "balanced";
    [ObservableProperty] private int _routingProfileIndex;

    // -- Deep Research Mode ------------------------------
    [ObservableProperty] private bool _enableResearchMode;

    /// <summary>
    /// Index into <see cref="WebSearchProviderOptions"/>; -1 shows a saved provider that is not
    /// listed, which saving keeps (see <see cref="WebSearchProviderChoices"/>).
    /// </summary>
    [ObservableProperty] private int _webSearchProviderIndex = WebSearchProviderChoices.IndexOf(WebSearchProvider.Brave);
    [ObservableProperty] private string? _webSearchApiKey;
    [ObservableProperty] private int _maxSearchResults = 10;
    [ObservableProperty] private int _searchCacheTtlMinutes = 60;

    /// <summary>
    /// Search provider names for the ComboBox items, in <see cref="WebSearchProviderChoices"/>
    /// order: Brave, Serper and SearXNG, product names that are not translated. The provider is
    /// saved as its enum value, so the names never reach the settings.
    /// </summary>
    public IReadOnlyList<string> WebSearchProviderOptions { get; } = WebSearchProviderChoices.DisplayNames;

    // Screen Awareness: Quick Chat adds the text of the window in front to a question, read with
    // Windows OCR by ScreenCaptureService, only while this is on. Off by default.
    [ObservableProperty] private bool _enableScreenAwareness;

    // -- Local REST API (browser extension) ---------------
    [ObservableProperty] private bool _localApiEnabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocalApiTokenDisplay))]
    private string _localApiToken = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocalApiTokenDisplay))]
    private bool _isApiTokenRevealed;

    /// <summary>
    /// The token as the Settings page shows it: a fixed-length mask unless the user reveals it, so
    /// the secret is not on screen (or in a screenshot) by default. The mask length does not
    /// follow the token length. Copy always copies the real token.
    /// </summary>
    public string LocalApiTokenDisplay =>
        IsApiTokenRevealed || string.IsNullOrEmpty(LocalApiToken) ? LocalApiToken : ApiTokenMask;

    /// <summary>The same sign a PasswordBox hides its text with (U+25CF BLACK CIRCLE).</summary>
    private static readonly string ApiTokenMask = new((char)0x25CF, 24);

    // -- App Info --------------------------------------------
    // Single source (assembly version) instead of a hardcoded string (AX-QA-014).
    [ObservableProperty] private string _appVersion = AgentX.Core.AppVersionInfo.Display;

    /// <summary>
    /// How the last save ended. The settings service rejects invalid values (for example a chunk
    /// overlap that is not smaller than the chunk size) and writes nothing, so the page says why.
    /// </summary>
    [ObservableProperty] private Outcome? _saveOutcome;

    /// <summary>
    /// Provider display names for the ComboBox items, in <see cref="ProviderChoices"/> order
    /// (the built-in model first, since it is the default provider).
    /// </summary>
    public IReadOnlyList<string> ProviderOptions { get; }

    /// <summary>
    /// Theme names in the user's language, in <see cref="ThemeIndex"/> order (Dark, Light,
    /// System Default). The theme is saved by index, so the names never reach the settings.
    /// </summary>
    public List<string> ThemeOptions { get; }

    /// <summary>
    /// UI language choices: "Windows default" first, then each shipped language in its own name.
    /// </summary>
    public List<string> LanguageOptions { get; }

    /// <summary>
    /// Routing profile names for the ComboBox. Order must match RoutingProfileIndexToId.
    /// </summary>
    public List<string> RoutingProfileOptions { get; }

    public SettingsViewModel(
        ISettingsService settingsService,
        IAiService aiService,
        ICostTracker costTracker,
        IThemeService themeService,
        IEncryptionStateFile encryptionStateFile,
        IApiHostLifecycleService apiHostLifecycle,
        IFileWatcherService fileWatcherService,
        ILocalizationService localization,
        IModelRouterService modelRouterService,
        IDatabaseEncryptionManager databaseEncryptionManager,
        IAppRestart appRestart)
    {
        _settingsService = settingsService;
        _aiService = aiService;
        _costTracker = costTracker;
        _themeService = themeService;
        _encryptionStateFile = encryptionStateFile;
        _apiHostLifecycle = apiHostLifecycle;
        _modelRouterService = modelRouterService;
        _databaseEncryptionManager = databaseEncryptionManager;
        _appRestart = appRestart;
        _localization = localization;
        ProviderOptions = ProviderChoices.All
            .Select(choice => ProviderStatusText.NameOf(localization, choice.Id, choice.DisplayName))
            .ToList();
        ThemeOptions = new List<string>
        {
            localization.GetString("Settings_ThemeDark"),
            localization.GetString("Settings_ThemeLight"),
            localization.GetString("Settings_ThemeSystemDefault")
        };
        RoutingProfileOptions = new List<string>
        {
            localization.GetString("Settings_RoutingCostOptimized"),
            localization.GetString("Settings_RoutingQualityOptimized"),
            localization.GetString("Settings_RoutingBalanced")
        };
        LanguageOptions = new List<string> { localization.GetString("Settings_LanguageWindowsDefault") };
        LanguageOptions.AddRange(localization.SupportedLanguages.Select(l => l.NativeName));
        WatchFolders = new WatchFolderSettingsViewModel(fileWatcherService, settingsService, localization);

        StoragePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AgentX");

        BuiltInModel.PropertyChanged += (_, _) => OnChoiceChanged();

        Log.Debug("SettingsViewModel created");
    }

    public async Task InitializeAsync()
    {
        var settings = await _settingsService.GetSettingsAsync();
        if (settings != null)
        {
            // Provider settings. An id that is not in the picker shows as no selection and is
            // saved back unchanged (see ProviderChoices).
            ActiveProviderId = string.IsNullOrWhiteSpace(settings.ActiveProviderId) ? "local" : settings.ActiveProviderId;
            ActiveProviderIndex = ProviderChoices.IndexOf(ActiveProviderId);

            // Built-in LLM
            BuiltInModel.Load(settings);

            // Ollama
            OllamaEndpoint = settings.OllamaEndpoint;
            DefaultModel = settings.DefaultModel;
            EmbeddingModel = settings.EmbeddingModel;

            // OpenAI
            OpenAiApiKey = settings.OpenAiApiKey ?? string.Empty;
            OpenAiEndpoint = settings.OpenAiEndpoint;
            OpenAiDefaultModel = settings.OpenAiDefaultModel ?? "gpt-4o-mini";

            // Anthropic
            AnthropicApiKey = settings.AnthropicApiKey ?? string.Empty;
            AnthropicEndpoint = settings.AnthropicEndpoint;
            AnthropicDefaultModel = settings.AnthropicDefaultModel ?? AgentX.Core.AI.Providers.AnthropicProvider.DefaultModelId;

            // Inference
            Temperature = settings.Temperature;
            MaxTokens = settings.MaxTokens;
            ContextWindow = settings.ContextWindow;

            // Indexing
            ChunkSize = settings.ChunkSize;
            ChunkOverlap = settings.ChunkOverlap;
            TopKResults = settings.TopKResults;
            AutoIndexWatchFolders = settings.AutoIndexWatchFolders;

            // Multi-Model Routing
            EnableModelRouting = settings.EnableModelRouting;
            ActiveRoutingProfileId = settings.ActiveRoutingProfileId ?? "balanced";
            RoutingProfileIndex = RoutingProfileIdToIndex(ActiveRoutingProfileId);

            // Deep Research Mode
            EnableResearchMode = settings.EnableResearchMode;
            WebSearchProviderIndex = WebSearchProviderChoices.IndexOf(settings.WebSearchProvider);
            WebSearchApiKey = settings.WebSearchApiKey;
            MaxSearchResults = settings.MaxSearchResults;
            SearchCacheTtlMinutes = settings.SearchCacheTtlMinutes;

            // Screen Awareness
            EnableScreenAwareness = settings.EnableScreenAwareness;

            // Local REST API (browser extension)
            LocalApiEnabled = settings.LocalApiEnabled;
            LocalApiToken = settings.LocalApiToken ?? string.Empty;
        }

        MarkSaved(CurrentChoices());

        // Load cost tracking data
        RefreshCostDisplay();

        // Load theme preference
        ThemeIndex = _themeService.CurrentTheme switch
        {
            Microsoft.UI.Xaml.ElementTheme.Dark => 0,
            Microsoft.UI.Xaml.ElementTheme.Light => 1,
            _ => 2
        };

        // Load the saved UI language without saving it straight back
        _loadingLanguage = true;
        LanguageIndex = IndexOfLanguage(settings?.LanguageOverride);
        _loadingLanguage = false;

        // Watch folders and the saved state of their switch
        await WatchFolders.LoadAsync();

        Log.Information("Settings loaded");
    }

    // -- What is saved ---------------------------------------

    /// <summary>What <see cref="CurrentChoices"/> was when it was last read or stored; null before that.</summary>
    private string? _savedChoices;

    private bool HasChanges => _savedChoices is not null && CurrentChoices() != _savedChoices;

    /// <summary>What Save would store, in a form that can be compared.</summary>
    private string CurrentChoices()
    {
        var settings = new AppSettings();
        ApplyTo(settings);
        return JsonSerializer.Serialize(settings);
    }

    private void MarkSaved(string choices)
    {
        _savedChoices = choices;
        SaveSettingsCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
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
    private void OnChoiceChanged()
    {
        if (SaveOutcome is { IsDone: true } && HasChanges)
        {
            SaveOutcome = null;
        }

        SaveSettingsCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Writes the choices on this page into <paramref name="settings"/> and leaves its other settings alone.</summary>
    private void ApplyTo(AppSettings settings)
    {
        // Provider (no selection keeps the saved id)
        settings.ActiveProviderId = ProviderChoices.ResolveSelection(ActiveProviderIndex, ActiveProviderId);

        // Built-in LLM (a changed value reloads the model when the AI service is re-initialized below)
        BuiltInModel.ApplyTo(settings);

        // Ollama
        settings.OllamaEndpoint = OllamaEndpoint;
        settings.DefaultModel = DefaultModel;
        settings.EmbeddingModel = EmbeddingModel;

        // OpenAI
        settings.OpenAiApiKey = string.IsNullOrWhiteSpace(OpenAiApiKey) ? null : OpenAiApiKey;
        settings.OpenAiEndpoint = OpenAiEndpoint;
        settings.OpenAiDefaultModel = OpenAiDefaultModel;

        // Anthropic
        settings.AnthropicApiKey = string.IsNullOrWhiteSpace(AnthropicApiKey) ? null : AnthropicApiKey;
        settings.AnthropicEndpoint = AnthropicEndpoint;
        settings.AnthropicDefaultModel = AnthropicDefaultModel;

        // Inference
        settings.Temperature = Temperature;
        settings.MaxTokens = MaxTokens;
        settings.ContextWindow = ContextWindow;

        // Indexing
        settings.ChunkSize = ChunkSize;
        settings.ChunkOverlap = ChunkOverlap;
        settings.TopKResults = TopKResults;
        settings.AutoIndexWatchFolders = AutoIndexWatchFolders;

        // Multi-Model Routing
        settings.EnableModelRouting = EnableModelRouting;
        settings.ActiveRoutingProfileId = RoutingProfileIndexToId(RoutingProfileIndex);

        // Deep Research Mode (no selection keeps the saved provider)
        settings.EnableResearchMode = EnableResearchMode;
        settings.WebSearchProvider = WebSearchProviderChoices.ResolveSelection(WebSearchProviderIndex, settings.WebSearchProvider);
        settings.WebSearchApiKey = string.IsNullOrWhiteSpace(WebSearchApiKey) ? null : WebSearchApiKey;
        settings.MaxSearchResults = MaxSearchResults;
        settings.SearchCacheTtlMinutes = SearchCacheTtlMinutes;

        // Screen Awareness
        settings.EnableScreenAwareness = EnableScreenAwareness;

        // Local REST API (browser extension). Its token is not a choice made here: only the host
        // and Regenerate make one, and both store it at once.
        settings.LocalApiEnabled = LocalApiEnabled;
    }

    [RelayCommand(CanExecute = nameof(HasChanges))]
    private async Task SaveSettingsAsync()
    {
        // The stored settings keep what this page does not show (for example OnboardingCompleted)
        var settings = await _settingsService.GetSettingsAsync();
        var choices = CurrentChoices();
        ApplyTo(settings);

        SaveOutcome = null;
        try
        {
            await _settingsService.SaveSettingsAsync(settings);
        }
        catch (SettingsValidationException ex)
        {
            // Nothing was written.
            SaveOutcome = Outcome.Failed(Describe(ex.Errors));
            Log.Warning(ex, "Settings were not saved because a value is invalid");
            return;
        }
        catch (Exception ex)
        {
            SaveOutcome = Outcome.Failed(_localization.GetString("Settings_SaveFailed"));
            Log.Error(ex, "Settings could not be saved");
            return;
        }

        ActiveProviderId = settings.ActiveProviderId;
        ActiveRoutingProfileId = settings.ActiveRoutingProfileId;
        MarkSaved(choices);

        // Turning the Local API on or off takes effect now, not on the next launch.
        await ApplyLocalApiSettingsAsync();

        // So does turning watch folders on or off.
        await WatchFolders.ApplyAutoIndexAsync(settings.AutoIndexWatchFolders);

        // Re-initialize AI service so provider changes take effect
        try
        {
            await _aiService.InitializeAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "AI service re-initialization failed after settings save");
        }

        SaveOutcome = Outcome.Done(_localization.GetString("Settings_Saved"));
        Log.Information("Settings saved with active provider: {Provider}", settings.ActiveProviderId);
    }

    /// <summary>
    /// What to change so that the settings can be saved. Most fields cannot hold an invalid value;
    /// the ones that can are named, and the log names any other.
    /// </summary>
    private string Describe(IReadOnlyList<ValidationError> errors)
    {
        foreach (var error in errors)
        {
            switch (error.FieldName)
            {
                case nameof(AppSettings.ChunkOverlap):
                    return _localization.GetString("Settings_OverlapTooLarge");
                case nameof(AppSettings.OllamaEndpoint):
                    return _localization.GetString("Settings_AddressInvalid", "Ollama", "http://localhost:11434");
                case nameof(AppSettings.OpenAiEndpoint):
                    return _localization.GetString("Settings_AddressInvalid", "OpenAI", "https://api.openai.com/v1/");
                case nameof(AppSettings.AnthropicEndpoint):
                    return _localization.GetString("Settings_AddressInvalid", "Anthropic", "https://api.anthropic.com/v1/");
                case nameof(AppSettings.OpenAiApiKey):
                    return _localization.GetString("Settings_KeyMissing", "OpenAI");
                case nameof(AppSettings.AnthropicApiKey):
                    return _localization.GetString("Settings_KeyMissing", "Anthropic");
            }
        }

        return _localization.GetString("Settings_ValueInvalid");
    }

    // The tests use the values on the page, which may not be saved yet.

    [RelayCommand]
    private async Task TestOllamaConnectionAsync()
    {
        if (!AiService.TryParseHttpEndpoint(OllamaEndpoint, out var endpoint))
        {
            OllamaConnection = Outcome.Failed(_localization.GetString("Settings_OllamaInvalidEndpoint"));
            return;
        }

        OllamaConnection = Outcome.Working(_localization.GetString("Settings_ConnectionTesting"));
        OllamaConnection = await TestConnectionAsync(
            () => new AgentX.Core.AI.Providers.OllamaProvider(endpoint, Log.Logger),
            _localization.GetString("Settings_OllamaNoAnswer"));
    }

    [RelayCommand]
    private async Task TestOpenAiConnectionAsync()
    {
        if (string.IsNullOrWhiteSpace(OpenAiApiKey))
        {
            OpenAiConnection = Outcome.Failed(_localization.GetString("Settings_ConnectionApiKeyRequired"));
            return;
        }

        OpenAiConnection = Outcome.Working(_localization.GetString("Settings_ConnectionTesting"));
        OpenAiConnection = await TestConnectionAsync(
            () => new AgentX.Core.AI.Providers.OpenAiProvider(OpenAiApiKey, OpenAiEndpoint, Log.Logger),
            _localization.GetString("Settings_CloudRefused", "OpenAI"));
    }

    [RelayCommand]
    private async Task TestAnthropicConnectionAsync()
    {
        if (string.IsNullOrWhiteSpace(AnthropicApiKey))
        {
            AnthropicConnection = Outcome.Failed(_localization.GetString("Settings_ConnectionApiKeyRequired"));
            return;
        }

        AnthropicConnection = Outcome.Working(_localization.GetString("Settings_ConnectionTesting"));
        AnthropicConnection = await TestConnectionAsync(
            () => new AgentX.Core.AI.Providers.AnthropicProvider(AnthropicApiKey, AnthropicEndpoint, Log.Logger),
            _localization.GetString("Settings_CloudRefused", "Anthropic"));
    }

    private async Task<Outcome> TestConnectionAsync(Func<AgentX.Core.AI.IAiProvider> create, string noConnection)
    {
        try
        {
            using var provider = create();
            return await provider.CheckConnectionAsync()
                ? Outcome.Done(_localization.GetString("Settings_ConnectionConnected"))
                : Outcome.Failed(noConnection);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The connection test failed");
            return Outcome.Failed(noConnection);
        }
    }

    [RelayCommand]
    private async Task ResetToDefaultsAsync()
    {
        // Provider defaults (the built-in model, as for a new install)
        ActiveProviderId = "local";
        ActiveProviderIndex = ProviderChoices.IndexOf(ActiveProviderId);
        BuiltInModel.Reset();

        // Ollama
        OllamaEndpoint = "http://localhost:11434";
        DefaultModel = "llama3.2";
        EmbeddingModel = "all-minilm";

        // OpenAI - clear key, keep default endpoint/model
        OpenAiApiKey = string.Empty;
        OpenAiEndpoint = "https://api.openai.com/v1/";
        OpenAiDefaultModel = "gpt-4o-mini";

        // Anthropic - clear key, keep default endpoint/model
        AnthropicApiKey = string.Empty;
        AnthropicEndpoint = "https://api.anthropic.com/v1/";
        AnthropicDefaultModel = AgentX.Core.AI.Providers.AnthropicProvider.DefaultModelId;

        // Inference
        Temperature = 0.7;
        MaxTokens = 4096;
        ContextWindow = 8192;

        // Indexing
        ChunkSize = 512;
        ChunkOverlap = 50;
        TopKResults = 5;
        AutoIndexWatchFolders = true;

        // Multi-Model Routing
        EnableModelRouting = false;
        RoutingProfileIndex = 2; // Balanced
        ActiveRoutingProfileId = "balanced";

        // Deep Research Mode
        EnableResearchMode = false;
        WebSearchProviderIndex = WebSearchProviderChoices.IndexOf(WebSearchProvider.Brave);
        WebSearchApiKey = null;
        MaxSearchResults = 10;
        SearchCacheTtlMinutes = 60;

        // Screen Awareness
        EnableScreenAwareness = false;

        // Clear connection statuses
        OllamaConnection = null;
        OpenAiConnection = null;
        AnthropicConnection = null;

        // Local REST API - re-enable by default but keep the existing token so a paired
        // extension is not silently unpaired by a settings reset.
        LocalApiEnabled = true;

        await SaveSettingsAsync();
        Log.Information("Settings reset to defaults");
    }

    /// <summary>
    /// Generates a fresh per-install local API token, persists it, and hands it to the running
    /// listener at once: the previous token stops working immediately, so existing paired clients
    /// must be re-paired with the new token.
    /// </summary>
    [RelayCommand]
    private async Task RegenerateApiTokenAsync()
    {
        SaveOutcome = null;
        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            settings.LocalApiToken = LocalApiSecurity.GenerateToken();
            await _settingsService.SaveSettingsAsync(settings);
        }
        catch (Exception ex)
        {
            // The token shown is still the one in force
            SaveOutcome = Outcome.Failed(_localization.GetString("Settings_SaveFailed"));
            Log.Error(ex, "A new Local API token could not be saved");
            return;
        }

        await ApplyLocalApiSettingsAsync();

        Log.Information("Local API token regenerated");
    }

    /// <summary>
    /// Pushes the saved Local API settings to the live listener (start, stop, or token swap), then
    /// shows the token actually in force, which the host provisions if none was stored yet.
    /// </summary>
    private async Task ApplyLocalApiSettingsAsync()
    {
        try
        {
            await _apiHostLifecycle.ApplySettingsAsync();
        }
        catch (Exception ex)
        {
            // Settings are saved either way; a start failure (for example the port is taken) is
            // logged here the same way the startup path logs it.
            Log.Warning(ex, "Applying the Local API settings to the running listener failed");
        }

        var settings = await _settingsService.GetSettingsAsync();
        LocalApiToken = settings.LocalApiToken ?? string.Empty;
    }

    // -- Private Helpers -------------------------------------

    /// <summary>
    /// Refreshes the cost display properties from the cost tracker.
    /// </summary>
    private void RefreshCostDisplay()
    {
        try
        {
            // The usage history outlives a restart, so "today" is the user's calendar day (local
            // midnight onward), not the UTC day.
            TotalCostDisplay = $"${_costTracker.GetTotalCostUsd():F4}";
            var todayStart = DateTime.Today.ToUniversalTime();
            TodayCostDisplay = $"${_costTracker.GetCostForPeriod(todayStart, DateTime.UtcNow):F4}";
            var totalTokens = (long)_costTracker.GetTotalInputTokens() + _costTracker.GetTotalOutputTokens();
            TotalTokensDisplay = totalTokens.ToString("N0");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to refresh cost display");
        }
    }

    /// <summary>
    /// Reacts to theme ComboBox selection changes.
    /// Maps the index to an <see cref="Microsoft.UI.Xaml.ElementTheme"/> and
    /// applies it immediately via <see cref="IThemeService"/>.
    /// </summary>
    partial void OnThemeIndexChanged(int value)
    {
        var theme = value switch
        {
            0 => Microsoft.UI.Xaml.ElementTheme.Dark,
            1 => Microsoft.UI.Xaml.ElementTheme.Light,
            _ => Microsoft.UI.Xaml.ElementTheme.Default
        };
        _ = _themeService.SetThemeAsync(theme);
    }

    /// <summary>
    /// Saves the picked UI language. Resources loaded from now on use it; the shell and pages
    /// already built switch on the next launch, which the caption under the picker explains and the
    /// key below it brings about.
    /// </summary>
    partial void OnLanguageIndexChanged(int value)
    {
        if (_loadingLanguage)
        {
            return;
        }

        _ = ApplyLanguageAsync(value > 0 && value <= _localization.SupportedLanguages.Count
            ? _localization.SupportedLanguages[value - 1].Code
            : null);
    }

    private async Task ApplyLanguageAsync(string? languageCode)
    {
        try
        {
            SaveOutcome = null;
            await _localization.SetLanguageAsync(languageCode);
            IsRestartNeeded = true;
        }
        catch (Exception ex)
        {
            SaveOutcome = Outcome.Failed(_localization.GetString("Settings_LanguageNotSaved"));
            Log.Warning(ex, "Could not save the UI language {Language}", languageCode);
        }
    }

    /// <summary>Whether a language was saved that the shell and the pages already built do not show.</summary>
    [ObservableProperty] private bool _isRestartNeeded;

    // A restart would drop what was changed and not saved
    private bool CanRestart => !HasChanges;

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartAsync() => _appRestart.RestartAsync();

    private int IndexOfLanguage(string? languageCode)
    {
        if (string.IsNullOrWhiteSpace(languageCode))
        {
            return 0;
        }

        var languages = _localization.SupportedLanguages;
        for (var i = 0; i < languages.Count; i++)
        {
            if (string.Equals(languages[i].Code, languageCode, StringComparison.OrdinalIgnoreCase))
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>
    /// Reacts to routing profile ComboBox selection changes.
    /// Updates the active routing profile immediately.
    /// </summary>
    partial void OnRoutingProfileIndexChanged(int value)
    {
        var profileId = RoutingProfileIndexToId(value);
        ActiveRoutingProfileId = profileId;
        _modelRouterService.SetActiveProfile(profileId);
    }

    /// <summary>
    /// Maps a routing profile ComboBox index to the profile ID string.
    /// </summary>
    private static string RoutingProfileIndexToId(int index) => index switch
    {
        0 => "cost-optimized",
        1 => "quality-optimized",
        2 => "balanced",
        _ => "balanced"
    };

    /// <summary>
    /// Maps a routing profile ID string to the ComboBox index.
    /// </summary>
    private static int RoutingProfileIdToIndex(string profileId) => profileId?.ToLowerInvariant() switch
    {
        "cost-optimized" => 0,
        "quality-optimized" => 1,
        "balanced" => 2,
        _ => 2
    };

    // -- Database Encryption Toggle Flow -----------------------

    /// <summary>
    /// Invoked by the Settings page with the state the user asked for on the encryption
    /// ToggleSwitch. Database encryption is available to every user, free of charge. The key is
    /// wrapped with Windows DPAPI and tied transparently to the current Windows user account.
    /// <para>
    /// Idempotent: the request is compared with the real state (the encryption marker), not with
    /// the toggle, so a repeated request or an echo of a programmatic toggle change does nothing.
    /// Only one change runs at a time, and <see cref="EncryptionEnabled"/> always ends on the real
    /// state. <see cref="IDatabaseEncryptionManager"/> writes the marker only after the database
    /// was migrated and verified, so a failed attempt leaves an unencrypted database and no marker.
    /// </para>
    /// </summary>
    public async System.Threading.Tasks.Task RequestEncryptionStateAsync(bool enable)
    {
        if (_encryptionChangeInFlight)
            return;

        EncryptionOutcome = null;
        var encrypted = _encryptionStateFile.Exists();
        if (enable == encrypted)
        {
            EncryptionEnabled = encrypted;
            return;
        }

        if (!enable)
        {
            // Turning encryption off in place is not supported.
            EncryptionEnabled = true;
            EncryptionStatus = _localization.GetString("Settings_EncryptionTurnOffUnsupported");
            return;
        }

        _encryptionChangeInFlight = true;
        EncryptionOutcome = Outcome.Working(_localization.GetString("Settings_EncryptionEncrypting"));
        try
        {
            await _databaseEncryptionManager.EnableEncryptionAsync();
            EncryptionStatus = _localization.GetString("Settings_EncryptionOnWindowsKey");
            EncryptionOutcome = null;
        }
        catch (System.Exception ex)
        {
            Serilog.Log.Error(ex, "Database encryption enable failed");
            EncryptionOutcome = Outcome.Failed(_encryptionStateFile.Exists()
                ? _localization.GetString("Settings_EncryptionReopenFailed")
                : _localization.GetString("Settings_EncryptionFailed"));
        }
        finally
        {
            _encryptionChangeInFlight = false;
            EncryptionEnabled = _encryptionStateFile.Exists();
        }
    }

    /// <summary>
    /// Loads the current encryption status from the marker file.
    /// Called by the Settings page on navigation.
    /// </summary>
    public System.Threading.Tasks.Task LoadEncryptionStatusAsync()
    {
        if (_encryptionStateFile.Exists())
        {
            EncryptionEnabled = true;
            var info = _encryptionStateFile.Read();
            // Older installs may have provisioned a passphrase-protected key; keep
            // describing that case accurately while new encryptions use the universal
            // DPAPI-wrapped mode below.
            EncryptionStatus = info?.StorageMode == KeyStorageMode.UserPassphrase
                ? _localization.GetString("Settings_EncryptionOnPassphrase")
                : _localization.GetString("Settings_EncryptionOnWindowsKey");
        }
        else
        {
            EncryptionEnabled = false;
            // The switch says so itself.
            EncryptionStatus = string.Empty;
        }
        return System.Threading.Tasks.Task.CompletedTask;
    }
}
