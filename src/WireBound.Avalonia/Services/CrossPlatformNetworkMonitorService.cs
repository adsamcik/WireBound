using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using WireBound.Core.Models;
using WireBound.Core.Services;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Avalonia.Services;

/// <summary>
/// Monitors network traffic using the platform's bulk counters when available.
/// </summary>
public sealed class CrossPlatformNetworkMonitorService : INetworkMonitorService
{
    private readonly object _lock = new();
    private readonly Dictionary<string, AdapterState> _adapterStates = new();
    private readonly ILogger<CrossPlatformNetworkMonitorService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly long _startTimestamp;
    private readonly INetworkInterfaceTableProvider? _interfaceTable;
    private readonly Func<NetworkInterface[]> _enumerateAdapters;
    private readonly Dictionary<Guid, NetworkInterfaceCounters> _interfaceCounters = new();
    private readonly List<(AdapterState State, NetworkInterfaceCounters? Counters)> _readings = [];
    private const long TopologyRetryMs = 5_000;
    private long _topologyVersion;
    private long _lastTopologyRefreshMs;
    private bool _refreshTopologyOnNextPoll;
    private string _gatewayAdapterId = string.Empty;
    private string _selectedAdapterId = NetworkMonitorConstants.AutoAdapterId;
    private string _resolvedPrimaryAdapterId = string.Empty;
    private volatile NetworkStats _currentStats = new();
    private volatile bool _usingInterfaceTable;

    public event EventHandler<NetworkStats>? StatsUpdated;
    public event EventHandler? AdaptersChanged;
    public bool IsUsingIpHelperApi => _usingInterfaceTable;

    public CrossPlatformNetworkMonitorService(
        ILogger<CrossPlatformNetworkMonitorService> logger,
        TimeProvider? timeProvider = null,
        INetworkInterfaceTableProvider? interfaceTable = null)
        : this(logger, timeProvider ?? TimeProvider.System, interfaceTable, NetworkInterface.GetAllNetworkInterfaces)
    {
    }

    internal CrossPlatformNetworkMonitorService(
        ILogger<CrossPlatformNetworkMonitorService> logger, TimeProvider timeProvider,
        INetworkInterfaceTableProvider? interfaceTable, Func<NetworkInterface[]> enumerateAdapters)
    {
        _logger = logger;
        _timeProvider = timeProvider;
        _interfaceTable = interfaceTable is { IsSupported: true } ? interfaceTable : null;
        _enumerateAdapters = enumerateAdapters;
        _startTimestamp = _timeProvider.GetTimestamp();
        _topologyVersion = _interfaceTable?.TopologyVersion ?? 0;
        RefreshTopology(_enumerateAdapters());
        var nowMs = GetElapsedMilliseconds();
        foreach (var state in _adapterStates.Values)
        {
            if (TryReadManagedCounters(state.Interface) is { } counters)
                state.StartSample(counters, nowMs);
        }
    }

    private long GetElapsedMilliseconds() => (long)_timeProvider.GetElapsedTime(_startTimestamp).TotalMilliseconds;

    private bool RefreshTopology(NetworkInterface[] interfaces)
    {
        var activeIds = new HashSet<string>();
        var changed = false;
        foreach (var nic in interfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                IsFilterOrSystemAdapter(nic) || !activeIds.Add(nic.Id))
                continue;

            if (!_adapterStates.TryGetValue(nic.Id, out var state))
            {
                _adapterStates.Add(nic.Id, new AdapterState(nic));
                changed = true;
                _logger.LogInformation("Discovered network adapter: {AdapterName} ({AdapterId})", nic.Name, nic.Id);
                continue;
            }

            if (!state.Adapter.IsActive || state.Adapter.Name != nic.Name || state.Adapter.Description != nic.Description ||
                state.Interface.NetworkInterfaceType != nic.NetworkInterfaceType || state.Adapter.Speed != nic.Speed)
            {
                state.Adapter = MapAdapter(nic, IsVirtualAdapter(nic));
                changed = true;
            }
            state.Interface = nic;
        }

