using AgentX.App.Services;
using AgentX.Core.Helpers;

namespace AgentX.App;

/// <summary>
/// Starts the app, unless another copy runs on the same data folder. That one shows its window, and
/// this process ends before the interface starts: ending from inside Application.Start is a crash on
/// Windows older than 11 24H2.
/// </summary>
public static class Program
{
    // Held until the process ends.
    internal static readonly SingleInstance Instance = new(PathHelper.AppDataRoot);

    [STAThread]
    private static void Main()
    {
        // Before the log and the database are opened. One that is closing is given the time it may take.
        if (Instance.TryStart(App.ShutdownLimit + TimeSpan.FromSeconds(5)))
        {
            XamlGeneratedProgram.XamlGeneratedMain();
        }
    }
}
