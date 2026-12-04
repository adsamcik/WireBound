using WireBound.Platform.Abstract.Models;

namespace WireBound.Platform.Abstract.Services;

public interface IGpuInfoProvider
{
    IReadOnlyList<GpuAdapterInfo> GetAdapters();

    /// <summary>Release sampling state on the polling thread when live GPU data is no longer needed.</summary>
    void StopSampling();
}
