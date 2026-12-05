namespace WireBound.Platform.Abstract.Services;

public readonly record struct NetworkInterfaceCounters(long BytesReceived, long BytesSent, bool IsUp);

/// <summary>Optional bulk counters and change notifications for the local network interfaces.</summary>
public interface INetworkInterfaceTableProvider
{
    bool IsSupported { get; }
    bool WatchesTopology { get; }
    long TopologyVersion { get; }

    /// <summary>Replaces the destination with counters keyed by persistent interface ID.</summary>
    bool TryRead(Dictionary<Guid, NetworkInterfaceCounters> destination);
}
