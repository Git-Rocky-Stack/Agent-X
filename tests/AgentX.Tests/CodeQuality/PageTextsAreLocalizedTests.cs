using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AgentX.App.ViewModels;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Page code-behind built its dialogs, status lines and shortcut names from English literals,
/// and some rows showed stored tokens ("manual", "Research"), so those texts stayed English in
/// every language. The pages live in the WinUI project, which this test project cannot compile,
/// so the rules are checked on their source: the texts are read from the localization service,
/// the rows bind the translated names, every text in the markup has a translation, and every text
/// that names something keeps its placeholder in all six languages.
/// </summary>
public sealed class PageTextsAreLocalizedTests
{
    private static readonly string[] Locales = { "en-US", "de", "es", "fr", "ja", "zh-CN" };

    /// <summary>A dialog or control text assigned a string literal.</summary>
    private static readonly Regex LiteralText = new(
        @"\b(Title|Content|PrimaryButtonText|CloseButtonText|SecondaryButtonText|PlaceholderText|Header|Text|StatusMessage)\s*=\s*\$?""");

    /// <summary>The attributes a user reads or hears, whichever control has them.</summary>
    private static readonly string[] TextAttributes =
    [
        "Text", "Content", "Label", "Code", "Header", "Title", "Description", "Message", "PlaceholderText",
        "OnContent", "OffContent", "PrimaryButtonText", "SecondaryButtonText", "CloseButtonText",
        "ToolTipService.ToolTip", "AutomationProperties.Name", "AutomationProperties.HelpText",
    ];

    /// <summary>Names of products, models and formats, and the "v" of a version. They read the same in every language.</summary>
    private static readonly string[] Names =
    [
        "Agent-X", "Agent-X v", ", v", "AX", "Strategia-X", "OpenAI", "Anthropic Claude", "Gmail", "PDF", "Word", "Markdown",
        "llama3.2", "mistral", "phi3", "qwen2.5", "gemma2", "deepseek-r1", "whisper-base", "all-minilm", "gpt-4o-mini",
        "claude-sonnet-5",
    ];

    /// <summary>What is typed as it stands: shortcuts, addresses, folders, file endings, commands, keys.</summary>
    private static readonly Regex Typed = new(
        @"^(Ctrl\+\S+|Esc|F\d+|https?://\S+|\S+@\S+|docs\.strategia-x\.com|%LOCALAPPDATA%\S+|\.[a-z]+( \.\w+)*|ollama [\w .-]+|sk-\S*)$");

