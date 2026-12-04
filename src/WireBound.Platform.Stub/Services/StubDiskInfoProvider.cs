using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Stub.Services;

/// <summary>Disk provider for unsupported platforms.</summary>
public sealed class StubDiskInfoProvider : IDiskInfoProvider
{
    public DiskInfoData GetDiskInfo() => new();

    public bool SupportsActivityPercent => false;
}
