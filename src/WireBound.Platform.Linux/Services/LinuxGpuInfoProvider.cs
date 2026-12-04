using System.Globalization;
using System.Runtime.Versioning;
using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Linux.Services;

[SupportedOSPlatform("linux")]
public sealed class LinuxGpuInfoProvider : IGpuInfoProvider, IDisposable
{
    private const int RefreshMilliseconds = 30_000;

    private readonly string _pciRoot;
    private readonly NvidiaGpuMetrics _nvidia = new();
    private readonly List<Adapter> _adapters = [];
    private long? _lastRefresh;

    private sealed record Adapter(string Path, string Slot, string Name, string? Vendor);

    public LinuxGpuInfoProvider() : this("/sys/bus/pci/devices") { }

    internal LinuxGpuInfoProvider(string pciRoot) => _pciRoot = pciRoot;

    public IReadOnlyList<GpuAdapterInfo> GetAdapters()
    {
        var now = Environment.TickCount64;
        if (_lastRefresh is null || now - _lastRefresh >= RefreshMilliseconds)
        {
            _lastRefresh = now;
            RefreshAdapters();
        }

        return _adapters.Select(adapter =>
        {
            // Reading some driver counters wakes a runtime-suspended discrete GPU.
            if (ReadText(adapter.Path, "power/runtime_status") is "suspended" or "suspending")
                return new GpuAdapterInfo(adapter.Slot, adapter.Name, null, null, null);

            if (adapter.Vendor == "0x1002")
            {
                var utilization = ReadNumber(adapter.Path, "gpu_busy_percent");
                var total = ReadNumber(adapter.Path, "mem_info_vram_total");
                var used = total == 0 ? null : ReadNumber(adapter.Path, "mem_info_vram_used");
                return new GpuAdapterInfo(adapter.Slot, adapter.Name,
                    utilization is >= 0 and <= 100 ? utilization : null,
                    used is >= 0 ? used : null, total is > 0 ? total : null);
            }

            if (adapter.Vendor == "0x10de" && _nvidia.Read(adapter.Slot, adapter.Name) is { } nvidia)
                return nvidia;

            return new GpuAdapterInfo(adapter.Slot, adapter.Name, null, null, null);
        }).ToArray();
    }

    private void RefreshAdapters()
    {
        _adapters.Clear();
        string[] paths;
        try
        {
            paths = Directory.GetDirectories(_pciRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        Array.Sort(paths, StringComparer.Ordinal);
        foreach (var path in paths)
        {
            // PCI display controllers include 3D controllers without display connectors.
            if (ReadText(path, "class")?.StartsWith("0x03", StringComparison.OrdinalIgnoreCase) != true)
                continue;

            var slot = Path.GetFileName(path);
            var vendor = ReadText(path, "vendor");
            var productName = vendor == "0x1002" ? ReadText(path, "product_name") : null;
            var name = productName ?? (vendor switch
            {
                "0x1002" => "AMD graphics",
                "0x10de" => "NVIDIA graphics",
                "0x8086" => "Intel graphics",
                _ => "Graphics adapter"
            });

            _adapters.Add(new(path, slot, $"{name} ({slot})", vendor));
        }
    }

    private static long? ReadNumber(string path, string attribute) =>
        long.TryParse(ReadText(path, attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static string? ReadText(string path, string attribute)
    {
        try
        {
            var value = File.ReadAllText(Path.Combine(path, attribute)).Trim();
            return value.Length > 0 ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void StopSampling()
    {
        _nvidia.Stop();
        _lastRefresh = null;
    }

    public void Dispose() => StopSampling();
}
