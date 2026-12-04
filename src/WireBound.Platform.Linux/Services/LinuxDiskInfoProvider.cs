using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Linux.Services;

/// <summary>Samples whole-drive counters from /proc/diskstats.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxDiskInfoProvider : IDiskInfoProvider
{
    private const string DiskStatsPath = "/proc/diskstats";
    private const long SectorSizeBytes = 512;

    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private Dictionary<string, DiskCounters> _previous = new();

    private readonly record struct DiskCounters(long ReadSectors, long WriteSectors, long IoTicksMs);

    public DiskInfoData GetDiskInfo()
    {
        try
        {
            var lines = File.ReadAllLines(DiskStatsPath);
            var elapsed = _stopwatch.Elapsed;
            _stopwatch.Restart();
            return ReadSnapshot(lines, elapsed, ReadDiskSequence);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _previous.Clear();
            return new DiskInfoData();
        }
    }

    internal DiskInfoData ReadSnapshot(IEnumerable<string> lines, TimeSpan elapsed, Func<string, string?> diskSequence)
    {
        var current = new Dictionary<string, DiskCounters>();
        var devices = new List<DiskDeviceInfo>();
        foreach (var line in lines)
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !IsPhysicalDisk(parts[2]))
                continue;

            var name = parts[2];
            var id = $"{parts[0]}:{parts[1]}:{name}:{diskSequence(name)}";
            DiskActivitySample? sample = null;
            if (parts.Length >= 14 &&
                long.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out var readSectors) &&
                long.TryParse(parts[9], NumberStyles.None, CultureInfo.InvariantCulture, out var writeSectors) &&
                long.TryParse(parts[12], NumberStyles.None, CultureInfo.InvariantCulture, out var ioTicks))
            {
                current[id] = new DiskCounters(readSectors, writeSectors, ioTicks);
                if (elapsed > TimeSpan.Zero && _previous.TryGetValue(id, out var previous) &&
                    readSectors >= previous.ReadSectors && writeSectors >= previous.WriteSectors &&
                    ioTicks >= previous.IoTicksMs)
                {
                    sample = new DiskActivitySample(
                        (long)((readSectors - previous.ReadSectors) * (double)SectorSizeBytes / elapsed.TotalSeconds),
                        (long)((writeSectors - previous.WriteSectors) * (double)SectorSizeBytes / elapsed.TotalSeconds),
                        Math.Clamp((ioTicks - previous.IoTicksMs) / elapsed.TotalMilliseconds * 100, 0, 100));
                }
            }

            devices.Add(new DiskDeviceInfo(id, name, sample));
        }

        _previous = current;
        devices.Sort((left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));
        return DiskInfoData.FromDevices(devices);
    }

    private static string? ReadDiskSequence(string name)
    {
        // Newer kernels expose a lifetime ID even when a device name and number are recycled.
        try
        {
            return File.ReadAllText($"/sys/block/{name}/diskseq").Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Determines whether a /proc/diskstats device name represents a whole physical disk,
    /// excluding partitions and virtual devices to avoid double counting.
    /// </summary>
    internal static bool IsPhysicalDisk(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;

        // Skip virtual / pseudo devices.
        if (name.StartsWith("loop", StringComparison.Ordinal) ||
            name.StartsWith("ram", StringComparison.Ordinal) ||
            name.StartsWith("zram", StringComparison.Ordinal) ||
            name.StartsWith("dm-", StringComparison.Ordinal) ||
            name.StartsWith("md", StringComparison.Ordinal) ||
            name.StartsWith("sr", StringComparison.Ordinal) ||
            name.StartsWith("fd", StringComparison.Ordinal))
        {
            return false;
        }

        // SCSI/SATA/virtio/IDE whole disks: sda, vdb, hdc (letters only, no trailing digit = partition).
        if ((name.StartsWith("sd", StringComparison.Ordinal) ||
             name.StartsWith("vd", StringComparison.Ordinal) ||
             name.StartsWith("hd", StringComparison.Ordinal) ||
             name.StartsWith("xvd", StringComparison.Ordinal)) &&
            !char.IsDigit(name[^1]))
        {
            return true;
        }

        // NVMe and eMMC whole disks: nvme0n1, mmcblk0. Their partitions contain "p<digits>".
        if (name.StartsWith("nvme", StringComparison.Ordinal) ||
            name.StartsWith("mmcblk", StringComparison.Ordinal))
        {
            return !IsNvmeStylePartition(name) &&
                !name.Contains("boot", StringComparison.Ordinal) &&
                !name.EndsWith("rpmb", StringComparison.Ordinal) &&
                !(name.StartsWith("nvme", StringComparison.Ordinal) && name.Contains('c'));
        }

        return false;
    }

    private static bool IsNvmeStylePartition(string name)
    {
        // Partition form ends with 'p' followed by digits, e.g. nvme0n1p2 or mmcblk0p1.
        var pIndex = name.LastIndexOf('p');
        if (pIndex <= 0 || pIndex == name.Length - 1)
            return false;

        for (var i = pIndex + 1; i < name.Length; i++)
        {
            if (!char.IsDigit(name[i]))
                return false;
        }

        return true;
    }

    public bool SupportsActivityPercent => File.Exists(DiskStatsPath);
}
