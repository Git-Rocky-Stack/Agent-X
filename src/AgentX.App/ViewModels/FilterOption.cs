namespace AgentX.App.ViewModels;

/// <summary>
/// An entry of a filter drop-down. A drop-down shows, and a screen reader says, its
/// <see cref="ToString"/>.
/// </summary>
/// <param name="Value">What the entry filters by; null for the entry that filters nothing out.</param>
/// <param name="Name">What the entry is called.</param>
/// <param name="DocumentCount">How many documents it covers, when that is known.</param>
public sealed record FilterOption<T>(T? Value, string Name, int? DocumentCount = null)
{
    public override string ToString() => DocumentCount is { } count ? $"{Name} ({count})" : Name;
}
