using System.Runtime.InteropServices;

namespace AgentX.Core.AI;

/// <summary>The computer's RAM: how much there is, and how much of it is free at this moment.</summary>
internal static class SystemMemory
{
    /// <summary>Both figures in bytes, or zeros when the system does not answer.</summary>
    internal static (long Total, long Available) Read()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, 0);
        }

        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            return (0, 0);
        }

        // Windows keeps a little for the firmware, so 64 GB would read as 63. The modules say 64.
        var total = GetPhysicallyInstalledSystemMemory(out var installedKilobytes)
            ? installedKilobytes * 1024
            : (long)status.TotalPhysical;
        return (total, (long)status.AvailablePhysical);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out long totalKilobytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    /// <summary>MEMORYSTATUSEX.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
}
