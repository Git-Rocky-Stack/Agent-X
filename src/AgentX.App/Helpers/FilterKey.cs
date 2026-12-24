namespace AgentX.App.Helpers;

/// <summary>
/// Which key of a filter bank is lit. The keys are bound to the filter itself, so they also
/// follow a filter that was cleared, restored from a saved search or widened to show a document.
/// </summary>
public static class FilterKey
{
    /// <summary>Lights the key that filters nothing out.</summary>
    public static bool IsOpen(string? filter) => string.IsNullOrEmpty(filter);

    /// <summary>Lights the key that filters by <paramref name="value"/>.</summary>
    public static bool IsLit(string? filter, string value) => string.Equals(filter, value, StringComparison.Ordinal);

    /// <summary>The filter a key stands for: its Tag, or null when the Tag is empty.</summary>
    public static string? ValueOf(object? key) =>
        key is Microsoft.UI.Xaml.FrameworkElement { Tag: string { Length: > 0 } value } ? value : null;
}
