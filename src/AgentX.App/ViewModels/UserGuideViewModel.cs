using System.Collections.ObjectModel;
using AgentX.App.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>
/// ViewModel for the User Guide page.
/// Exposes a collection of guide sections that the view renders via a DataTemplateSelector.
/// </summary>
public partial class UserGuideViewModel : ObservableObject
{
    /// <summary>
    /// All user guide sections in display order.
    /// </summary>
    public ObservableCollection<UserGuideSection> Sections { get; }

    public UserGuideViewModel()
    {
        Sections = new ObservableCollection<UserGuideSection>
        {
            // ===============================================================
            // WELCOME & OVERVIEW
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_Welcome_Title",
                TemplateKey: "WelcomeTemplate",
                DisplayOrder: 1
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_GettingStarted_Title",
                TemplateKey: "GettingStartedTemplate",
                DisplayOrder: 2
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Dashboard_Title",
                TemplateKey: "DashboardTemplate",
                DisplayOrder: 3
            ),

            // ===============================================================
            // GETTING STARTED TUTORIALS (NEW)
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_FirstChat_Title",
                TemplateKey: "FirstChatTemplate",
                DisplayOrder: 4
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_FirstDocument_Title",
                TemplateKey: "FirstDocumentTemplate",
                DisplayOrder: 5
            ),

            // ===============================================================
            // CORE FEATURES
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_AiChat_Title",
                TemplateKey: "AiChatTemplate",
                DisplayOrder: 6
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_AskYourFiles_Title",
                TemplateKey: "AskYourFilesTemplate",
                DisplayOrder: 7
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_QuickActions_Title",
                TemplateKey: "QuickActionsTemplate",
                DisplayOrder: 8
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_KnowledgeVault_Title",
                TemplateKey: "KnowledgeVaultTemplate",
                DisplayOrder: 9
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Collections_Title",
                TemplateKey: "CollectionsTemplate",
                DisplayOrder: 10
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_KnowledgeGraph_Title",
                TemplateKey: "KnowledgeGraphTemplate",
                DisplayOrder: 11
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_SemanticSearch_Title",
                TemplateKey: "SemanticSearchTemplate",
                DisplayOrder: 12
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Comparison_Title",
                TemplateKey: "ComparisonTemplate",
                DisplayOrder: 13
            ),

            // ===============================================================
            // RESEARCH & WEB (NEW SECTIONS)
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_WebSearch_Title",
                TemplateKey: "WebSearchTemplate",
                DisplayOrder: 14
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_WebImport_Title",
                TemplateKey: "WebImportTemplate",
                DisplayOrder: 15
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Citations_Title",
                TemplateKey: "CitationsTemplate",
                DisplayOrder: 16
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_BrowserExtension_Title",
                TemplateKey: "BrowserExtensionTemplate",
                DisplayOrder: 17
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_MobileCompanion_Title",
                TemplateKey: "MobileCompanionTemplate",
                DisplayOrder: 18
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Inbox_Title",
                TemplateKey: "InboxTemplate",
                DisplayOrder: 19
            ),

            // ===============================================================
            // DOCUMENT MANAGEMENT (NEW)
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_Annotations_Title",
                TemplateKey: "AnnotationsTemplate",
                DisplayOrder: 20
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_AudioTranscription_Title",
                TemplateKey: "AudioTranscriptionTemplate",
                DisplayOrder: 21
            ),

            // ===============================================================
            // PAST SELF AND REPORTS
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_PastSelf_Title",
                TemplateKey: "PastSelfTemplate",
                DisplayOrder: 22
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_WeeklyDigest_Title",
                TemplateKey: "WeeklyDigestTemplate",
                DisplayOrder: 23
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Analytics_Title",
                TemplateKey: "AnalyticsTemplate",
                DisplayOrder: 24
            ),

            // ===============================================================
            // AUTOMATION (NEW SECTIONS)
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_Workflows_Title",
                TemplateKey: "WorkflowsTemplate",
                DisplayOrder: 25
            ),

            // ===============================================================
            // CONFIGURATION
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_ModelManager_Title",
                TemplateKey: "ModelManagerTemplate",
                DisplayOrder: 26
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_HardwareAdvisor_Title",
                TemplateKey: "HardwareAdvisorTemplate",
                DisplayOrder: 27
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Settings_Title",
                TemplateKey: "SettingsTemplate",
                DisplayOrder: 28
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_WorkspaceProfiles_Title",
                TemplateKey: "WorkspaceProfilesTemplate",
                DisplayOrder: 29
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Plugins_Title",
                TemplateKey: "PluginsTemplate",
                DisplayOrder: 30
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Integrations_Title",
                TemplateKey: "IntegrationsTemplate",
                DisplayOrder: 31
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Sync_Title",
                TemplateKey: "SyncTemplate",
                DisplayOrder: 32
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Operations_Title",
                TemplateKey: "OperationsTemplate",
                DisplayOrder: 33
            ),

            // ===============================================================
            // POWER USER
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_CommandPalette_Title",
                TemplateKey: "CommandPaletteTemplate",
                DisplayOrder: 34
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_KeyboardShortcuts_Title",
                TemplateKey: "KeyboardShortcutsTemplate",
                DisplayOrder: 35
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_AdvancedQueries_Title",
                TemplateKey: "AdvancedQueriesTemplate",
                DisplayOrder: 36
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_PerformanceTuning_Title",
                TemplateKey: "PerformanceTuningTemplate",
                DisplayOrder: 37
            ),

            // ===============================================================
            // REFERENCE
            // ===============================================================

            new UserGuideSection(
                TitleKey: "UserGuide_FileFormats_Title",
                TemplateKey: "SupportedFileFormatsTemplate",
                DisplayOrder: 38
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Export_Title",
                TemplateKey: "ExportTemplate",
                DisplayOrder: 39
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_BackupRestore_Title",
                TemplateKey: "BackupRestoreTemplate",
                DisplayOrder: 40
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Troubleshooting_Title",
                TemplateKey: "TroubleshootingTemplate",
                DisplayOrder: 41
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_Privacy_Title",
                TemplateKey: "PrivacyAndSecurityTemplate",
                DisplayOrder: 42
            ),

            new UserGuideSection(
                TitleKey: "UserGuide_GettingHelp_Title",
                TemplateKey: "GettingHelpTemplate",
                DisplayOrder: 43
            )
        };
    }
}
