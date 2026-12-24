using AgentX.Core.AI.Models;

namespace AgentX.Core.AI;

/// <summary>
/// Finds out what the computer has for running AI models: graphics card and its memory,
/// processor, RAM and neural processor.
/// </summary>
public interface IHardwareDetector
{
    /// <summary>
    /// The hardware as it was first read, which takes a second or two, with the RAM that is free now.
    /// </summary>
    Task<HardwareCapability> DetectAsync(CancellationToken ct = default);

    /// <summary>Reads all of it again, after a card was added or a driver installed.</summary>
    Task<HardwareCapability> RescanAsync(CancellationToken ct = default);
}
