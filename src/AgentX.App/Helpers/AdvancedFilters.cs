using AgentX.Core.Services.Localization;

namespace AgentX.App.Helpers;

/// <summary>The key a page keeps its rarer filters behind.</summary>
public static class AdvancedFilters
{
    /// <summary>How many of the filters behind the key are set.</summary>
    public static int Count(params bool[] areSet) => areSet.Count(isSet => isSet);

    /// <summary>What the key is called: "Advanced", or "Advanced (2)" while two of its filters are set.</summary>
    public static string Label(ILocalizationService localization, int count) => count == 0
        ? localization.GetString("Filters_Advanced")
        : localization.GetString("Filters_AdvancedCount", count);
}
