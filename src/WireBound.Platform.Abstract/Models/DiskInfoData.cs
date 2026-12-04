namespace WireBound.Platform.Abstract.Models;

/// <summary>One interval of disk activity. A null sample means the interval could not be measured.</summary>
public readonly record struct DiskActivitySample(long ReadBytesPerSecond, long WriteBytesPerSecond, double ActivityPercent);

/// <summary>A whole drive and its latest activity.</summary>
public sealed record DiskDeviceInfo(string Id, string Name, DiskActivitySample? Sample);

/// <summary>Aggregate disk activity and the drives observed in the same poll.</summary>
public sealed class DiskInfoData
{
    public long ReadBytesPerSecond { get; init; }
    public long WriteBytesPerSecond { get; init; }
    public double ActivityPercent { get; init; }
    public bool HasSample { get; init; }

    /// <summary>Null when drive enumeration is unavailable.</summary>
    public IReadOnlyList<DiskDeviceInfo>? Devices { get; init; }

    public static DiskInfoData FromDevices(IReadOnlyList<DiskDeviceInfo> devices)
    {
        long read = 0;
        long write = 0;
        double busiest = 0;
        foreach (var device in devices)
        {
            // A partial total would understate system-wide throughput.
            if (device.Sample is not { } sample)
                return new DiskInfoData { Devices = devices };

            read += sample.ReadBytesPerSecond;
            write += sample.WriteBytesPerSecond;
            busiest = Math.Max(busiest, sample.ActivityPercent);
        }

        return new DiskInfoData
        {
            Devices = devices,
            HasSample = devices.Count > 0,
            ReadBytesPerSecond = read,
            WriteBytesPerSecond = write,
            ActivityPercent = busiest
        };
    }
}
