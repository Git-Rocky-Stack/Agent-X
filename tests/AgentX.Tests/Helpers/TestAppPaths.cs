using AgentX.Core.Helpers;

namespace AgentX.Tests.Helpers;

/// <summary>App paths below a folder of the test's own, so nothing is written into the real profile.</summary>
internal sealed class TestAppPaths(string root) : IAppPathService
{
    public string GetAppDataPath() => Directory.CreateDirectory(root).FullName;

    public string GetTempPath() => Directory.CreateDirectory(Path.Combine(root, "Temp")).FullName;
}
