using WireBound.Platform.Abstract.Models;

namespace WireBound.Core.Models;

/// <summary>
/// Combined system statistics snapshot (CPU, Memory, and optionally GPU)
/// </summary>
public class SystemStats
{
    /// <summary>
    /// Timestamp when stats were captured
    /// </summary>
    public DateTime Timestamp { get; set; } = DateTime.Now;

    /// <summary>
    /// CPU statistics
    /// </summary>
    public CpuStats Cpu { get; set; } = new();

    /// <summary>
    /// Memory statistics
    /// </summary>
    public MemoryStats Memory { get; set; } = new();

    /// <summary>
    /// Disk activity statistics
    /// </summary>
    public DiskStats Disk { get; set; } = new();

    /// <summary>Live GPU readings. Null until the first system poll.</summary>
    public IReadOnlyList<GpuAdapterInfo>? GpuAdapters { get; init; }
}
