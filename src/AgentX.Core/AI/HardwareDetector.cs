using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;
using AgentX.Core.AI.Models;
using Serilog;

namespace AgentX.Core.AI;

/// <summary>
/// Reads the hardware from Windows: graphics adapters through DXGI, WMI and the registry
/// (<see cref="GpuMemoryReader"/>), processor and neural processor through WMI, RAM from the kernel.
/// </summary>
public sealed partial class HardwareDetector : IHardwareDetector
{
    private readonly ILogger _logger = Log.ForContext<HardwareDetector>();
    private readonly SemaphoreSlim _reading = new(1, 1);
    private HardwareCapability? _known;

    /// <inheritdoc />
    public Task<HardwareCapability> DetectAsync(CancellationToken ct = default) => ReadAsync(again: false, ct);

    /// <inheritdoc />
    public Task<HardwareCapability> RescanAsync(CancellationToken ct = default) => ReadAsync(again: true, ct);

    private async Task<HardwareCapability> ReadAsync(bool again, CancellationToken ct)
    {
        await _reading.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_known is null || again)
            {
                // WMI answers slowly and on the calling thread.
                _known = await Task.Run(ReadDevices, ct).ConfigureAwait(false);
                _logger.Information(
                    "Hardware: GPU {GpuName} with {GpuVram}, CPU {CpuName} with {CpuCores} cores, NPU {NpuName}",
                    _known.GpuName, _known.GpuVramFormatted, _known.CpuName, _known.CpuCores, _known.NpuName);
            }

            var (total, available) = SystemMemory.Read();
            return _known with { TotalRamBytes = total, AvailableRamBytes = available };
        }
        finally
        {
            _reading.Release();
        }
    }

    private HardwareCapability ReadDevices()
    {
        var (gpuName, gpuMemory) = ReadGpu();
        var (cpuName, cpuCores) = ReadCpu();
        var npuName = ReadNpu();

        return new HardwareCapability
        {
            GpuName = gpuName,
            GpuVramBytes = gpuMemory,
            CpuName = cpuName,
            CpuCores = cpuCores,
            HasNpu = npuName.Length > 0,
            NpuName = npuName,
        };
    }

    private (string Name, long Memory) ReadGpu()
    {
        try
        {
            var adapters = GpuMemoryReader.ReadAdapters(_logger);
            foreach (var adapter in adapters)
            {
                _logger.Debug("Graphics adapter {Name} with {Bytes} bytes", adapter.Name, adapter.VramBytes);
            }

            return ChooseGpu(adapters);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The graphics adapters could not be read");
            return (string.Empty, 0);
        }
    }

    /// <summary>The first processor; a second socket is rare in a desktop computer.</summary>
    private (string Name, int Cores) ReadCpu()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores FROM Win32_Processor");
            using var results = searcher.Get();
            foreach (var cpu in results)
            {
                using (cpu)
                {
                    return (
                        cpu["Name"]?.ToString()?.Trim() ?? string.Empty,
                        Convert.ToInt32(cpu["NumberOfCores"] ?? 0, CultureInfo.InvariantCulture));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The processor could not be read");
        }

        return (string.Empty, 0);
    }

    /// <summary>
    /// The neural processor's name, or nothing. Windows lists Intel's as "Intel(R) AI Boost" or
    /// "Neural Processing Unit" and Qualcomm's as "Hexagon NPU".
    /// </summary>
    private string ReadNpu()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name FROM Win32_PnPEntity WHERE " +
                "Name LIKE '%Neural%' OR Name LIKE '%NPU%' OR Name LIKE '%AI Boost%' OR Name LIKE '%AI Engine%'");
            using var results = searcher.Get();
            foreach (var device in results)
            {
                using (device)
                {
                    if (device["Name"]?.ToString() is { } name && IsNpuName(name))
                    {
                        return name.Trim();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The neural processor could not be read");
        }

        return string.Empty;
    }

    /// <summary>
    /// The device query matches "NPU" anywhere, which also finds every "Input" device, so the
    /// name has to carry it as a word of its own, or one of the vendors' names for the part.
    /// </summary>
    internal static bool IsNpuName(string deviceName) => NpuNamePattern().IsMatch(deviceName);

    [GeneratedRegex(@"\bNPU\b|\bNeural (Processing|Processor)|\bAI (Boost|Engine)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NpuNamePattern();

    /// <summary>Less than this is what a processor's own graphics set aside for the screen.</summary>
    private const long SmallestCardMemory = 1_000_000_000;

    /// <summary>
    /// The adapter models run on: the one with the most memory of its own. Without any, the
    /// graphics built into the processor are named, with no video memory.
    /// </summary>
    internal static (string Name, long VramBytes) ChooseGpu(IReadOnlyList<GpuMemoryReader.VideoAdapter> adapters)
    {
        var chosen = adapters
            .Select(adapter => (adapter.Name, OwnMemory: IsIntegratedGpu(adapter.Name) || adapter.VramBytes < SmallestCardMemory
                ? 0
                : adapter.VramBytes))
            .OrderByDescending(adapter => adapter.OwnMemory)
            .ThenBy(adapter => IsStandIn(adapter.Name))
            .FirstOrDefault();

        return (chosen.Name ?? string.Empty, chosen.OwnMemory);
    }

    /// <summary>
    /// Tells graphics built into the processor by their name. DXGI settles it on a normal desktop;
    /// this is for the figures that stand in when DXGI does not answer.
    /// </summary>
    private static bool IsIntegratedGpu(string gpuName) =>
        IsStandIn(gpuName) || IntegratedNamePattern().IsMatch(gpuName);

    /// <summary>A driver without a graphics card behind it: Windows' own, or a virtual display's.</summary>
    private static bool IsStandIn(string gpuName) =>
        gpuName.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase)
        || gpuName.Contains("Virtual", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\bIntel\b.*(\bUHD\b|\bHD Graphics\b|\bIris\b|\(R\) Graphics$|Arc\(TM\) Graphics$)|\bRadeon(\(TM\))? Graphics$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntegratedNamePattern();
}
