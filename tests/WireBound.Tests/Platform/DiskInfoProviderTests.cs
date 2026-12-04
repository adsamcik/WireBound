#pragma warning disable CA1416

using System.Diagnostics;
using WireBound.Platform.Linux.Services;
using WireBound.Platform.Windows.Services;
using WireBound.Platform.Stub.Services;

namespace WireBound.Tests.Platform;

/// <summary>
/// Unit tests for the disk info providers, focusing on the physical-disk
/// filtering logic that avoids double counting partitions and virtual devices.
/// </summary>
public class DiskInfoProviderTests
{
    [Test]
    [Arguments("sda")]
    [Arguments("sdb")]
    [Arguments("vda")]
    [Arguments("hdc")]
    [Arguments("nvme0n1")]
    [Arguments("nvme1n1")]
    [Arguments("mmcblk0")]
    public void IsPhysicalDisk_WholeDisks_ReturnsTrue(string name)
    {
        LinuxDiskInfoProvider.IsPhysicalDisk(name).Should().BeTrue();
    }

    [Test]
    [Arguments("sda1")]
    [Arguments("sdb2")]
    [Arguments("vda1")]
    [Arguments("nvme0n1p1")]
    [Arguments("nvme0n1p2")]
    [Arguments("mmcblk0p1")]
    public void IsPhysicalDisk_Partitions_ReturnsFalse(string name)
    {
        LinuxDiskInfoProvider.IsPhysicalDisk(name).Should().BeFalse();
    }

    [Test]
    [Arguments("loop0")]
    [Arguments("ram0")]
    [Arguments("zram0")]
    [Arguments("dm-0")]
    [Arguments("md0")]
    [Arguments("sr0")]
    [Arguments("")]
    public void IsPhysicalDisk_VirtualDevices_ReturnsFalse(string name)
    {
        LinuxDiskInfoProvider.IsPhysicalDisk(name).Should().BeFalse();
    }

    [Test]
    public void LinuxSnapshot_AggregatesWholeDrivesAndDistinguishesUnavailableFromIdle()
    {
        var provider = new LinuxDiskInfoProvider();
        var elapsed = TimeSpan.FromSeconds(2);
        var baseline = provider.ReadSnapshot(
            ["8 0 sda 0 0 100 0 0 0 200 0 0 300 0",
             "8 1 sda1 0 0 100 0 0 0 200 0 0 300 0",
             "8 16 sdb 0 0 5 0 0 0 7 0 0 9 0"],
            elapsed, _ => "1");
        baseline.HasSample.Should().BeFalse();
        baseline.Devices!.Select(d => d.Name).Should().Equal("sda", "sdb");
        baseline.Devices!.Should().OnlyContain(d => !d.Sample.HasValue);

        var snapshot = provider.ReadSnapshot(
            ["8 0 sda 0 0 104 0 0 0 208 0 0 800 0",
             "8 16 sdb 0 0 5 0 0 0 7 0 0 9 0"],
            elapsed, _ => "1");
        snapshot.HasSample.Should().BeTrue();
        snapshot.ReadBytesPerSecond.Should().Be(1024);
        snapshot.WriteBytesPerSecond.Should().Be(2048);
        snapshot.ActivityPercent.Should().Be(25);
        snapshot.Devices![1].Sample!.Value.ActivityPercent.Should().Be(0);
    }

    [Test]
    public void LinuxSnapshot_RejectsReplacedOrResetCounters()
    {
        var provider = new LinuxDiskInfoProvider();
        var elapsed = TimeSpan.FromSeconds(1);
        provider.ReadSnapshot(["8 0 sda 0 0 9 0 0 0 9 0 0 9 0"], elapsed, _ => "1");
        var replacement = provider.ReadSnapshot(["8 0 sda 0 0 90 0 0 0 90 0 0 90 0"], elapsed, _ => "2");
        replacement.HasSample.Should().BeFalse();
        replacement.Devices!.Single().Sample.Should().BeNull();

        var reset = provider.ReadSnapshot(["8 0 sda 0 0 9 0 0 0 9 0 0 9 0"], elapsed, _ => "2");
        reset.Devices!.Single().Sample.Should().BeNull();
        provider.ReadSnapshot([], elapsed, _ => null).Devices.Should().BeEmpty();
        var reappeared = provider.ReadSnapshot(["8 0 sda 0 0 11 0 0 0 11 0 0 11 0"], elapsed, _ => "2");
        reappeared.Devices!.Single().Sample.Should().BeNull();
    }

    [Test]
    public void WindowsCounters_UseIdleTimeBaseAndRejectReset()
    {
        static CounterSample Counter(long raw, long @base, long clock) =>
            new(raw, @base, 0, 10_000_000, clock, 0, PerformanceCounterType.RateOfCountsPerSecond64);

        var previous = new WindowsDiskInfoProvider.DiskCounters(
            Counter(100, 0, 10_000_000), Counter(200, 0, 10_000_000), Counter(1000, 2000, 0));
        var current = new WindowsDiskInfoProvider.DiskCounters(
            Counter(3100, 0, 30_000_000), Counter(4200, 0, 30_000_000), Counter(5_001_000, 20_002_000, 0));

        var sample = WindowsDiskInfoProvider.Measure(previous, current);
        sample!.Value.ReadBytesPerSecond.Should().Be(1500);
        sample.Value.WriteBytesPerSecond.Should().Be(2000);
        sample.Value.ActivityPercent.Should().Be(75);
        WindowsDiskInfoProvider.Measure(current, previous).Should().BeNull();
    }

    [Test]
    public void StubDiskInfoProvider_ReportsUnavailable()
    {
        var provider = new StubDiskInfoProvider();

        var info = provider.GetDiskInfo();

        info.HasSample.Should().BeFalse();
        info.Devices.Should().BeNull();
        provider.SupportsActivityPercent.Should().BeFalse();
    }
}
