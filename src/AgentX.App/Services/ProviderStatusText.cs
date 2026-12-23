using AgentX.Core.AI;
using AgentX.Core.Services.Localization;

namespace AgentX.App.Services;

/// <summary>
/// Status and advice text that names the active AI provider, shared by the status strip, the tray
/// icon, the dashboard and chat so they say the same thing, in the user's language.
/// </summary>
public static class ProviderStatusText
{
    /// <summary>What the provider is called when it has no display name.</summary>
    public static string GenericName(ILocalizationService localization) =>
        localization.GetString("Provider_GenericName");

    /// <summary>
    /// What the provider is called on screen: the built-in model in the user's language, a product
    /// by its own name, and <see cref="GenericName"/> when it has none.
    /// </summary>
    public static string NameOf(ILocalizationService localization, string? providerId, string? displayName)
    {
        if (string.Equals(providerId?.Trim(), "local", StringComparison.OrdinalIgnoreCase))
        {
            return localization.GetString("Provider_BuiltIn");
        }

        return string.IsNullOrWhiteSpace(displayName) ? GenericName(localization) : displayName;
    }

    /// <summary>The provider is reachable. Names the active model, or the provider when none is named.</summary>
    public static string Connected(ILocalizationService localization, string name) =>
        localization.GetString("Provider_ConnectedModel", name);

    /// <summary>The provider cannot be reached.</summary>
    public static string NotAvailable(ILocalizationService localization, string providerName) =>
        localization.GetString("Provider_NotAvailable", providerName);

    /// <summary>
    /// What to check when the provider cannot answer: the built-in model and free memory, Ollama and
    /// its address, or the cloud provider's API key and the network.
    /// </summary>
    public static string CheckHint(ILocalizationService localization, string? providerId, string? providerName)
    {
        var id = providerId?.Trim().ToLowerInvariant();
        switch (id)
        {
            case "local":
                return localization.GetString("Provider_CheckLocal");

            case "ollama":
                return localization.GetString("Provider_CheckOllama");

            case "openai":
            case "anthropic":
                var name = string.IsNullOrWhiteSpace(providerName) ? id : providerName;
                return localization.GetString("Provider_CheckCloud", name);

            default:
                return localization.GetString("Provider_CheckGeneric");
        }
    }

    /// <summary>What to check when the active provider cannot answer.</summary>
    public static string CheckHint(ILocalizationService localization, IAiService aiService)
    {
        var (providerId, displayName) = IdentityOf(aiService);
        return CheckHint(localization, providerId, displayName);
    }

    /// <summary>The active provider's id and product name, or nulls before the AI service is ready.</summary>
    public static (string? ProviderId, string? DisplayName) IdentityOf(IAiService aiService)
    {
        try
        {
            var provider = aiService.ActiveProvider;
            return (provider?.ProviderId, string.IsNullOrWhiteSpace(provider?.DisplayName) ? null : provider.DisplayName);
        }
        catch (InvalidOperationException)
        {
            return (null, null); // not initialized yet
        }
    }

    /// <summary>
    /// The tray icon's tooltip, for example "Agent-X: Connected, llama3.2, documents: 42". The model is
    /// named only while connected, and the document count only when there are documents.
    /// </summary>
    public static string TrayTooltip(ILocalizationService localization, bool isConnected, string? modelName, long documentCount)
    {
        var parts = new List<string>
        {
            isConnected
                ? localization.GetString("Provider_TrayConnected")
                : localization.GetString("Provider_TrayDisconnected")
        };

        if (isConnected && !string.IsNullOrEmpty(modelName))
        {
            parts.Add(modelName);
        }

        if (documentCount > 0)
        {
            parts.Add(localization.GetString("Provider_TrayDocuments", documentCount));
        }

        return $"Agent-X: {string.Join(", ", parts)}";
    }
}
