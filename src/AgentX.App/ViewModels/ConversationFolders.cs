using AgentX.Core.Services.Localization;

namespace AgentX.App.ViewModels;

/// <summary>
/// The folders a conversation can be in: four that are always offered, and any the user names.
/// The four are stored under their English names and shown in the user's language.
/// </summary>
public static class ConversationFolders
{
    private static readonly string[] AlwaysOffered = ["Work", "Research", "Personal", "Archive"];

    /// <summary>The folders to choose from: the four, then those in use besides.</summary>
    public static IReadOnlyList<string> Offered(IEnumerable<string> inUse) =>
    [
        .. AlwaysOffered,
        .. inUse.Except(AlwaysOffered, StringComparer.OrdinalIgnoreCase)
    ];

    /// <summary>What a folder is called on screen.</summary>
    public static string NameOf(string folder, ILocalizationService localization) => folder switch
    {
        "Work" => localization.GetString("Chat_FolderWork"),
        "Research" => localization.GetString("Chat_FolderResearch"),
        "Personal" => localization.GetString("Chat_FolderPersonal"),
        "Archive" => localization.GetString("Chat_FolderArchive"),
        _ => folder
    };

    /// <summary>
    /// The folder a typed name stands for: one that exists when its name is the one typed, so
    /// "work" does not become a second folder beside "Work".
    /// </summary>
    public static string Named(string typed, IEnumerable<string> offered, ILocalizationService localization)
    {
        var name = typed.Trim();
        return offered.FirstOrDefault(folder =>
            string.Equals(folder, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(NameOf(folder, localization), name, StringComparison.CurrentCultureIgnoreCase)) ?? name;
    }
}
