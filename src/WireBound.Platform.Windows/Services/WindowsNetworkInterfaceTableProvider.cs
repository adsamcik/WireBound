using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Windows.Services;

/// <summary>Reads all interface counters in one IP Helper call.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsNetworkInterfaceTableProvider : INetworkInterfaceTableProvider, IDisposable
{
    private const ushort UnspecifiedFamily = 0;
    private const uint Up = 1;
    private readonly ChangeCallback _onChange;
    private nint _interfaces;
    private nint _routes;
    private nint _addresses;
    private long _topologyVersion;

    public WindowsNetworkInterfaceTableProvider()
    {
        // Callbacks must finish independently of the poller and cancellation.
        _onChange = (_, _, _) => Interlocked.Increment(ref _topologyVersion);
        NotifyIpInterfaceChange(UnspecifiedFamily, _onChange, 0, false, out _interfaces);
        NotifyRouteChange2(UnspecifiedFamily, _onChange, 0, false, out _routes);
        NotifyUnicastIpAddressChange(UnspecifiedFamily, _onChange, 0, false, out _addresses);
    }

    public bool IsSupported => true;
    public bool WatchesTopology => _interfaces != 0 && _routes != 0 && _addresses != 0;
    public long TopologyVersion => Volatile.Read(ref _topologyVersion);

    public unsafe bool TryRead(Dictionary<Guid, NetworkInterfaceCounters> destination)
    {
        destination.Clear();
        if (GetIfTable2(out var table) != 0 || table is null) return false;

        try
        {
            var rows = &table->FirstRow;
            for (var index = 0u; index < table->Count; index++)
            {
                ref readonly var row = ref rows[index];
                if (row.InterfaceId != Guid.Empty)
                    destination[row.InterfaceId] = new((long)row.InOctets, (long)row.OutOctets, row.OperStatus == Up);
            }
            return true;
        }
        finally
        {
            FreeMibTable((nint)table);
        }
    }

    public void Dispose()
    {
        Cancel(ref _interfaces);
        Cancel(ref _routes);
        Cancel(ref _addresses);
        GC.KeepAlive(_onChange);
    }

    private static void Cancel(ref nint registration)
    {
        var handle = Interlocked.Exchange(ref registration, 0);
        if (handle != 0) CancelMibChangeNotify2(handle);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ChangeCallback(nint context, nint row, int notificationType);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint NotifyIpInterfaceChange(ushort family, ChangeCallback callback, nint context,
        [MarshalAs(UnmanagedType.U1)] bool initialNotification, out nint handle);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint NotifyRouteChange2(ushort family, ChangeCallback callback, nint context,
        [MarshalAs(UnmanagedType.U1)] bool initialNotification, out nint handle);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint NotifyUnicastIpAddressChange(ushort family, ChangeCallback callback, nint context,
        [MarshalAs(UnmanagedType.U1)] bool initialNotification, out nint handle);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint CancelMibChangeNotify2(nint handle);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern unsafe uint GetIfTable2(out InterfaceTable* table);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern void FreeMibTable(nint table);

    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceTable
    {
        public uint Count;
        public InterfaceRow FirstRow;
    }

    // MIB_IF_ROW2. The fixed buffers retain the native row stride and alignment.
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct InterfaceRow
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public Guid InterfaceId;
        public fixed char Alias[257];
        public fixed char Description[257];
        public uint PhysicalAddressLength;
        public fixed byte PhysicalAddress[32];
        public fixed byte PermanentPhysicalAddress[32];
        public uint Mtu;
        public uint Type;
        public uint TunnelType;
        public uint MediaType;
        public uint PhysicalMediumType;
        public uint AccessType;
        public uint DirectionType;
        public byte Flags;
        public uint OperStatus;
        public uint AdminStatus;
        public uint MediaConnectState;
        public Guid NetworkGuid;
        public uint ConnectionType;
        public ulong TransmitLinkSpeed;
        public ulong ReceiveLinkSpeed;
        public ulong InOctets;
        public fixed ulong OtherReceiveCounters[8];
        public ulong OutOctets;
        public fixed ulong OtherTransmitCounters[8];
    }
}
