namespace AgentX.App.Models;

/// <summary>
/// Represents a single section in the User Guide.
/// Each section has a localized title, a template key for DataTemplate resolution,
/// and a display order for sorting.
/// </summary>
/// <param name="TitleKey">The x:Uid of the section's title, which also names it in the contents list.</param>
/// <param name="TemplateKey">Resource key for the DataTemplate to render this section.</param>
/// <param name="DisplayOrder">Sort order (lower values appear first).</param>
public record UserGuideSection(
    string TitleKey,
    string TemplateKey,
    int DisplayOrder)
{
    /// <summary>The title in the UI language, set by the page for the contents list.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>What a screen reader says for the section's row in the contents list.</summary>
    public override string ToString() => Title;
}
