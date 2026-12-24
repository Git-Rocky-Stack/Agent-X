namespace AgentX.App.Helpers;

public static partial class PageViewModelFactory
{
    /// <summary>
    /// Creates <typeparamref name="T"/> with the application's services. Kept out of the
    /// file AgentX.Tests links, because it reaches the real App host.
    /// </summary>
    public static T Create<T>() where T : class => Create<T>(App.Host.Services);
}