        foreach (var (id, state) in _adapterStates)
        {
            if (state.Adapter.IsActive && !activeIds.Contains(id))
            {
                state.Adapter.IsActive = false;
                state.MarkUnavailable();
                changed = true;
            }
        }

        _gatewayAdapterId = DetectGatewayAdapterId(interfaces);
        return changed;
    }

    /// <summary>
    /// Filters out Windows Filtering Platform (WFP) components, packet schedulers, 
    /// and other low-level system adapters that aren't real network interfaces.
    /// These clutter the UI and shouldn't be shown to users.
    /// </summary>
    private static bool IsFilterOrSystemAdapter(NetworkInterface nic)
    {
        var name = nic.Name;

        // All WFP filters, QoS schedulers, and extension filters end with -0000
        // Examples: "Ethernet-WFP 802.3 MAC Layer LightWeight Filter-0000"
        //           "Ethernet-QoS Packet Scheduler-0000"
        //           "vSwitch (Default Switch)-Hyper-V Virtual Switch Extension Filter-0000"
        if (name.EndsWith("-0000"))
            return true;

        // Local Area Connection* numbered adapters (bridge/WFP components)
        if (name.StartsWith("Local Area Connection*"))
            return true;

        return false;
    }

    /// <summary>
    /// Detects if an adapter is a known VPN and returns the provider name.
    /// Returns null if not a recognized VPN.
    /// </summary>
    private static string? DetectVpnProvider(NetworkInterface nic)
    {
        var name = nic.Name.ToLowerInvariant();
        var description = nic.Description.ToLowerInvariant();
        var type = nic.NetworkInterfaceType;

        // WireGuard (generic)
        if (name.StartsWith("wg") || name.StartsWith("wt") || description.Contains("wireguard"))
            return "WireGuard";

        // NordVPN (NordLynx is WireGuard-based)
        if (description.Contains("nordvpn") || description.Contains("nordlynx"))
            return "NordVPN";

        // ExpressVPN (Lightway protocol)
        if (description.Contains("expressvpn") || description.Contains("lightway"))
            return "ExpressVPN";

        // Surfshark
        if (description.Contains("surfshark"))
            return "Surfshark";

        // ProtonVPN
        if (description.Contains("protonvpn") || description.Contains("proton vpn"))
            return "ProtonVPN";

        // Private Internet Access (PIA)
        if (description.Contains("private internet access"))
            return "Private Internet Access";

        // CyberGhost
        if (description.Contains("cyberghost"))
            return "CyberGhost";

        // Mullvad
        if (description.Contains("mullvad"))
            return "Mullvad";

        // Cloudflare WARP
        if (description.Contains("cloudflare") || description.Contains("warp"))
            return "Cloudflare WARP";

        // Tailscale (mesh VPN)
        if (description.Contains("tailscale"))
            return "Tailscale";

        // ZeroTier (mesh VPN)
        if (description.Contains("zerotier"))
            return "ZeroTier";

        // OpenVPN
        if (description.Contains("openvpn") || description.Contains("tap-windows") ||
            name.StartsWith("tap-") || name.StartsWith("tun"))
            return "OpenVPN";

        // Cisco AnyConnect
        if (description.Contains("cisco") || description.Contains("anyconnect"))
            return "Cisco AnyConnect";

        // GlobalProtect (Palo Alto)
        if (description.Contains("globalprotect") || description.Contains("palo alto"))
            return "GlobalProtect";

        // Fortinet/FortiClient
        if (description.Contains("fortinet") || description.Contains("forticlient"))
            return "FortiClient";

        // Pulse Secure / Ivanti
        if (description.Contains("pulse secure") || description.Contains("ivanti"))
            return "Pulse Secure";

        // Juniper VPN
        if (description.Contains("juniper"))
            return "Juniper VPN";

        // SoftEther VPN
        if (description.Contains("softether"))
            return "SoftEther";

        // Hamachi (LogMeIn)
        if (description.Contains("hamachi") || description.Contains("logmein"))
            return "Hamachi";

        // IPVanish
        if (description.Contains("ipvanish"))
            return "IPVanish";

        // HideMyAss (HMA)
        if (description.Contains("hidemyass") || description.Contains("hma"))
            return "HideMyAss";

        // Windscribe
        if (description.Contains("windscribe"))
            return "Windscribe";

        // TunnelBear
        if (description.Contains("tunnelbear"))
            return "TunnelBear";

        // Hotspot Shield
        if (description.Contains("hotspot shield") || description.Contains("anchorfree"))
            return "Hotspot Shield";

        // Generic VPN/Tunnel detection
        if (type == NetworkInterfaceType.Tunnel || type == NetworkInterfaceType.Ppp)
            return "VPN";

        if (description.Contains("vpn adapter") || description.Contains("tunnel adapter"))
            return "VPN";

        return null;
    }

    /// <summary>
    /// Determines if an adapter is a virtual machine or container adapter (not VPN).
    /// These are hidden in simple mode.
    /// </summary>
    private static bool IsVmOrContainerAdapter(NetworkInterface nic)
    {
        var name = nic.Name.ToLowerInvariant();
        var description = nic.Description.ToLowerInvariant();

        // Hyper-V virtual adapters
        if (name.StartsWith("vethernet") || name.StartsWith("vswitch") ||
            description.Contains("hyper-v"))
            return true;

        // VMware adapters
        if (description.Contains("vmware") || description.Contains("vmnet"))
            return true;

        // VirtualBox adapters
        if (description.Contains("virtualbox") || description.Contains("vbox"))
            return true;

        // Parallels adapters
        if (description.Contains("parallels"))
            return true;

        // WSL adapters
        if (name.Contains("wsl") || description.Contains("wsl"))
            return true;

        // Docker/Container adapters
        if (name.Contains("docker") || description.Contains("docker") ||
            name.Contains("podman") || description.Contains("podman"))
            return true;

        // QEMU/KVM
        if (description.Contains("qemu") || description.Contains("virtio"))
            return true;

        return false;
    }

    /// <summary>
    /// Determines if an adapter is virtual (VM, container, or VPN).
    /// VPNs are marked separately via IsKnownVpn for display filtering.
    /// </summary>
    private static bool IsVirtualAdapter(NetworkInterface nic)
    {
        // VPNs are "virtual" for traffic aggregation purposes
        if (DetectVpnProvider(nic) != null)
            return true;

        // VM and container adapters
        if (IsVmOrContainerAdapter(nic))
            return true;

        return false;
    }

    /// <summary>
    /// Gets the category for display grouping in the UI
    /// </summary>
    private static string GetAdapterCategory(NetworkInterface nic)
    {
        // Check for VPN first
        if (DetectVpnProvider(nic) != null)
            return "VPN";

        var name = nic.Name.ToLowerInvariant();
        var description = nic.Description.ToLowerInvariant();

        // Virtual Machine detection
        if (name.StartsWith("vethernet") || name.StartsWith("vswitch") ||
            description.Contains("hyper-v") || description.Contains("vmware") ||
            description.Contains("virtualbox") || description.Contains("parallels") ||
            description.Contains("qemu") || description.Contains("virtio"))
            return "Virtual Machine";

        // Container detection
        if (name.Contains("docker") || description.Contains("docker") ||
            name.Contains("wsl") || description.Contains("wsl") ||
            name.Contains("podman"))
            return "Container";

        // Physical adapter
        return "Physical";
    }

    /// <summary>
    /// Generates a friendly display name for the adapter.
    /// For VPNs, includes the provider name. For VMs, includes the VM type.
    /// </summary>
    private static string GetDisplayName(NetworkInterface nic)
    {
        var name = nic.Name;
        var description = nic.Description.ToLowerInvariant();

        // Check for VPN provider
        var vpnProvider = DetectVpnProvider(nic);
        if (vpnProvider != null)
            return $"{name} ({vpnProvider})";

        // Check for tethering
        var (isUsb, isBluetooth) = DetectTethering(nic);
        if (isUsb)
        {
            if (description.Contains("apple"))
                return $"{name} (iPhone USB)";
            return $"{name} (USB Tethering)";
        }
        if (isBluetooth)
            return $"{name} (Bluetooth)";

        // Check for VM type
        if (description.Contains("hyper-v"))
            return $"{name} (Hyper-V)";
        if (description.Contains("vmware"))
            return $"{name} (VMware)";
        if (description.Contains("virtualbox") || description.Contains("vbox"))
            return $"{name} (VirtualBox)";
        if (description.Contains("parallels"))
            return $"{name} (Parallels)";
        if (description.Contains("qemu") || description.Contains("virtio"))
            return $"{name} (QEMU/KVM)";

        // Check for container
        if (description.Contains("docker") || nic.Name.ToLowerInvariant().Contains("docker"))
            return $"{name} (Docker)";
        if (description.Contains("wsl") || nic.Name.ToLowerInvariant().Contains("wsl"))
            return $"{name} (WSL)";
        if (description.Contains("podman") || nic.Name.ToLowerInvariant().Contains("podman"))
            return $"{name} (Podman)";

        // Physical adapter - just the name
        return name;
    }

    private static NetworkAdapter MapAdapter(NetworkInterface nic, bool isVirtual)
    {
        var vpnProvider = DetectVpnProvider(nic);
        var (isUsbTethering, isBluetoothTethering) = DetectTethering(nic);

        return new NetworkAdapter
        {
            Id = nic.Id,
            Name = nic.Name,
            DisplayName = GetDisplayName(nic),
            Description = nic.Description,
            AdapterType = MapAdapterType(nic.NetworkInterfaceType),
            Speed = nic.Speed,
            IsActive = nic.OperationalStatus == OperationalStatus.Up,
            IsVirtual = isVirtual,
            IsKnownVpn = vpnProvider != null,
            IsUsbTethering = isUsbTethering,
            IsBluetoothTethering = isBluetoothTethering,
            Category = GetAdapterCategory(nic)
        };
    }

    /// <summary>
    /// Detects if the adapter is a USB or Bluetooth tethering connection
    /// </summary>
    private static (bool IsUsb, bool IsBluetooth) DetectTethering(NetworkInterface nic)
    {
        var description = nic.Description.ToLowerInvariant();
        var name = nic.Name.ToLowerInvariant();

        // USB Tethering detection
        // Android: "Remote NDIS based Internet Sharing Device" or "RNDIS"
        // iPhone: "Apple Mobile Device Ethernet"
        bool isUsb = description.Contains("rndis") ||
                     description.Contains("remote ndis") ||
                     description.Contains("apple mobile device ethernet") ||
                     description.Contains("android usb ethernet") ||
                     name.Contains("usb") && (name.Contains("eth") || name.Contains("net"));

        // Bluetooth tethering detection
        // Look for Bluetooth PAN (Personal Area Network) adapters
        bool isBluetooth = description.Contains("bluetooth") &&
                           (description.Contains("network") ||
                            description.Contains("pan") ||
                            nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet) ||
                           name.Contains("bnep"); // Linux Bluetooth network interface

        return (isUsb, isBluetooth);
    }

    private static NetworkAdapterType MapAdapterType(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Ethernet => NetworkAdapterType.Ethernet,
        NetworkInterfaceType.Wireless80211 => NetworkAdapterType.WiFi,
        NetworkInterfaceType.Loopback => NetworkAdapterType.Loopback,
        NetworkInterfaceType.Tunnel => NetworkAdapterType.Tunnel,
        _ => NetworkAdapterType.Other
    };

    public IReadOnlyList<NetworkAdapter> GetAdapters(bool includeVirtual = false)
    {
        lock (_lock)
        {
            var adapters = _adapterStates.Values.Select(s => s.Adapter).Where(adapter => adapter.IsActive);

            if (!includeVirtual)
            {
                // Simple mode: show physical adapters AND known VPNs
                adapters = adapters.Where(a => !a.IsVirtual || a.IsKnownVpn);
            }

            return adapters.ToList();
        }
    }

    public NetworkStats GetCurrentStats() => _currentStats;

    public NetworkStats GetStats(string adapterId)
    {
        lock (_lock)
        {
            if (_adapterStates.TryGetValue(adapterId, out var state))
            {
                return CreateStats(state);
            }
            return new NetworkStats();
        }
    }

    public IReadOnlyDictionary<string, NetworkStats> GetAllAdapterStats()
    {
        lock (_lock)
        {
            var result = new Dictionary<string, NetworkStats>();
            foreach (var kvp in _adapterStates)
            {
                if (kvp.Value.Adapter.IsActive)
                {
                    result[kvp.Key] = CreateStats(kvp.Value);
                }
            }
            return result;
        }
    }

    public void SetAdapter(string adapterId)
    {
        lock (_lock)
        {
            _selectedAdapterId = adapterId;
        }
    }

    public string GetPrimaryAdapterId()
    {
        lock (_lock)
        {
            return _interfaceTable is null ? DetectGatewayAdapterId(_enumerateAdapters()) : _gatewayAdapterId;
        }
    }

    /// <summary>
    /// Detects the primary internet adapter by finding the adapter with a default gateway.
    /// Prefers adapters with IPv4 gateways, falls back to IPv6.
    /// </summary>
    private string DetectGatewayAdapterId(NetworkInterface[] networkInterfaces)
    {
        string? bestAdapterId = null;
        bool bestHasIpv4Gateway = false;

        foreach (var nic in networkInterfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;

            if (!_adapterStates.ContainsKey(nic.Id))
                continue;

            try
            {
                var ipProps = nic.GetIPProperties();
                var gateways = ipProps.GatewayAddresses;

                if (gateways.Count == 0)
                    continue;

                // Check for real gateways (not 0.0.0.0 or ::)
                bool hasIpv4Gateway = gateways.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(IPAddress.Any));

                bool hasIpv6Gateway = gateways.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                    !g.Address.Equals(IPAddress.IPv6Any));

                if (!hasIpv4Gateway && !hasIpv6Gateway)
                    continue;

                // Prefer IPv4 gateway adapters over IPv6-only
                if (bestAdapterId == null || (hasIpv4Gateway && !bestHasIpv4Gateway))
                {
                    bestAdapterId = nic.Id;
                    bestHasIpv4Gateway = hasIpv4Gateway;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to check gateway for adapter {AdapterId}", nic.Id);
            }
        }

        return bestAdapterId ?? string.Empty;
    }

    public void SetUseIpHelperApi(bool useIpHelper)
    {
        // Older profiles retain this preference. The backend now chooses the best available source.
    }

    public void ResetSession()
    {
        bool adaptersChanged;
        lock (_lock)
        {
            var nowMs = GetElapsedMilliseconds();
            adaptersChanged = CollectReadings(nowMs, out _);
            foreach (var state in _adapterStates.Values)
                state.ResetSession();
            foreach (var (state, counters) in _readings)
                if (counters is { } current) state.StartSample(current, nowMs);

            _currentStats = new NetworkStats
            {
                Timestamp = DateTime.Now,
                DownloadSpeedBps = 0,
                UploadSpeedBps = 0,
                SessionBytesReceived = 0,
                SessionBytesSent = 0,
                AdapterId = _selectedAdapterId
            };

            _logger.LogInformation("Network session reset");
        }
        if (adaptersChanged) AdaptersChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool CollectReadings(long nowMs, out string gatewayAdapterId)
    {
        _readings.Clear();
        var observedVersion = _interfaceTable?.TopologyVersion ?? 0;
        var hasNativeTable = _interfaceTable?.TryRead(_interfaceCounters) == true;
        _usingInterfaceTable = hasNativeTable;
        var refresh = _interfaceTable is not null &&
            (_refreshTopologyOnNextPoll || observedVersion != _topologyVersion ||
             (!_interfaceTable.WatchesTopology && nowMs - _lastTopologyRefreshMs >= TopologyRetryMs));

        NetworkInterface[]? interfaces = null;
        if (refresh || !hasNativeTable)
        {
            try
            {
                interfaces = _enumerateAdapters();
            }
            catch (NetworkInformationException ex) when (hasNativeTable)
            {
                _logger.LogDebug(ex, "Unable to refresh adapter details; retrying on the next poll");
                _refreshTopologyOnNextPoll = true;
            }
        }

        var adaptersChanged = false;
        if (_interfaceTable is not null && interfaces is not null)
        {
            adaptersChanged = RefreshTopology(interfaces);
            _topologyVersion = observedVersion;
            _lastTopologyRefreshMs = nowMs;
            _refreshTopologyOnNextPoll = false;
        }

        if (hasNativeTable)
        {
            gatewayAdapterId = _gatewayAdapterId;
            foreach (var state in _adapterStates.Values)
            {
                if (!state.Adapter.IsActive) continue;

                if (!_interfaceCounters.TryGetValue(state.NativeId, out var sample))
                {
                    // Some drivers expose the managed interface under a different table identity.
                    // Keep the bulk source for other adapters and read only this one through .NET.
                    _readings.Add((state, TryReadManagedCounters(state.Interface)));
                }
                else if (sample.IsUp)
                {
                    _readings.Add((state, sample));
                }
                else
                {
                    // A link can go down between inventory and counter reads. Never publish its old rate.
                    _refreshTopologyOnNextPoll |= state.HasSample;
                    state.MarkUnavailable();
                    if (gatewayAdapterId == state.Adapter.Id) gatewayAdapterId = string.Empty;
                }
            }
        }
        else
        {
            gatewayAdapterId = _interfaceTable is not null ? _gatewayAdapterId : string.Empty;
            if (_interfaceTable is null && _selectedAdapterId == NetworkMonitorConstants.AutoAdapterId)
                gatewayAdapterId = DetectGatewayAdapterId(interfaces!);
            foreach (var nic in interfaces!)
            {
                if (nic.OperationalStatus == OperationalStatus.Up && _adapterStates.TryGetValue(nic.Id, out var state))
                    _readings.Add((state, TryReadManagedCounters(nic)));
            }
        }

        return adaptersChanged;
    }

    private NetworkInterfaceCounters? TryReadManagedCounters(NetworkInterface nic)
    {
        try
        {
            var stats = nic.GetIPStatistics();
            return new NetworkInterfaceCounters(stats.BytesReceived, stats.BytesSent, true);
        }
        catch (NetworkInformationException ex)
        {
            _logger.LogDebug(ex, "Unable to read counters for adapter {AdapterId}", nic.Id);
            return null;
        }
    }

    public void Poll()
    {
        bool adaptersChanged;
        NetworkStats published;
        lock (_lock)
        {
            var nowMs = GetElapsedMilliseconds();
            adaptersChanged = CollectReadings(nowMs, out var gatewayAdapterId);

            // Physical adapter totals
            long physicalDownloadSpeed = 0;
            long physicalUploadSpeed = 0;
            long physicalSessionReceived = 0;
            long physicalSessionSent = 0;

            // VPN adapter totals (for overhead calculation)
            long vpnDownloadSpeed = 0;
            long vpnUploadSpeed = 0;
            long vpnSessionReceived = 0;
            long vpnSessionSent = 0;

            // Selected adapter totals (when specific adapter is selected)
            long selectedDownloadSpeed = 0;
            long selectedUploadSpeed = 0;
            long selectedSessionReceived = 0;
            long selectedSessionSent = 0;

            // Track active VPN adapters
            var activeVpnAdapters = new List<string>();
            var connectedVpnAdapters = new List<string>();
            bool isAutoMode = _selectedAdapterId == NetworkMonitorConstants.AutoAdapterId;
            var resolvedAutoAdapterId = isAutoMode ? gatewayAdapterId : string.Empty;
            var resolvedAutoAdapterName = _adapterStates.TryGetValue(resolvedAutoAdapterId, out var autoState)
                ? autoState.Adapter.DisplayName : string.Empty;
            var effectiveSelectedId = isAutoMode ? resolvedAutoAdapterId : _selectedAdapterId;
            var hasSelectedAdapter = !string.IsNullOrEmpty(effectiveSelectedId);

            foreach (var (state, counters) in _readings)
            {
                if (state.Adapter.IsKnownVpn)
                    connectedVpnAdapters.Add(state.Adapter.DisplayName);

                if (counters is not { } sample)
                {
                    state.DownloadSpeedBps = 0;
                    state.UploadSpeedBps = 0;
                    continue;
                }

                state.UpdateSample(sample, nowMs);
                if (state.Adapter.Id == effectiveSelectedId)
                {
                    selectedDownloadSpeed = state.DownloadSpeedBps;
                    selectedUploadSpeed = state.UploadSpeedBps;
                }

                if (state.Adapter.IsKnownVpn)
                {
                    vpnDownloadSpeed += state.DownloadSpeedBps;
                    vpnUploadSpeed += state.UploadSpeedBps;
                    if (state.DownloadSpeedBps > 0 || state.UploadSpeedBps > 0)
                        activeVpnAdapters.Add(state.Adapter.DisplayName);
                }
                else if (!state.Adapter.IsVirtual)
                {
                    physicalDownloadSpeed += state.DownloadSpeedBps;
                    physicalUploadSpeed += state.UploadSpeedBps;
                }
            }

            // Keep recorded traffic when a link drops or its counters restart.
            foreach (var state in _adapterStates.Values)
            {
                if (state.Adapter.Id == effectiveSelectedId)
                {
                    selectedSessionReceived = state.SessionBytesReceived;
                    selectedSessionSent = state.SessionBytesSent;
                }

                if (state.Adapter.IsKnownVpn)
                {
                    vpnSessionReceived += state.SessionBytesReceived;
                    vpnSessionSent += state.SessionBytesSent;
                }
                else if (!state.Adapter.IsVirtual)
                {
                    physicalSessionReceived += state.SessionBytesReceived;
                    physicalSessionSent += state.SessionBytesSent;
                }
            }

            // Determine what to display based on selection
            long displayDownloadSpeed;
            long displayUploadSpeed;
            long displaySessionReceived;
            long displaySessionSent;

            if (hasSelectedAdapter)
            {
                // Specific adapter selected - show its traffic
                displayDownloadSpeed = selectedDownloadSpeed;
                displayUploadSpeed = selectedUploadSpeed;
                displaySessionReceived = selectedSessionReceived;
                displaySessionSent = selectedSessionSent;
            }
            else
            {
                // "All Adapters" mode:
                // For speed: show VPN traffic if active (avoids double-counting), otherwise physical
                // For session totals: always show physical adapter totals (consistent, doesn't jump)
                if (vpnDownloadSpeed > 0 || vpnUploadSpeed > 0)
                {
                    // VPN is active - display actual payload traffic speed (not counting overhead twice)
                    displayDownloadSpeed = vpnDownloadSpeed;
                    displayUploadSpeed = vpnUploadSpeed;
                }
                else
                {
                    // No VPN - just show physical adapter traffic
                    displayDownloadSpeed = physicalDownloadSpeed;
                    displayUploadSpeed = physicalUploadSpeed;
                }

                // Session totals: always use physical adapters for consistency
                // This prevents the "jumping" between VPN and physical totals
                displaySessionReceived = physicalSessionReceived;
                displaySessionSent = physicalSessionSent;
            }

            // Determine if we have VPN traffic to analyze
            bool hasVpnTraffic = (vpnDownloadSpeed > 0 || vpnUploadSpeed > 0) &&
                                 (physicalDownloadSpeed > 0 || physicalUploadSpeed > 0);
            bool isVpnConnected = connectedVpnAdapters.Count > 0;

            _currentStats = published = new NetworkStats
            {
                Timestamp = DateTime.Now,
                DownloadSpeedBps = displayDownloadSpeed,
                UploadSpeedBps = displayUploadSpeed,
                SessionBytesReceived = displaySessionReceived,
                SessionBytesSent = displaySessionSent,
                AdapterId = _selectedAdapterId,
                ResolvedPrimaryAdapterId = resolvedAutoAdapterId,
                ResolvedPrimaryAdapterName = resolvedAutoAdapterName,

                // VPN analysis data
                IsVpnConnected = isVpnConnected,
                HasVpnTraffic = hasVpnTraffic,
                VpnDownloadSpeedBps = vpnDownloadSpeed,
                VpnUploadSpeedBps = vpnUploadSpeed,
                PhysicalDownloadSpeedBps = physicalDownloadSpeed,
                PhysicalUploadSpeedBps = physicalUploadSpeed,
                VpnSessionBytesReceived = vpnSessionReceived,
                VpnSessionBytesSent = vpnSessionSent,
                ConnectedVpnAdapters = connectedVpnAdapters,
                ActiveVpnAdapters = activeVpnAdapters
            };

            // Track primary adapter changes for notification
            if (isAutoMode && resolvedAutoAdapterId != _resolvedPrimaryAdapterId)
            {
                var previousId = _resolvedPrimaryAdapterId;
                _resolvedPrimaryAdapterId = resolvedAutoAdapterId;

                if (!string.IsNullOrEmpty(previousId))
                {
                    _logger.LogInformation("Auto adapter switched from {OldAdapter} to {NewAdapter}",
                        previousId, resolvedAutoAdapterName);
                }
            }
        }

        // Fire event outside the lock to prevent deadlocks if handlers call back into this service
        if (adaptersChanged) AdaptersChanged?.Invoke(this, EventArgs.Empty);
        StatsUpdated?.Invoke(this, published);
    }

    private NetworkStats CreateStats(AdapterState state)
    {
        return new NetworkStats
        {
            Timestamp = DateTime.Now,
            DownloadSpeedBps = state.DownloadSpeedBps,
            UploadSpeedBps = state.UploadSpeedBps,
            SessionBytesReceived = state.SessionBytesReceived,
            SessionBytesSent = state.SessionBytesSent,
            AdapterId = state.Adapter.Id
        };
    }

    /// <summary>
    /// Internal state for tracking adapter statistics
    /// </summary>
    private sealed class AdapterState(NetworkInterface nic)
    {
        private NetworkInterfaceCounters? _previous;
        private long _lastPollTimestampMs;

        public NetworkInterface Interface { get; set; } = nic;
        public Guid NativeId { get; } = Guid.TryParse(nic.Id, out var id) ? id : Guid.Empty;
        public NetworkAdapter Adapter { get; set; } = MapAdapter(nic, IsVirtualAdapter(nic));
        public long SessionBytesReceived { get; private set; }
        public long SessionBytesSent { get; private set; }
        public long DownloadSpeedBps { get; set; }
        public long UploadSpeedBps { get; set; }
        public bool HasSample => _previous is not null;

        public void StartSample(NetworkInterfaceCounters current, long nowMs)
        {
            _previous = current;
            _lastPollTimestampMs = nowMs;
        }

        public void UpdateSample(NetworkInterfaceCounters current, long nowMs)
        {
            if (_previous is not { } previous)
            {
                StartSample(current, nowMs);
                return;
            }

            var elapsedMs = nowMs - _lastPollTimestampMs;
            if (elapsedMs < 100) return;

            var received = current.BytesReceived >= previous.BytesReceived
                ? current.BytesReceived - previous.BytesReceived : current.BytesReceived;
            var sent = current.BytesSent >= previous.BytesSent
                ? current.BytesSent - previous.BytesSent : current.BytesSent;
            DownloadSpeedBps = received * 1000 / elapsedMs;
            UploadSpeedBps = sent * 1000 / elapsedMs;
            SessionBytesReceived += received;
            SessionBytesSent += sent;
            StartSample(current, nowMs);
        }

        public void MarkUnavailable()
        {
            _previous = null;
            DownloadSpeedBps = 0;
            UploadSpeedBps = 0;
        }

        public void ResetSession()
        {
            SessionBytesReceived = 0;
            SessionBytesSent = 0;
            MarkUnavailable();
        }
    }
}
