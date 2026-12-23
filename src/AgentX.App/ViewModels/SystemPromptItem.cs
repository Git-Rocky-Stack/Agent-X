using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>
/// Represents a system prompt for selection in the UI.
/// </summary>
public class SystemPromptItem : ObservableObject
{
    private bool _isFavorite;

    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string Category { get; set; } = "General";

    public bool IsFavorite
    {
        get => _isFavorite;
        set => SetProperty(ref _isFavorite, value);
    }

    public bool IsBuiltIn { get; set; }

    /// <summary>What a screen reader says for this row.</summary>
    public override string ToString() => Name;
}
