using System.Diagnostics;
using Serilog;

namespace AgentX.App.Helpers;

/// <summary>Shows a document's file in Windows Explorer.</summary>
public static class FileExplorer
{
    /// <summary>
    /// Opens the folder <paramref name="filePath"/> is in, with the file selected. Returns false
    /// when there is no such file, so the page can say so.
    /// </summary>
    public static bool Show(string? filePath)
    {
        if (!File.Exists(filePath))
        {
            Log.Warning("File to show in its folder not found: {FilePath}", filePath);
            return false;
        }

        using var explorer = Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{filePath}\"",
            UseShellExecute = true
        });
        return true;
    }
}
