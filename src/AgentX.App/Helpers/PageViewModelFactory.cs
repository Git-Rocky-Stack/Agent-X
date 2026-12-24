using Microsoft.Extensions.DependencyInjection;

namespace AgentX.App.Helpers;

/// <summary>
/// Creates every view model of the app.
/// <para>
/// The root provider keeps a reference to every transient IDisposable it creates until shutdown,
/// and the Frame caches at most ten pages, so a view model from the container would outlive each
/// evicted page. ActivatorUtilities builds it with services from the same provider and records
/// nothing: it lives exactly as long as the page that holds it, and needs no registration.
/// </para>
/// <para>
/// A view model that listens to a singleton is held by it, and the Frame says nothing when it
/// evicts a page. ChatPage and KnowledgeVaultPage therefore dispose the view model of the page
/// they replace. Work that the user started, such as a download or a workflow run, goes on when
/// its page is left, so a view model does not implement IDisposable to stop it.
/// </para>
/// </summary>
public static partial class PageViewModelFactory
{
    /// <summary>
    /// Creates <typeparamref name="T"/> from <paramref name="services"/>, untracked.
    /// </summary>
    public static T Create<T>(IServiceProvider services) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return ActivatorUtilities.CreateInstance<T>(services);
    }
}
