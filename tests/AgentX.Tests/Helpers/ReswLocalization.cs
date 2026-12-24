using System.Collections.Concurrent;
using System.Xml.Linq;
using AgentX.App.Services;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Settings;
using Moq;

namespace AgentX.Tests.Helpers;

/// <summary>
/// The app's own <see cref="LocalizationService"/> over the resources it ships, so a test asserts on
/// the text a user reads. A key the resources do not define comes back as the key itself, as in the
/// app.
/// </summary>
internal static class ReswLocalization
{
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Languages = new();

    /// <summary>The service for one of the languages in src/AgentX.App/Strings.</summary>
    /// <param name="locale">The language.</param>
    /// <param name="settings">Where a change of the language is saved, for a test that makes one.</param>
    public static ILocalizationService For(string locale = "en-US", ISettingsService? settings = null) => new LocalizationService(
        settings ?? Mock.Of<ISettingsService>(),
        Mock.Of<IPluralRuleProvider>(),
        new DictionaryResourceLoader(locale, Values(locale)));

    /// <summary>The resources themselves, by name.</summary>
    public static IReadOnlyDictionary<string, string> Values(string locale) => Languages.GetOrAdd(locale, Load);

    private static IReadOnlyDictionary<string, string> Load(string locale) =>
        XDocument.Load(Path.Combine(RepositoryFiles.Source, "AgentX.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(
                data => (string)data.Attribute("name")!,
                data => (string?)data.Element("value") ?? string.Empty,
                StringComparer.Ordinal);

    /// <summary>Serves resources from a dictionary, answering a missing one with null as MRT Core does.</summary>
    private sealed class DictionaryResourceLoader(string locale, IReadOnlyDictionary<string, string> values)
        : IResourceLoaderAdapter
    {
        public void SetLanguageOverride(string? languageCode)
        {
        }

        public string GetActiveLanguage() => locale;

        public void Initialize()
        {
        }

        // MRT Core reads a dotted key, such as Title.Text, as Title/Text.
        public string? GetString(string key) => values.TryGetValue(key.Replace('/', '.'), out var value) ? value : null;
    }
}