    [Fact]
    public void Every_text_in_the_markup_has_a_translation()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var app = Path.Combine(RepositoryFiles.Source, "AgentX.App");
        var texts = 0;
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(app, path).StartsWith("obj", StringComparison.Ordinal))
            .Where(path => !Path.GetRelativePath(app, path).StartsWith("bin", StringComparison.Ordinal)))
        {
            foreach (var element in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants())
            {
                var uid = (string?)element.Attribute(x + "Uid");
                foreach (var attribute in element.Attributes().Where(attribute => TextAttributes.Contains(attribute.Name.LocalName)))
                {
                    var text = attribute.Value.Trim();
                    if (text.StartsWith('{') || !text.Any(char.IsLetter) || Names.Contains(text) || Typed.IsMatch(text.TrimEnd('.', ' ')))
                        continue;

                    texts++;
                    if (uid is null || !Locales.All(locale => HasText(locale, uid, attribute.Name.LocalName)))
                    {
                        offenders.Add($"{Path.GetRelativePath(app, file)}:{((IXmlLineInfo)element).LineNumber} " +
                                      $"<{element.Name.LocalName}> {attribute.Name.LocalName}=\"{text}\"");
                    }
                }
            }
        }

        texts.Should().BeGreaterThan(1000, "the scan must find the texts, otherwise this guard passes forever");
        offenders.Should().BeEmpty(
            "without a key in every language these stay English:\n  " + string.Join("\n  ", offenders));
    }

    private static bool HasText(string locale, string uid, string property) =>
        ReswLocalization.Values(locale).ContainsKey($"{uid}.{property}") ||
        ReswLocalization.Values(locale).ContainsKey($"{uid}.[using:Microsoft.UI.Xaml.Automation]{property}");

    [Theory]
    [InlineData("BackupRestorePage.xaml.cs")]
    [InlineData("WorkflowBuilderPage.xaml.cs")]
    [InlineData("SettingsPage.xaml.cs")]
    [InlineData("EmailSettingsPage.xaml.cs")]
    [InlineData("CalendarSettingsPage.xaml.cs")]
    [InlineData("ChatPage.xaml.cs")]
    [InlineData("CollectionManagerPage.xaml.cs")]
    [InlineData("QuickChatWindow.cs")]
    [InlineData("BranchCompareWindow.cs")]
    public void Dialog_texts_come_from_the_resources(string codeBehind)
    {
        var source = ReadView(codeBehind);

        LiteralText.Matches(source).Select(match => match.Value).Should().BeEmpty(
            "{0} shows these texts to the user, so it reads them from the localization service", codeBehind);
    }

    [Fact]
    public void Texts_passed_to_dialogs_and_shortcuts_come_from_the_resources()
    {
        ReadView("WorkflowBuilderPage.xaml.cs").Should().NotContain("\"Export Workflow Result\"")
            .And.NotContain("Export Stored Run (")
            .And.NotContain("new TextBlock { Text = \"Format\" }");
        ReadView("SettingsPage.xaml.cs").Should().NotContain("\"Save settings\"")
            .And.NotContain("\"Settings\")");
        ReadView("EmailSettingsPage.xaml.cs").Should().NotContain("\"Outlook Email\"");
        ReadView("CalendarSettingsPage.xaml.cs").Should().NotContain("\"Google Calendar\"")
            .And.NotContain("\"Outlook Calendar\"");
        ReadView("KnowledgeVaultPage.xaml.cs").Should().NotContain("\"Refresh documents\"")
            .And.NotContain("\"Documents\")")
            .And.NotContain("\"Drop to import\"");
        ReadView("PluginManagerPage.xaml.cs").Should().NotContain("\"No description provided.\"");
        ReadView("ChatPage.xaml.cs").Should().NotContain("\"New conversation\"")
            .And.NotContain("\"Toggle conversation pane\"")
            .And.NotContain("\"Chat\")")
            .And.NotContain("\"Conversation\")");
    }

    [Fact]
    public void Export_notices_are_one_sentence_from_the_resources()
    {
        // They appended an English ". Saved to {path}" to the translated export status.
        ReadView("ChatPage.xaml.cs").Should().NotContain("Saved to")
            .And.NotContain("\"Export complete\"")
            .And.NotContain("\"Export failed\"")
            .And.Contain("GetString(\"Export_CompleteTitle\")")
            .And.Contain("GetString(\"Export_FailedTitle\")");
    }

    [Fact]
    public void Settings_local_api_texts_come_from_the_resources_in_plain_ascii()
    {
        var xaml = ReadView("SettingsPage.xaml");
        var english = ReswLocalization.For("en-US");

        // The description had no x:Uid, so it read English in every language.
        var description = english.GetString("Settings_LocalApiDescription.Text");
        xaml.Should().Contain("x:Uid=\"Settings_LocalApiDescription\"")
            .And.Contain($"Text=\"{description}\"", "the XAML fallback is the en-US text");

        var placeholder = english.GetString("Settings_NoTokenYetClickPh.PlaceholderText");
        xaml.Should().Contain($"PlaceholderText=\"{placeholder}\"", "the XAML fallback is the en-US text");

        new[] { description, placeholder }.Should().OnlyContain(
            text => text.All(c => c >= ' ' && c <= '~'), "the English texts are plain ASCII");

        foreach (var locale in Locales)
        {
            ReswLocalization.For(locale).GetString("Settings_NoTokenYetClickPh.PlaceholderText")
                .Should().NotContain("\u2014", "{0} must not use an em dash", locale);
        }
    }

    [Fact]
    public void Theme_names_come_from_the_resources_and_match_the_caption()
    {
        var viewModel = File.ReadAllText(
            Path.Combine(RepositoryFiles.Source, "AgentX.App", "ViewModels", "SettingsViewModel.cs"));
        viewModel.Should().NotContain("\"System Default\"")
            .And.Contain("GetString(\"Settings_ThemeDark\")")
            .And.Contain("GetString(\"Settings_ThemeLight\")")
            .And.Contain("GetString(\"Settings_ThemeSystemDefault\")");

        // The caption under the picker quotes the System Default name, so both say the same.
        foreach (var locale in Locales)
        {
            var localization = ReswLocalization.For(locale);
            localization.GetString("Settings_ChangesApplyImmediatelySystem.Text")
                .Should().Contain(localization.GetString("Settings_ThemeSystemDefault"), "in {0}", locale);
        }
    }

    [Fact]
    public void Settings_encryption_states_come_from_the_resources()
    {
        // The database encryption switch reported "Encryption is not enabled." in English in every
        // language. What an action did is covered for every view model by OutcomesArePlainWordsTests.
        var viewModel = ReadViewModel("SettingsViewModel.cs");

        var assignments = Regex.Matches(viewModel, @"\bEncryptionStatus\s*=(?!=)(?<value>[^;]*);");
        assignments.Should().HaveCountGreaterThan(4, "the scan must find the status assignments");
        foreach (Match assignment in assignments)
        {
            Regex.Replace(assignment.Groups["value"].Value, @"GetString\(""\w+""", "GetString(")
                .Should().NotContain("\"", "{0} must read its text from the localization service", assignment.Value.Trim());
        }
    }

    [Fact]
    public void Settings_reset_confirmation_says_what_the_reset_keeps()
    {
        // The dialog promised to restore every setting on the page, but the reset leaves the
        // theme, the language, the watch folders, the Local API token and the database
        // encryption as they are.
        var reset = ExtractMethod(ReadViewModel("SettingsViewModel.cs"), "private async Task ResetToDefaultsAsync()");
        reset.Should().NotContain("ThemeIndex")
            .And.NotContain("LanguageIndex")
            .And.NotContain("WatchFolders.")
            .And.NotContain("LocalApiToken =")
            .And.NotContain("Encryption");
        reset.Should().Contain("OpenAiApiKey = string.Empty")
            .And.Contain("AnthropicApiKey = string.Empty")
            .And.Contain("WebSearchApiKey = null");

        var message = ReswLocalization.For("en-US").GetString("Settings_ResetConfirmMessage");
        message.Should().NotContain("every setting")
            .And.Contain("clears the API keys and instance URL")
            .And.Contain("Your theme, language, watch folders, Local API token and database encryption stay as they are.");
    }

    [Fact]
    public void Sync_not_configured_hint_falls_back_to_the_english_resource()
    {
        var hint = ReswLocalization.For("en-US").GetString("Sync_NotConfiguredHint.Text");

        ReadView("SyncSettingsPage.xaml").Should().Contain(
            $"x:Uid=\"Sync_NotConfiguredHint\" Text=\"{hint}\"", "the XAML fallback is the en-US text");
        hint.Should().NotContain("synchronize your knowledge vault, collections, and settings");
    }

    [Theory]
    [InlineData("Settings_AddressInvalid")]
    [InlineData("Settings_KeyMissing")]
    [InlineData("ModelMgr_DownloadedSoFar")]
    [InlineData("Plugin_ProblemNeedsNewerApp")]
    [InlineData("Export_ConversationsSaved")]
    [InlineData("Inbox_PreviewsPartly")]
    [InlineData("Ops_FixRetryIndexingTitle")]
    [InlineData("Ops_FixEnableConnectorTitle")]
    [InlineData("Ops_DrillIn")]
    [InlineData("Chat_StoryLeadStaleMessages")]
    [InlineData("Chat_StoryRecall")]
    [InlineData("Chat_RecallUsed")]
    public void Templates_keep_every_placeholder_in_every_language(string key)
    {
        var english = Placeholders(ReswLocalization.For("en-US").GetString(key));
        english.Should().NotBeEmpty("{0} is a template", key);

        foreach (var locale in Locales)
        {
            Placeholders(ReswLocalization.For(locale).GetString(key))
                .Should().BeEquivalentTo(english, "{0} in {1} must fill the same values", key, locale);
        }
    }

    private static IReadOnlyList<string> Placeholders(string template) =>
        Regex.Matches(template, @"\{\d+\}").Select(match => match.Value).Distinct().ToList();

    [Fact]
    public void Backup_history_rows_show_the_translated_backup_type()
    {
        var xaml = ReadView("BackupRestorePage.xaml");

        xaml.Should().Contain($"Text=\"{{x:Bind {nameof(BackupHistoryItem.Kind)}}}\"");
        xaml.Should().NotContain("Text=\"{x:Bind BackupType}\"", "that is the stored type token");
    }

    [Fact]
    public void Workflow_categories_are_shown_by_their_translated_names()
    {
        var xaml = ReadView("WorkflowBuilderPage.xaml");

        // WorkflowListItem rows carry CategoryLabel.
        Regex.Matches(xaml, Regex.Escape($"Text=\"{{x:Bind {nameof(WorkflowListItem.CategoryLabel)}, Mode=OneWay}}\""))
            .Should().ContainSingle("the workflow list names the category");
        xaml.Should().NotMatchRegex("Text=\"\\{x:Bind Category[,}]", "that is the stored category");
        xaml.Should().Contain($"ItemsSource=\"{{x:Bind ViewModel.{nameof(WorkflowBuilderViewModel.CategoryOptions)}}}\"");
        xaml.Should().Contain(
            $"SelectedIndex=\"{{x:Bind ViewModel.{nameof(WorkflowBuilderViewModel.SelectedCategoryIndex)}, Mode=TwoWay}}\"");
        xaml.Should().NotContain("SelectedItem=\"{x:Bind ViewModel.EditCategory");
    }

    [Fact]
    public void Texts_that_name_something_keep_their_placeholder_in_every_language()
    {
        var keys = new[]
        {
            "Connector_DisconnectConfirmTitle",
            "WfBuilder_CopyOfTemplate",
            "WfBuilder_DeleteConfirmMessage",
            "WfBuilder_ExportStoredRunTitle",
            "Graph_ConnectionCount",
        };

        foreach (var locale in Locales)
        {
            var localization = ReswLocalization.For(locale);
            foreach (var key in keys)
            {
                localization.GetString(key, "[[name]]").Should().Contain(
                    "[[name]]", "the {0} text of {1} must show the name it is given", locale, key);
            }
        }
    }

    private static string ReadView(string fileName) =>
        File.ReadAllText(Path.Combine(RepositoryFiles.Source, "AgentX.App", "Views", fileName));

    private static string ReadViewModel(string fileName) =>
        File.ReadAllText(Path.Combine(RepositoryFiles.Source, "AgentX.App", "ViewModels", fileName));

    /// <summary>Returns the method starting at <paramref name="signature"/>, up to its closing brace.</summary>
    private static string ExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"the source declares {signature}");

        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}' && --depth == 0)
            {
                return source[start..(i + 1)];
            }
        }

        throw new InvalidOperationException($"Unbalanced braces after {signature}.");
    }
}
