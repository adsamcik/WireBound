using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Windows.Services;

/// <summary>Samples whole drives from the Windows PhysicalDisk performance counters.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDiskInfoProvider : IDiskInfoProvider
{
    private readonly PerformanceCounterCategory _category = new("PhysicalDisk");
    private Dictionary<string, DiskCounters> _previous = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, string> _deviceIds = new(StringComparer.OrdinalIgnoreCase);

    public bool SupportsActivityPercent { get; private set; }

    public DiskInfoData GetDiskInfo()
    {
        try
        {
            var category = _category.ReadCategory();
            var reads = category["Disk Read Bytes/sec"];
            var writes = category["Disk Write Bytes/sec"];
            var idleTimes = category["% Idle Time"];
            if (reads is not null && writes is not null && idleTimes is not null)
            {
                var current = new Dictionary<string, DiskCounters>(StringComparer.OrdinalIgnoreCase);
                var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var devices = new List<DiskDeviceInfo>();
                foreach (var instance in reads.Keys.Cast<string>().Order(StringComparer.OrdinalIgnoreCase))
                {
                    if (instance.Equals("_Total", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var target = GetDeviceTarget(instance);
                    var id = target ?? _deviceIds.GetValueOrDefault(instance, instance);
                    ids[instance] = id;
                    var write = writes[instance];
                    var idle = idleTimes[instance];
                    DiskActivitySample? sample = null;
                    if (target is not null && write is not null && idle is not null)
                    {
                        var counters = new DiskCounters(reads[instance].Sample, write.Sample, idle.Sample);
                        current[id] = counters;
                        if (_previous.TryGetValue(id, out var previous))
                            sample = Measure(previous, counters);
                    }

                    devices.Add(new DiskDeviceInfo(id, $"Disk {instance}", sample));
                }

                _previous = current;
                _deviceIds = ids;
                SupportsActivityPercent = true;
                return DiskInfoData.FromDevices(devices);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or System.Security.SecurityException)
        {
            // Failed reads invalidate the baseline. Retry at the next poll.
        }

        _previous.Clear();
        SupportsActivityPercent = false;
        return new DiskInfoData();
    }

    // The disk number and drive letters can be reused. Match the underlying device object.
    private static string? GetDeviceTarget(string instance)
    {
        var separator = instance.IndexOf(' ');
        var number = separator < 0 ? instance.AsSpan() : instance.AsSpan(0, separator);
        if (!uint.TryParse(number, out var diskNumber))
            return null;

        var target = new StringBuilder(1024);
        return QueryDosDevice($"PhysicalDrive{diskNumber}", target, target.Capacity) == 0
            ? null
            : target.ToString();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "QueryDosDeviceW")]
    private static extern uint QueryDosDevice(string deviceName, StringBuilder target, int maxLength);

    internal static DiskActivitySample? Measure(DiskCounters previous, DiskCounters current)
    {
        var elapsed = current.Read.TimeStamp - previous.Read.TimeStamp;
        var elapsed100Ns = current.Idle.BaseValue - previous.Idle.BaseValue;
        if (elapsed <= 0 || elapsed100Ns <= 0 || current.Read.SystemFrequency <= 0 ||
            current.Read.RawValue < previous.Read.RawValue || current.Write.RawValue < previous.Write.RawValue ||
            current.Idle.RawValue < previous.Idle.RawValue)
        {
            return null;
        }

        var seconds = (double)elapsed / current.Read.SystemFrequency;
        var idleFraction = (double)(current.Idle.RawValue - previous.Idle.RawValue) / elapsed100Ns;
        return new DiskActivitySample(
            (long)((current.Read.RawValue - previous.Read.RawValue) / seconds),
            (long)((current.Write.RawValue - previous.Write.RawValue) / seconds),
            Math.Clamp(100 * (1 - idleFraction), 0, 100));
    }

    internal readonly record struct DiskCounters(CounterSample Read, CounterSample Write, CounterSample Idle);
}
