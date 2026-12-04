using Microsoft.Extensions.Logging;
using WireBound.Avalonia.Services;
using WireBound.Core.Models;
using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Tests.Services;

/// <summary>
/// Unit tests for SystemMonitorService
/// </summary>
public class SystemMonitorServiceTests : IDisposable
{
    private readonly ICpuInfoProvider _cpuProvider;
    private readonly IMemoryInfoProvider _memoryProvider;
    private readonly IDiskInfoProvider _diskProvider;
    private readonly ILogger<SystemMonitorService> _logger;
    private readonly SystemMonitorService _service;

    public SystemMonitorServiceTests()
    {
        _cpuProvider = Substitute.For<ICpuInfoProvider>();
        _cpuProvider.GetProcessorName().Returns("Test CPU");
        _cpuProvider.GetProcessorCount().Returns(8);
        _cpuProvider.GetCpuInfo().Returns(new CpuInfoData
        {
            UsagePercent = 50,
            PerCoreUsagePercent = [40, 60],
            KernelUsagePercent = 12,
            PerCoreKernelUsagePercent = [8, 16],
            ProcessorCount = 8
        });
        _cpuProvider.SupportsTemperature.Returns(true);
        _cpuProvider.SupportsPerCoreUsage.Returns(true);

        _memoryProvider = Substitute.For<IMemoryInfoProvider>();
        _memoryProvider.GetTotalPhysicalMemory().Returns(16_000_000_000L);
        _memoryProvider.GetMemoryInfo().Returns(new MemoryInfoData
        {
            TotalBytes = 16_000_000_000,
            UsedBytes = 8_000_000_000,
            AvailableBytes = 8_000_000_000
        });

        _diskProvider = Substitute.For<IDiskInfoProvider>();
        _diskProvider.SupportsActivityPercent.Returns(true);
        _diskProvider.GetDiskInfo().Returns(new DiskInfoData
        {
            ReadBytesPerSecond = 1_048_576,
            WriteBytesPerSecond = 524_288,
            ActivityPercent = 42
        });

        _logger = Substitute.For<ILogger<SystemMonitorService>>();

        _service = new SystemMonitorService(_cpuProvider, _memoryProvider, _diskProvider, _logger);
    }

