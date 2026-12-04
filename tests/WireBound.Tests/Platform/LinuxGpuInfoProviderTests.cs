#pragma warning disable CA1416 // The fixture uses plain files and does not call native Linux APIs.

using WireBound.Platform.Linux.Services;

namespace WireBound.Tests.Platform;

public class LinuxGpuInfoProviderTests
{
    [Test]
    public void ReadsAmdCountersAndPreservesMissingReadingsForOtherAdapters()
    {
        var root = Directory.CreateTempSubdirectory("wirebound-gpu-");
        try
        {
            var amd = root.CreateSubdirectory("0000_01_00.0");
            File.WriteAllText(Path.Combine(amd.FullName, "class"), "0x030000\n");
            File.WriteAllText(Path.Combine(amd.FullName, "vendor"), "0x1002\n");
            File.WriteAllText(Path.Combine(amd.FullName, "product_name"), "Radeon test GPU\n");
            File.WriteAllText(Path.Combine(amd.FullName, "gpu_busy_percent"), "0\n");
            File.WriteAllText(Path.Combine(amd.FullName, "mem_info_vram_total"), "8589934592\n");
            var used = Path.Combine(amd.FullName, "mem_info_vram_used");
            File.WriteAllText(used, "3145728\n");

            var intel = root.CreateSubdirectory("0000_02_00.0");
            File.WriteAllText(Path.Combine(intel.FullName, "class"), "0x030200\n");
            File.WriteAllText(Path.Combine(intel.FullName, "vendor"), "0x8086\n");
            var audio = root.CreateSubdirectory("0000_02_00.1");
            File.WriteAllText(Path.Combine(audio.FullName, "class"), "0x040300\n");

            using var provider = new LinuxGpuInfoProvider(root.FullName);
            var readings = provider.GetAdapters();
            readings.Should().HaveCount(2);
            readings[0].Name.Should().StartWith("Radeon test GPU");
            readings[0].UtilizationPercent.Should().Be(0);
            readings[0].VideoMemoryUsedBytes.Should().Be(3_145_728);
            readings[0].VideoMemoryTotalBytes.Should().Be(8_589_934_592);
            readings[1].Name.Should().StartWith("Intel graphics");
            readings[1].UtilizationPercent.Should().BeNull();
            readings[1].VideoMemoryUsedBytes.Should().BeNull();

            File.Delete(used);
            var partial = provider.GetAdapters()[0];
            partial.UtilizationPercent.Should().Be(0);
            partial.VideoMemoryUsedBytes.Should().BeNull();
            partial.VideoMemoryTotalBytes.Should().Be(8_589_934_592);

            var power = amd.CreateSubdirectory("power");
            File.WriteAllText(Path.Combine(power.FullName, "runtime_status"), "suspended\n");
            provider.GetAdapters()[0].UtilizationPercent.Should().BeNull();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
