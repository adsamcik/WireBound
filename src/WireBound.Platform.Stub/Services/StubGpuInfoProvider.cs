using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Stub.Services;

public sealed class StubGpuInfoProvider : IGpuInfoProvider
{
    public IReadOnlyList<GpuAdapterInfo> GetAdapters() => [];

    public void StopSampling() { }
}
