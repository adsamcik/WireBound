using System.Net.NetworkInformation;
using WireBound.Platform.Abstract.Services;
using WireBound.Platform.Windows.Services;

namespace WireBound.Tests.Platform;

public class WindowsNetworkInterfaceTableProviderTests
{
    [Test]
    public void NativeTable_MatchesManagedInterfaceIdentityStatusAndCounters()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var provider = new WindowsNetworkInterfaceTableProvider();
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(nic => nic.OperationalStatus == OperationalStatus.Up && Guid.TryParse(nic.Id, out _)).ToArray();
        var before = new Dictionary<Guid, NetworkInterfaceCounters>();
        var after = new Dictionary<Guid, NetworkInterfaceCounters>();
        provider.TryRead(before).Should().BeTrue();
        foreach (var nic in interfaces)
        {
            var id = Guid.Parse(nic.Id);
            before.Should().ContainKey(id);
            before[id].IsUp.Should().BeTrue();
            var managed = nic.GetIPStatistics();
            provider.TryRead(after).Should().BeTrue();
            after.Should().ContainKey(id);
            managed.BytesReceived.Should().BeInRange(before[id].BytesReceived, after[id].BytesReceived);
            managed.BytesSent.Should().BeInRange(before[id].BytesSent, after[id].BytesSent);
        }
    }
}
