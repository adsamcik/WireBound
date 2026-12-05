using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Stub.Services;

public sealed class StubNetworkInterfaceTableProvider : INetworkInterfaceTableProvider
{
    public bool IsSupported => false;
    public bool WatchesTopology => false;
    public long TopologyVersion => 0;

    public bool TryRead(Dictionary<Guid, NetworkInterfaceCounters> destination)
    {
        destination.Clear();
        return false;
    }
}
