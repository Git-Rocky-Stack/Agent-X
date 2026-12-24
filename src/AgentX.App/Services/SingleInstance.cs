using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace AgentX.App.Services;

/// <summary>
/// Lets one Agent-X run for each data folder. A second copy would write to the same database and
/// settings and find the local API's port and the hotkeys taken, so it asks the first one to show
/// its window, and ends.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const uint AnyProcess = uint.MaxValue;

    private readonly Mutex _running;
    private readonly EventWaitHandle _show;
    private readonly EventWaitHandle _shown;
    private RegisteredWaitHandle? _requests;

    public SingleInstance(string dataFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataFolder);

        // Without rules of their own, the ones of a copy started as administrator would be closed to
        // the same user's next start.
        var user = WindowsIdentity.GetCurrent().User!;
        var toRun = new MutexSecurity();
        toRun.AddAccessRule(new MutexAccessRule(user, MutexRights.FullControl, AccessControlType.Allow));
        var toAsk = new EventWaitHandleSecurity();
        toAsk.AddAccessRule(new EventWaitHandleAccessRule(user, EventWaitHandleRights.FullControl, AccessControlType.Allow));

        var name = NameFor(dataFolder);
        _running = MutexAcl.Create(initiallyOwned: false, name + "-running", out _, toRun);
        _show = EventWaitHandleAcl.Create(initialState: false, EventResetMode.AutoReset, name + "-show", out _, toAsk);
        _shown = EventWaitHandleAcl.Create(initialState: false, EventResetMode.AutoReset, name + "-shown", out _, toAsk);
    }

    internal static string NameFor(string dataFolder)
    {
        var folder = Encoding.UTF8.GetBytes(Path.GetFullPath(dataFolder).ToUpperInvariant());
        return $@"Local\Agent-X-{Convert.ToHexString(SHA256.HashData(folder))[..16]}";
    }

    /// <summary>
    /// True when this process is the one to run. False when another one is running: it has shown its
    /// window, or gave no answer within <paramref name="patience"/>. One that is closing gives none,
    /// and this process takes over as soon as it has ended. Windows takes the right to run back from
    /// a thread that ends, so call this on the main thread.
    /// </summary>
    public bool TryStart(TimeSpan patience)
    {
        try
        {
            if (_running.WaitOne(TimeSpan.Zero)) return true;

            // Windows lets a window come to the front only when the process the user started allows it.
            AllowSetForegroundWindow(AnyProcess);
            _show.Set();
            if (WaitHandle.WaitAny([_shown, _running], patience) != 1) return false;
        }
        catch (AbandonedMutexException)
        {
            // The other process ended while it held the right to run, as every one does.
        }

        _show.Reset();
        return true;
    }

    /// <summary>
    /// Calls <paramref name="show"/>, on a thread of the pool, each time another copy was started.
    /// It answers with <see cref="WindowShown"/>, or not at all when the app is closing.
    /// </summary>
    public void OnStartedAgain(Action show)
    {
        ArgumentNullException.ThrowIfNull(show);
        _requests = ThreadPool.RegisterWaitForSingleObject(
            _show, (_, _) => show(), state: null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Tells the copy that asked that the window is there.</summary>
    public void WindowShown() => _shown.Set();

    public void Dispose()
    {
        _requests?.Unregister(null);
        _running.Dispose();
        _show.Dispose();
        _shown.Dispose();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