    public void Dispose()
    {
        _service.Dispose();
        GC.SuppressFinalize(this);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Constructor Tests
    // ═══════════════════════════════════════════════════════════════════════

    [Test]
    public void Constructor_CallsGetProcessorName()
    {
        // Assert - constructor already called in setup
        _cpuProvider.Received(1).GetProcessorName();
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Poll Tests
    // ═══════════════════════════════════════════════════════════════════════

    [Test]
    public void Poll_UpdatesStatsFromProviders()
    {
        // Act
        _service.Poll();

        // Assert
        var stats = _service.GetCurrentStats();
        stats.Cpu.UsagePercent.Should().Be(50);
        stats.Cpu.PerCoreUsagePercent.Should().BeEquivalentTo([40, 60]);
        stats.Cpu.KernelUsagePercent.Should().Be(12);
        stats.Cpu.PerCoreKernelUsagePercent.Should().BeEquivalentTo([8, 16]);
        stats.Cpu.ProcessorCount.Should().Be(8);
        stats.Memory.TotalBytes.Should().Be(16_000_000_000);
        stats.Memory.UsedBytes.Should().Be(8_000_000_000);
        stats.Memory.AvailableBytes.Should().Be(8_000_000_000);
        stats.Disk.ReadBytesPerSecond.Should().Be(1_048_576);
        stats.Disk.WriteBytesPerSecond.Should().Be(524_288);
        stats.Disk.ActivityPercent.Should().Be(42);
    }

    [Test]
    public void Poll_FiresStatsUpdatedEvent()
    {
        // Arrange
        SystemStats? receivedStats = null;
        _service.StatsUpdated += (_, stats) => receivedStats = stats;

        // Act
        _service.Poll();

        // Assert
        receivedStats.Should().NotBeNull();
        receivedStats!.Cpu.UsagePercent.Should().Be(50);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // GetCurrentStats Tests
    // ═══════════════════════════════════════════════════════════════════════

    [Test]
    public void GetCurrentStats_BeforeFirstPoll_ReturnsDefault()
    {
        // Act
        var stats = _service.GetCurrentStats();

        // Assert - should be default SystemStats
        stats.Should().NotBeNull();
        stats.Cpu.Should().NotBeNull();
        stats.Memory.Should().NotBeNull();
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Delegation Tests
    // ═══════════════════════════════════════════════════════════════════════

    [Test]
    public void GetProcessorName_DelegatesToProvider()
    {
        // Act
        var name = _service.GetProcessorName();

        // Assert
        name.Should().Be("Test CPU");
    }

    [Test]
    public void GetProcessorCount_DelegatesToProvider()
    {
        // Act
        var count = _service.GetProcessorCount();

        // Assert
        count.Should().Be(8);
    }

    [Test]
    public void IsCpuTemperatureAvailable_DelegatesToProvider()
    {
        // Act
        var available = _service.IsCpuTemperatureAvailable;

        // Assert
        available.Should().BeTrue();
    }

    [Test]
    public void IsPerCoreUsageAvailable_DelegatesToProvider()
    {
        // Act
        var available = _service.IsPerCoreUsageAvailable;

        // Assert
        available.Should().BeTrue();
    }

    [Test]
    public void IsDiskActivityAvailable_DelegatesToProvider()
    {
        // Act
        var available = _service.IsDiskActivityAvailable;

        // Assert
        available.Should().BeTrue();
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Dispose Tests
    // ═══════════════════════════════════════════════════════════════════════

    [Test]
    public void Dispose_DisposesProvidersImplementingIDisposable()
    {
        // Arrange - create providers that implement IDisposable
        var disposableCpu = Substitute.For<ICpuInfoProvider, IDisposable>();
        disposableCpu.GetProcessorName().Returns("Disposable CPU");
        disposableCpu.GetProcessorCount().Returns(4);

        var disposableMemory = Substitute.For<IMemoryInfoProvider, IDisposable>();
        disposableMemory.GetTotalPhysicalMemory().Returns(8_000_000_000L);

        var disposableDisk = Substitute.For<IDiskInfoProvider, IDisposable>();
        disposableDisk.GetDiskInfo().Returns(new DiskInfoData());

        var svc = new SystemMonitorService(disposableCpu, disposableMemory, disposableDisk);

        // Act
        svc.Dispose();

        // Assert
        ((IDisposable)disposableCpu).Received(1).Dispose();
        ((IDisposable)disposableMemory).Received(1).Dispose();
        ((IDisposable)disposableDisk).Received(1).Dispose();
    }

    [Test]
    public void Poll_AfterDispose_ThrowsObjectDisposedException()
    {
        // Arrange
        var cpuProvider = Substitute.For<ICpuInfoProvider>();
        cpuProvider.GetProcessorName().Returns("CPU");
        cpuProvider.GetProcessorCount().Returns(4);
        var memProvider = Substitute.For<IMemoryInfoProvider>();
        memProvider.GetTotalPhysicalMemory().Returns(8_000_000_000L);
        var diskProvider = Substitute.For<IDiskInfoProvider>();
        diskProvider.GetDiskInfo().Returns(new DiskInfoData());

        var svc = new SystemMonitorService(cpuProvider, memProvider, diskProvider);
        svc.Dispose();

        // Act & Assert
        var action = () => svc.Poll();
        action.Should().Throw<ObjectDisposedException>();
    }

    [Test]
    public void Poll_OnlySamplesGpuWhenEnabled_AndStillPublishesCpuWhenGpuFails()
    {
        var gpu = Substitute.For<IGpuInfoProvider>();
        var adapter = new GpuAdapterInfo("1", "Discrete GPU", 0, 0, 8_000_000_000);
        gpu.GetAdapters().Returns(_ => new[] { adapter }, _ => throw new IOException());
        using var service = new SystemMonitorService(_cpuProvider, _memoryProvider, _diskProvider, _logger, gpu);

        service.Poll();
        service.GetCurrentStats().GpuAdapters.Should().BeNull();
        gpu.DidNotReceive().GetAdapters();

        service.SetGpuPollingEnabled(true);
        service.Poll();
        service.GetCurrentStats().GpuAdapters.Should().ContainSingle().Which.Should().Be(adapter);

        SystemStats? published = null;
        service.StatsUpdated += (_, stats) => published = stats;
        service.Poll();
        published.Should().NotBeNull();
        published!.Cpu.UsagePercent.Should().Be(50);
        published.GpuAdapters.Should().BeEmpty();

        service.SetGpuPollingEnabled(false);
        service.Poll();
        service.Poll();
        gpu.Received(1).StopSampling();
        service.GetCurrentStats().GpuAdapters.Should().BeNull();
    }
}
