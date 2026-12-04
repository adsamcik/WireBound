using WireBound.Platform.Abstract.Models;

namespace WireBound.Platform.Abstract.Services;

/// <summary>
/// Platform-specific provider for disk activity information (reads, writes, busy time).
/// </summary>
public interface IDiskInfoProvider
{
    /// <summary>
    /// Get current activity for individual drives and the whole system from a single poll.
    /// </summary>
    DiskInfoData GetDiskInfo();

    /// <summary>
    /// Whether disk activity (busy %) monitoring is supported on this platform.
    /// </summary>
    bool SupportsActivityPercent { get; }
}
