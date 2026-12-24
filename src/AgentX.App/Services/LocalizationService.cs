using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Settings;
using Serilog;

namespace AgentX.App.Services;

/// <summary>
/// Default <see cref="ILocalizationService"/> implementation. All platform
/// resource-loading and language-override calls are delegated to
/// <see cref="IResourceLoaderAdapter"/> so this class carries zero WinUI 3
/// dependencies and is fully unit-testable. In production the adapter is
/// <c>WinUIResourceLoaderAdapter</c>; in tests it is a pre-populated fake.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    private readonly ISettingsService _settingsService;
    private readonly IResourceLoaderAdapter _resourceLoader;
    private string _currentLanguage;

    private static readonly List<LanguageOption> _supportedLanguages = new()
    {
        new LanguageOption { Code = "en-US", DisplayName = "English", NativeName = "English" },
        new LanguageOption { Code = "es", DisplayName = "Spanish", NativeName = "Espa\u00f1ol" },
        new LanguageOption { Code = "de", DisplayName = "German", NativeName = "Deutsch" },
        new LanguageOption { Code = "fr", DisplayName = "French", NativeName = "Fran\u00e7ais" },
        new LanguageOption { Code = "ja", DisplayName = "Japanese", NativeName = "\u65e5\u672c\u8a9e" },
        new LanguageOption { Code = "zh-CN", DisplayName = "Chinese (Simplified)", NativeName = "\u7b80\u4f53\u4e2d\u6587" }
    };

    public string CurrentLanguage => _currentLanguage;
    public IReadOnlyList<LanguageOption> SupportedLanguages => _supportedLanguages;

    public LocalizationService(
        ISettingsService settingsService,
        IResourceLoaderAdapter resourceLoader)
    {
        _settingsService = settingsService;
        _resourceLoader = resourceLoader;
        _currentLanguage = "en-US";
    }

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        // Awaited by InitializeCoreServicesAsync during app startup so no caller can
        // observe a half-initialized service. Replaces the old fire-and-forget ctor
        // race (the ctor used to kick off an `async void` that set _resourceLoader
        // and _currentLanguage on a thread-pool thread - UI thread reads could
        // therefore see a null loader and the wrong language on cold start).
        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            var languageOverride = settings.LanguageOverride;

            if (!string.IsNullOrEmpty(languageOverride))
            {
                _currentLanguage = languageOverride;
                _resourceLoader.SetLanguageOverride(languageOverride);
            }
            else
            {
                _currentLanguage = _resourceLoader.GetActiveLanguage();
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to apply the language preference, defaulting to en-US");
            _currentLanguage = "en-US";
        }

        // Build the loader whatever happened above. It used to sit inside the same try,
        // so a settings read or override that threw skipped it and every code-side
        // string (the command palette, for one) fell back to its raw resource key.
        try
        {
            _resourceLoader.Initialize();
            Log.Information("Localization initialized: {Language}", _currentLanguage);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Resource loader initialization failed; strings fall back to their keys");
        }
    }

    public async Task SetLanguageAsync(string? languageCode)
    {
        var code = string.IsNullOrWhiteSpace(languageCode) ? null : languageCode;

        // Persist first: the choice only matters if the next launch can read it back. This used
        // to write only when the settings object was an AppSettingsExtended, which the settings
        // service never returns, so the choice was silently dropped.
        var settings = await _settingsService.GetSettingsAsync();
        settings.LanguageOverride = code;
        await _settingsService.SaveSettingsAsync(settings);

        _resourceLoader.SetLanguageOverride(code);
        _currentLanguage = code ?? _resourceLoader.GetActiveLanguage();
        Log.Information("UI language set to {Language}; it applies everywhere after a restart", _currentLanguage);
    }

    public string GetString(string resourceKey)
    {
        var value = _resourceLoader.GetString(resourceKey);
        // Fallback: return the resource key as-is (useful during development
        // before all .resw files are populated). The adapter returns null on
        // miss, so !IsNullOrEmpty preserves the previous WinUI-behavior where
        // the empty-string miss also triggered the fallback.
        return string.IsNullOrEmpty(value) ? resourceKey : value;
    }

    public string GetString(string resourceKey, params object[] args)
    {
        var template = GetString(resourceKey);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }
}
