namespace WireBound.Platform.Abstract.Models;

/// <summary>One adapter's current measurements. Each null metric is unavailable.</summary>
public sealed record GpuAdapterInfo(
    string Id,
    string Name,
    double? UtilizationPercent,
    long? VideoMemoryUsedBytes,
    long? VideoMemoryTotalBytes);
