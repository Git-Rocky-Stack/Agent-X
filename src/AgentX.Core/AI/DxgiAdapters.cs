using System.Runtime.InteropServices;
using Serilog;

namespace AgentX.Core.AI;

/// <summary>
/// Asks DXGI, the graphics layer of Windows, how much memory each graphics adapter has of its own.
/// The figure a driver writes to the registry does not tell: for graphics built into the processor
/// it is the share of the computer's RAM they may borrow, which can be larger than any card's.
/// </summary>
internal static class DxgiAdapters
{
    private const int NotFound = unchecked((int)0x887A0002);

    /// <summary>An adapter as DXGI describes it.</summary>
    internal sealed record Adapter(string Name, uint VendorId, uint DeviceId, long OwnMemoryBytes);

    /// <summary>The adapters, or an empty list where DXGI is missing or does not answer.</summary>
    internal static IReadOnlyList<Adapter> Read(ILogger logger)
    {
        var adapters = new List<Adapter>();
        if (!OperatingSystem.IsWindows())
        {
            return adapters;
        }

        try
        {
            var factoryId = typeof(IDXGIFactory1).GUID;
            Marshal.ThrowExceptionForHR(CreateDXGIFactory1(in factoryId, out var factory));
            try
            {
                for (var index = 0u; ; index++)
                {
                    var result = factory.EnumAdapters1(index, out var adapter);
                    if (result == NotFound)
                    {
                        break;
                    }

                    Marshal.ThrowExceptionForHR(result);
                    try
                    {
                        Marshal.ThrowExceptionForHR(adapter.GetDesc1(out var description));
                        adapters.Add(new Adapter(
                            description.Description,
                            description.VendorId,
                            description.DeviceId,
                            (long)description.DedicatedVideoMemory));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(adapter);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch (Exception ex) when (ex is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidCastException)
        {
            logger.Debug(ex, "DXGI did not list the graphics adapters");
        }

        return adapters;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1 factory);

    // The methods nothing here calls only hold their places in the interfaces' method tables.
    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void EnumAdapters();
        void MakeWindowAssociation();
        void GetWindowAssociation();
        void CreateSwapChain();
        void CreateSoftwareAdapter();

        [PreserveSig]
        int EnumAdapters1(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter1 adapter);
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void EnumOutputs();
        void GetDesc();
        void CheckInterfaceSupport();

        [PreserveSig]
        int GetDesc1(out AdapterDescription description);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDescription
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;

        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
        public uint Flags;
    }
}
