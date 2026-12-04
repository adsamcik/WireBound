#pragma warning disable CA1416 // These tests use counter samples without calling Windows APIs.

using WireBound.Platform.Windows.Services;

namespace WireBound.Tests.Platform;

public class WindowsGpuInfoProviderTests
{
    [Test]
    public void AdaptersUseTheirOwnBusiestEngineAndDedicatedMemoryCounter()
    {
        var readings = WindowsGpuInfoProvider.BuildReadings(
            [new(0x100000006, "First GPU", 8_000), new(6, "Second GPU", null), new(7, "Unsupported GPU", 5_000)],
            [
                ("pid_45_luid_0x00000001_0x00000006_phys_0_eng_0_engtype_3D", 30),
                ("pid_53_luid_0x00000001_0x00000006_phys_0_eng_0_engtype_3D", 25),
                ("pid_45_luid_0x00000001_0x00000006_phys_0_eng_1_engtype_Copy", 40),
                ("pid_89_luid_0x00000000_0x00000006_phys_0_eng_1_engtype_Copy", 0),
                ("pid_89_luid_0x00000000_0x00000007_phys_0_eng_1_engtype_Copy", double.NaN)
            ],
            [("luid_0x00000001_0x00000006_phys_0", 300), ("luid_0x00000000_0x00000006_phys_0", 0)], []);

        readings.Select(adapter => adapter.UtilizationPercent).Should().Equal(55, 0, null);
        readings.Select(adapter => adapter.VideoMemoryUsedBytes).Should().Equal(300, null, null);
        readings.Select(adapter => adapter.VideoMemoryTotalBytes).Should().Equal(8_000, null, 5_000);
    }

    [Test]
    public void LinkedAdapterDoesNotShowSingleNodeVramWhenAnotherNodeDropsOut()
    {
        DxgiGpuAdapters.Adapter[] adapters = [new(6, "Linked GPU", 8_000)];
        var linked = new HashSet<long>();
        WindowsGpuInfoProvider.BuildReadings(adapters, [], [("luid_0x0_0x6_phys_1", 400)], linked);

        var reading = WindowsGpuInfoProvider.BuildReadings(adapters, [], [("luid_0x0_0x6_phys_0", 300)], linked).Single();

        reading.VideoMemoryUsedBytes.Should().BeNull();
        reading.VideoMemoryTotalBytes.Should().BeNull();
    }
}
