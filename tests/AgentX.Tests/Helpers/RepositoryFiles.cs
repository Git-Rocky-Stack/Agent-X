namespace AgentX.Tests.Helpers;

/// <summary>Where the repository stands, for the tests that read its files instead of running its code.</summary>
internal static class RepositoryFiles
{
    /// <summary>The folder that holds AgentX.sln.</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>The repository's src folder.</summary>
    public static string Source { get; } = Path.Combine(Root, "src");

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgentX.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("AgentX.sln is in no folder above " + AppContext.BaseDirectory);
    }
}
