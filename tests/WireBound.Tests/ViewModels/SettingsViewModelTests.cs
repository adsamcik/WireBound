using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using WireBound.Avalonia.ViewModels;
using WireBound.Core;
using WireBound.Core.Models;
using WireBound.Core.Services;
using WireBound.Platform.Abstract.Services;
using IStartupService = WireBound.Platform.Abstract.Services.IStartupService;
using StartupState = WireBound.Platform.Abstract.Services.StartupState;

namespace WireBound.Tests.ViewModels;

/// <summary>
/// Unit tests for SettingsViewModel
/// </summary>
public class SettingsViewModelTests : IAsyncDisposable
{
    private readonly List<SettingsViewModel> _createdViewModels = [];
    private readonly IDataPersistenceService _persistence;
    private readonly INetworkMonitorService _networkMonitor;
    private readonly INetworkPollingBackgroundService _pollingService;
    private readonly IStartupService _startupService;
    private readonly IElevationService _elevationService;
    private readonly IProcessNetworkService _processNetworkService;
    private readonly IDataExportService _dataExport;
    private readonly IUpdateService _updateService;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly FakeTimeProvider _fakeTimeProvider = new();

    public SettingsViewModelTests()
    {
        _persistence = Substitute.For<IDataPersistenceService>();
        _networkMonitor = Substitute.For<INetworkMonitorService>();
        _pollingService = Substitute.For<INetworkPollingBackgroundService>();
        _startupService = Substitute.For<IStartupService>();
        _elevationService = Substitute.For<IElevationService>();
        _processNetworkService = Substitute.For<IProcessNetworkService>();
        _dataExport = Substitute.For<IDataExportService>();
        _updateService = Substitute.For<IUpdateService>();
        _logger = Substitute.For<ILogger<SettingsViewModel>>();

        SetupDefaultMocks();
    }

    private void SetupDefaultMocks()
    {
        // Setup network monitor
        _networkMonitor.GetAdapters(Arg.Any<bool>()).Returns(new List<NetworkAdapter>());

        // Setup persistence with default settings
        _persistence.GetSettingsAsync().Returns(CreateDefaultSettings());

        // Setup startup service
        _startupService.IsStartupSupported.Returns(true);
        _startupService.GetStartupStateAsync().Returns(StartupState.Disabled);
        _startupService.SetStartupWithResultAsync(Arg.Any<bool>()).Returns(StartupResult.Succeeded(StartupState.Disabled));
        _startupService.IsHelperStartupSupported.Returns(true);
        _startupService.IsHelperStartupEnabledAsync().Returns(false);
        _startupService.SetHelperStartupEnabledAsync(Arg.Any<bool>()).Returns(true);

        // Setup elevation service
        _elevationService.IsHelperConnected.Returns(false);
        _elevationService.RequiresElevation.Returns(true);
        _elevationService.IsElevationSupported.Returns(true);

        // Setup update service
        _updateService.CurrentVersion.Returns("0.9.0");
    }

    private static AppSettings CreateDefaultSettings()
    {
        return new AppSettings
        {
            PollingIntervalMs = 1000,
            UseIpHelperApi = false,
            IsPerAppTrackingEnabled = false,
            MinimizeToTray = true,
            StartMinimized = false,
            SpeedUnit = SpeedUnit.BytesPerSecond,
            ShowSystemMetricsInHeader = true,
            ShowCpuOverlayByDefault = false,
            ShowMemoryOverlayByDefault = false,
            ShowGpuMetrics = true,
            DefaultTimeRange = "FiveMinutes",
            PerformanceModeEnabled = false,
            ChartUpdateIntervalMs = 1000,
            DefaultInsightsPeriod = "ThisWeek"
        };
    }

    private SettingsViewModel CreateViewModel()
    {
        var viewModel = new SettingsViewModel(
            _persistence,
            _networkMonitor,
            _pollingService,
            _startupService,
            _elevationService,
            _processNetworkService,
            _dataExport,
            _updateService,
            _fakeTimeProvider,
            _logger);
        _createdViewModels.Add(viewModel);
        return viewModel;
    }

    #region Constructor Tests

    [Test]
    public async Task Constructor_InitializesWithDefaultSettings()
    {
        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.PollingIntervalMs.Should().Be(1000);
        viewModel.UseIpHelperApi.Should().BeFalse();
        viewModel.IsPerAppTrackingEnabled.Should().BeFalse();
    }

    [Test]
    public async Task Constructor_LoadsAdaptersFromNetworkMonitor()
    {
        // Arrange
        var adapters = new List<NetworkAdapter>
        {
            new() { Id = "eth0", Name = "Ethernet" },
            new() { Id = "wifi0", Name = "WiFi" }
        };
        _networkMonitor.GetAdapters(Arg.Any<bool>()).Returns(adapters);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert - Auto adapter + 2 real adapters
        viewModel.Adapters.Should().HaveCount(3);
    }

    [Test]
    public async Task Constructor_LoadsSettingsFromPersistence()
    {
        // Arrange
        var settings = new AppSettings
        {
            PollingIntervalMs = 2000,
            UseIpHelperApi = true,
            MinimizeToTray = false,
            StartMinimized = true,
            SpeedUnit = SpeedUnit.BitsPerSecond
        };
        _persistence.GetSettingsAsync().Returns(settings);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.PollingIntervalMs.Should().Be(2000);
        viewModel.UseIpHelperApi.Should().BeTrue();
        viewModel.MinimizeToTray.Should().BeFalse();
        viewModel.StartMinimized.Should().BeTrue();
        viewModel.SelectedSpeedUnit.Should().Be(SpeedUnit.BitsPerSecond);
    }

    #endregion

    #region Property Defaults Tests

    [Test]
    public void SpeedUnits_ContainsAllSpeedUnitValues()
    {
        // Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.SpeedUnits.Should().Contain(SpeedUnit.BytesPerSecond);
        viewModel.SpeedUnits.Should().Contain(SpeedUnit.BitsPerSecond);
        viewModel.SpeedUnits.Should().HaveCount(Enum.GetValues<SpeedUnit>().Length);
    }

    [Test]
    public void PollingIntervals_ContainsExpectedValues()
    {
        // Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.PollingIntervals.Should().BeEquivalentTo(new List<int> { 250, 500, 1000, 2000, 5000 });
    }

    [Test]
    public void TimeRangeOptions_ContainsExpectedValues()
    {
        // Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.TimeRangeOptions.Should().BeEquivalentTo(
            new List<string> { "OneMinute", "FiveMinutes", "FifteenMinutes", "OneHour" });
    }

    [Test]
    public void ChartUpdateIntervals_ContainsExpectedValues()
    {
        // Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.ChartUpdateIntervals.Should().BeEquivalentTo(
            new List<int> { 500, 750, 1000, 1500, 2000, 3000, 5000 });
    }

    [Test]
    public void InsightsPeriodOptions_ContainsExpectedValues()
    {
        // Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.InsightsPeriodOptions.Should().BeEquivalentTo(
            new List<string> { "Today", "ThisWeek", "ThisMonth" });
    }

    #endregion

    #region Auto-Save Scheduling Tests

    [Test]
    public async Task PollingIntervalMs_WhenChanged_UpdatesMonitoringAndSchedulesAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.PollingIntervalMs = 2000;

        // Advance fake time past debounce delay
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PendingAutoSaveTask!;

        // Assert
        _pollingService.Received(1).UpdatePollingInterval(2000);
        await _persistence.Received().SaveSettingsAsync(Arg.Any<AppSettings>());
    }

    [Test]
    public async Task UseIpHelperApi_WhenChanged_SchedulesAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.UseIpHelperApi = true;

        // Advance fake time past debounce delay
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PendingAutoSaveTask!;

        // Assert
        await _persistence.Received().SaveSettingsAsync(Arg.Any<AppSettings>());
    }

    [Test]
    public async Task MinimizeToTray_WhenChanged_SchedulesAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.MinimizeToTray = false;

        // Advance fake time past debounce delay
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PendingAutoSaveTask!;

        // Assert
        await _persistence.Received().SaveSettingsAsync(Arg.Any<AppSettings>());
    }

    [Test]
    public async Task SelectedSpeedUnit_WhenChanged_SchedulesAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.SelectedSpeedUnit = SpeedUnit.BitsPerSecond;

        // Advance fake time past debounce delay
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PendingAutoSaveTask!;

        // Assert
        await _persistence.Received().SaveSettingsAsync(Arg.Any<AppSettings>());
    }

    [Test]
    public async Task RapidChanges_DebouncesAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act - make rapid changes
        viewModel.PollingIntervalMs = 2000;
        viewModel.PollingIntervalMs = 3000;
        viewModel.PollingIntervalMs = 4000;

        // Advance fake time past debounce delay
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PendingAutoSaveTask!;

        // Assert - should debounce to fewer saves (ideally just one with final value)
        await _persistence.Received().SaveSettingsAsync(Arg.Is<AppSettings>(s => s.PollingIntervalMs == 4000));
    }

    [Test]
    public async Task DashboardSettings_WhenChanged_SchedulesAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.ShowSystemMetricsInHeader = false;

        // Advance fake time past debounce delay
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PendingAutoSaveTask!;

        // Assert
        await _persistence.Received().SaveSettingsAsync(Arg.Any<AppSettings>());
    }

    #endregion

    #region Elevation State Handling Tests

    [Test]
    public async Task IsElevated_ReflectsHelperConnectionState()
    {
        // Arrange
        _elevationService.IsHelperConnected.Returns(true);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.IsElevated.Should().BeTrue();
    }

    [Test]
    public async Task RequiresElevation_WhenHelperNotConnectedAndSupported_IsTrue()
    {
        // Arrange
        _elevationService.IsHelperConnected.Returns(false);
        _elevationService.RequiresElevation.Returns(true);
        _elevationService.IsElevationSupported.Returns(true);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.RequiresElevation.Should().BeTrue();
    }

    [Test]
    public async Task RequiresElevation_WhenHelperConnected_IsFalse()
    {
        // Arrange
        _elevationService.IsHelperConnected.Returns(true);
        _elevationService.RequiresElevation.Returns(false);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.RequiresElevation.Should().BeFalse();
    }

    [Test]
    public async Task HelperConnectionStateChanged_UpdatesElevationStatus()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act - Raise the event
        _elevationService.HelperConnectionStateChanged += Raise.Event<EventHandler<HelperConnectionStateChangedEventArgs>>(
            this, new HelperConnectionStateChangedEventArgs(true, "Connected"));

        // Need to update the mock return value for subsequent checks
        _elevationService.IsHelperConnected.Returns(true);

        // Assert
        viewModel.IsElevated.Should().BeTrue();
    }

    [Test]
    public async Task RequestElevationCommand_WhenNotSupported_DoesNotAttemptElevation()
    {
        // Arrange
        _elevationService.IsElevationSupported.Returns(false);
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        await viewModel.RequestElevationCommand.ExecuteAsync(null);

        // Assert
        await _elevationService.DidNotReceive().StartHelperAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RequestElevationCommand_WhenAlreadyConnected_DoesNotAttemptElevation()
    {
        // Arrange
        _elevationService.IsHelperConnected.Returns(true);
        _elevationService.IsElevationSupported.Returns(true);
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        await viewModel.RequestElevationCommand.ExecuteAsync(null);

        // Assert
        await _elevationService.DidNotReceive().StartHelperAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RequestElevationCommand_WhenSuccessful_AttemptsElevation()
    {
        // Arrange
        _elevationService.IsHelperConnected.Returns(false);
        _elevationService.IsElevationSupported.Returns(true);
        _elevationService.StartHelperAsync(Arg.Any<CancellationToken>()).Returns(ElevationResult.Success());

        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        await viewModel.RequestElevationCommand.ExecuteAsync(null);

        // Assert
        await _elevationService.Received(1).StartHelperAsync(Arg.Any<CancellationToken>());
    }

    #endregion

    #region Startup Service Integration Tests

    [Test]
    public async Task RequestElevation_ReportsBusyFailureAndCancellation_AndAllowsRetry()
    {
        var pending = new TaskCompletionSource<ElevationResult>();
        _elevationService.StartHelperAsync(Arg.Any<CancellationToken>()).Returns(pending.Task);
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        var request = viewModel.RequestElevationCommand.ExecuteAsync(null);
        viewModel.IsRequestingElevation.Should().BeTrue();
        viewModel.HelperActionStatus.Should().StartWith("Starting helper");
        pending.SetResult(ElevationResult.Failed("Scheduled task points at an old executable"));
        await request;
        viewModel.IsRequestingElevation.Should().BeFalse();
        viewModel.HelperActionStatus.Should().StartWith("Couldn't start helper");
        viewModel.HelperActionError.Should().Contain("old executable");

        _elevationService.StartHelperAsync(Arg.Any<CancellationToken>()).Returns(ElevationResult.Cancelled());
        await viewModel.RequestElevationCommand.ExecuteAsync(null);
        viewModel.HelperActionStatus.Should().Contain("cancelled");
        viewModel.HelperActionError.Should().BeNull();

        _elevationService.StartHelperAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _elevationService.IsHelperConnected.Returns(true);
            return Task.FromResult(ElevationResult.Success());
        });
        await viewModel.RequestElevationCommand.ExecuteAsync(null);
        viewModel.IsElevated.Should().BeTrue();
        viewModel.HelperActionStatus.Should().Be("Helper connected.");
        viewModel.HelperActionError.Should().BeNull();
    }

    [Test]
    public async Task RequestElevation_UnexpectedFailureIsVisible_AndClearsBusyState()
    {
        _elevationService.StartHelperAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ElevationResult>(new IOException("Helper launch unavailable")));
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        await viewModel.RequestElevationCommand.ExecuteAsync(null);
        viewModel.HelperActionError.Should().Be("Helper launch unavailable");
        viewModel.IsRequestingElevation.Should().BeFalse();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task StopElevation_StatusMatchesTheActualConnection(bool remainsConnected)
    {
        _elevationService.IsHelperConnected.Returns(true);
        _elevationService.StopHelperAsync().Returns(_ =>
        {
            _elevationService.IsHelperConnected.Returns(remainsConnected);
            return Task.CompletedTask;
        });
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        await viewModel.StopElevationCommand.ExecuteAsync(null);
        viewModel.IsElevated.Should().Be(remainsConnected);
        viewModel.HelperActionStatus.Should().Be(remainsConnected
            ? "Helper is still connected. Try stopping it again." : "Helper stopped.");
        viewModel.IsRequestingElevation.Should().BeFalse();
    }

    [Test]
    public async Task HelperFeedback_UpdatesWhenConnectionIsRecoveredOrLost()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        viewModel.HelperActionError = "Earlier start failed";
        _elevationService.HelperConnectionStateChanged += Raise.Event<EventHandler<HelperConnectionStateChangedEventArgs>>(
            this, new HelperConnectionStateChangedEventArgs(true, "Connected"));
        viewModel.HelperActionStatus.Should().Be("Helper connected.");
        viewModel.HelperActionError.Should().BeNull();
        _elevationService.HelperConnectionStateChanged += Raise.Event<EventHandler<HelperConnectionStateChangedEventArgs>>(
            this, new HelperConnectionStateChangedEventArgs(false, "Connection lost"));
        viewModel.IsElevated.Should().BeFalse();
        viewModel.HelperActionStatus.Should().Be("Helper disconnected. Start Helper to reconnect.");
    }

    [Test]
    public async Task StartWithWindows_WhenStartupEnabled_IsTrue()
    {
        // Arrange
        _startupService.GetStartupStateAsync().Returns(StartupState.Enabled);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.StartWithWindows.Should().BeTrue();
    }

    [Test]
    public async Task StartWithWindows_WhenStartupDisabled_IsFalse()
    {
        // Arrange
        _startupService.GetStartupStateAsync().Returns(StartupState.Disabled);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.StartWithWindows.Should().BeFalse();
    }

    [Test]
    public async Task IsStartupDisabledByUser_WhenDisabledByUser_IsTrue()
    {
        // Arrange
        _startupService.GetStartupStateAsync().Returns(StartupState.DisabledByUser);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.IsStartupDisabledByUser.Should().BeTrue();
    }

    [Test]
    public async Task IsStartupDisabledByPolicy_WhenDisabledByPolicy_IsTrue()
    {
        // Arrange
        _startupService.GetStartupStateAsync().Returns(StartupState.DisabledByPolicy);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.IsStartupDisabledByPolicy.Should().BeTrue();
    }

    [Test]
    public async Task WhenStartupNotSupported_StartWithWindowsIsFalse()
    {
        // Arrange
        _startupService.IsStartupSupported.Returns(false);

        // Act
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.StartWithWindows.Should().BeFalse();
        viewModel.IsStartupDisabledByUser.Should().BeFalse();
        viewModel.IsStartupDisabledByPolicy.Should().BeFalse();
    }

    [Test]
    public async Task SaveCommand_WhenStartupSupported_AppliesStartupSetting()
    {
        // Arrange
        _startupService.IsStartupSupported.Returns(true);
        _startupService.SetStartupWithResultAsync(true).Returns(StartupResult.Succeeded(StartupState.Enabled));

        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Change startup setting
        viewModel.StartWithWindows = true;

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert
        await _startupService.Received(1).SetStartupWithResultAsync(true);
    }

    [Test]
    public async Task StartHelperWithSystem_WhenHelperStartupEnabled_IsTrue()
    {
        // Arrange
        _startupService.IsHelperStartupSupported.Returns(true);
        _startupService.IsHelperStartupEnabledAsync().Returns(true);

        // Act
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Assert
        viewModel.StartHelperWithSystem.Should().BeTrue();
        viewModel.IsHelperStartupSupported.Should().BeTrue();
    }

    [Test]
    public async Task StartHelperWithSystem_WhenHelperStartupDisabled_IsFalse()
    {
        // Arrange
        _startupService.IsHelperStartupSupported.Returns(true);
        _startupService.IsHelperStartupEnabledAsync().Returns(false);

        // Act
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Assert
        viewModel.StartHelperWithSystem.Should().BeFalse();
    }

    [Test]
    public async Task StartHelperWithSystem_WhenNotSupported_IsFalse()
    {
        // Arrange
        _startupService.IsHelperStartupSupported.Returns(false);

        // Act
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Assert
        viewModel.StartHelperWithSystem.Should().BeFalse();
        viewModel.IsHelperStartupSupported.Should().BeFalse();
    }

    [Test]
    public async Task SaveCommand_WhenHelperStartupSupported_AppliesHelperStartupSetting()
    {
        // Arrange
        _startupService.IsHelperStartupSupported.Returns(true);
        _startupService.SetHelperStartupEnabledAsync(true).Returns(true);

        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Change helper startup setting
        viewModel.StartHelperWithSystem = true;

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert
        await _startupService.Received(1).SetHelperStartupEnabledAsync(true);
    }

    [Test]
    public async Task SaveCommand_WhenHelperStartupFails_RevertsToggle()
    {
        // Arrange
        _startupService.IsHelperStartupSupported.Returns(true);
        _startupService.SetHelperStartupEnabledAsync(true).Returns(false);
        _startupService.IsHelperStartupEnabledAsync().Returns(false);

        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Try to enable helper startup
        viewModel.StartHelperWithSystem = true;

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert - should revert to actual OS state
        viewModel.StartHelperWithSystem.Should().BeFalse();
    }

    [Test]
    public async Task StartHelperWithSystem_WhenChanged_TriggersAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Act
        viewModel.StartHelperWithSystem = true;

        // Wait for auto-save debounce
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(600));
        if (viewModel.PendingAutoSaveTask is not null)
            await viewModel.PendingAutoSaveTask;

        // Assert
        await _persistence.Received().SaveSettingsAsync(Arg.Is<AppSettings>(s => s.StartHelperWithSystem));
    }

    #endregion

    #region Memory Alert Explicit-Save Tests

    [Test]
    public async Task MemoryAlert_WhenChanged_MarksDirtyAndDoesNotAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Act
        viewModel.MemoryWarningThresholdPercent = 70;

        // Advance well past the auto-save debounce window
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(600));
        if (viewModel.PendingAutoSaveTask is not null)
            await viewModel.PendingAutoSaveTask;

        // Assert — memory edits flag unsaved changes and do NOT auto-save
        viewModel.HasUnsavedMemoryAlertChanges.Should().BeTrue();
        await _persistence.DidNotReceive().SaveSettingsAsync(Arg.Any<AppSettings>());
    }

    [Test]
    public async Task SaveMemoryAlerts_PersistsPushesAndClearsDirty()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        viewModel.MemoryAlertsEnabled = true;
        viewModel.MemoryWarningThresholdPercent = 70;
        viewModel.HasUnsavedMemoryAlertChanges.Should().BeTrue();

        // Act
        await viewModel.SaveMemoryAlertsCommand.ExecuteAsync(null);

        // Assert — persisted, pushed to the live detector, and dirty flag cleared
        await _persistence.Received().SaveSettingsAsync(
            Arg.Is<AppSettings>(s => s.MemoryAlertsEnabled && s.MemoryWarningThresholdPercent == 70));
        _pollingService.Received().UpdateMemoryAlertSettings(
            true, 70, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
        viewModel.HasUnsavedMemoryAlertChanges.Should().BeFalse();
    }

    [Test]
    public async Task Save_WhenHelperStartupUnchanged_DoesNotReinvokeElevatedRegistration()
    {
        // Baseline helper startup is false (IsHelperStartupEnabledAsync -> false).
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Change an unrelated, auto-saved setting (no startup change).
        viewModel.MinimizeToTray = false;
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(600));
        await viewModel.PendingAutoSaveTask!;

        // The elevated helper registration (the UAC source) must NOT be re-invoked.
        await _startupService.DidNotReceive().SetHelperStartupEnabledAsync(Arg.Any<bool>());
    }

    [Test]
    public async Task AutoSave_WhileMemoryAlertsDirty_PersistsCommittedNotDraftMemoryValues()
    {
        // Default committed warning threshold is 85 (from default settings).
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        // Edit a memory field (dirty, not committed via the memory save command).
        viewModel.MemoryWarningThresholdPercent = 70;
        viewModel.HasUnsavedMemoryAlertChanges.Should().BeTrue();

        // Trigger an unrelated auto-save.
        viewModel.MinimizeToTray = false;
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(600));
        await viewModel.PendingAutoSaveTask!;

        // The committed value (85) is persisted, NOT the unsaved draft (70).
        await _persistence.Received().SaveSettingsAsync(
            Arg.Is<AppSettings>(s => s.MemoryWarningThresholdPercent == 85));
        viewModel.HasUnsavedMemoryAlertChanges.Should().BeTrue();
    }

    [Test]
    public async Task SaveMemoryAlerts_WhenPersistFails_KeepsDirtyAndRestoresCommitted()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        viewModel.MemoryWarningThresholdPercent = 70;

        _persistence.SaveSettingsAsync(Arg.Any<AppSettings>())
            .Returns(Task.FromException(new InvalidOperationException("disk full")));

        // Act — the explicit save fails
        var act = async () => await viewModel.SaveMemoryAlertsCommand.ExecuteAsync(null);
        await act.Should().ThrowAsync<InvalidOperationException>();

        // Still dirty because the save did not complete
        viewModel.HasUnsavedMemoryAlertChanges.Should().BeTrue();

        // Committed snapshot was restored: a later auto-save persists the old 85, not 70.
        _persistence.ClearReceivedCalls();
        _persistence.SaveSettingsAsync(Arg.Any<AppSettings>()).Returns(Task.CompletedTask);
        viewModel.MinimizeToTray = false;
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(600));
        await viewModel.PendingAutoSaveTask!;
        await _persistence.Received().SaveSettingsAsync(
            Arg.Is<AppSettings>(s => s.MemoryWarningThresholdPercent == 85));
    }

    #endregion

    #region Per-App Tracking Toggle Tests

    [Test]
    public async Task IsPerAppTrackingEnabled_WhenEnabled_StartsProcessNetworkService()
    {
        // Arrange
        _processNetworkService.StartAsync().Returns(true);
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.IsPerAppTrackingEnabled = true;

        // Await the per-app tracking task
        await viewModel.PendingPerAppTrackingTask!;

        // Assert
        await _processNetworkService.Received(1).StartAsync();
    }

    [Test]
    public async Task IsPerAppTrackingEnabled_WhenDisabled_StopsProcessNetworkService()
    {
        // Arrange
        var settings = CreateDefaultSettings();
        settings.IsPerAppTrackingEnabled = true;
        _persistence.GetSettingsAsync().Returns(settings);

        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.IsPerAppTrackingEnabled = false;

        // Await the per-app tracking task
        await viewModel.PendingPerAppTrackingTask!;

        // Assert
        await _processNetworkService.Received(1).StopAsync();
    }

    [Test]
    public async Task IsPerAppTrackingEnabled_DuringLoading_DoesNotToggleService()
    {
        // Arrange
        var settings = CreateDefaultSettings();
        settings.IsPerAppTrackingEnabled = true;
        _persistence.GetSettingsAsync().Returns(settings);

        // Act - Create ViewModel (which loads settings including IsPerAppTrackingEnabled = true)
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert - Service should NOT be started during loading phase
        await _processNetworkService.DidNotReceive().StartAsync();
    }

    #endregion

    #region Dispose Tests

    [Test]
    public async Task Dispose_CancelsAutoSaveCts()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Trigger an auto-save to create a CancellationTokenSource
        viewModel.PollingIntervalMs = 2000;

        // Act & Assert - no exception should be thrown
        var action = () => viewModel.Dispose();
        action.Should().NotThrow();
    }

    [Test]
    public async Task Dispose_CanBeCalledMultipleTimes()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act & Assert - should not throw
        var action = () =>
        {
            viewModel.Dispose();
            viewModel.Dispose();
        };
        action.Should().NotThrow();
    }

    #endregion

    #region SaveCommand Tests

    [Test]
    public async Task SaveCommand_SavesAllSettings()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Modify settings
        viewModel.PollingIntervalMs = 2000;
        viewModel.UseIpHelperApi = true;

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert
        await _persistence.Received().SaveSettingsAsync(
            Arg.Is<AppSettings>(s =>
                s.PollingIntervalMs == 2000 &&
                s.UseIpHelperApi == true));
    }

    [Test]
    public async Task SaveCommand_AppliesUseIpHelperApiToNetworkMonitor()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        viewModel.UseIpHelperApi = true;

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert
        _networkMonitor.Received(1).SetUseIpHelperApi(true);
    }

    #endregion

    #region Update Commands Tests

    [Test]
    public async Task DownloadUpdateCommand_WhenNoPendingUpdate_DoesNothing()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        await viewModel.DownloadUpdateCommand.ExecuteAsync(null);

        // Assert
        await _updateService.DidNotReceive().DownloadUpdateAsync(
            Arg.Any<UpdateCheckResult>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DownloadUpdateCommand_WhenPendingUpdate_DownloadsAndSetsReadyToRestart()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        var update = new UpdateCheckResult("1.0.0", "https://example.com", null, new object(), CanInstallInApp: true);
        viewModel.SetAvailableUpdate(update);

        // Act
        await viewModel.DownloadUpdateCommand.ExecuteAsync(null);

        // Assert
        await _updateService.Received(1).DownloadUpdateAsync(
            update, Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>());
        viewModel.IsReadyToRestart.Should().BeTrue();
        viewModel.IsDownloading.Should().BeFalse();
    }

    [Test]
    public async Task DownloadUpdateCommand_WhenFails_SetsUpdateError()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        var update = new UpdateCheckResult("1.0.0", "https://example.com", null, new object(), CanInstallInApp: true);
        viewModel.SetAvailableUpdate(update);
        _updateService.DownloadUpdateAsync(Arg.Any<UpdateCheckResult>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new Exception("Network error")));

        // Act
        await viewModel.DownloadUpdateCommand.ExecuteAsync(null);

        // Assert
        viewModel.UpdateError.Should().Contain("Network error");
        viewModel.IsDownloading.Should().BeFalse();
        viewModel.IsReadyToRestart.Should().BeFalse();
    }

    [Test]
    public async Task CheckForUpdateManuallyCommand_WhenUpdateFound_SetsUpdateAvailable()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        var update = new UpdateCheckResult("2.0.0", "https://example.com/release", DateTimeOffset.UtcNow, new object(), CanInstallInApp: true);
        _updateService.CheckForUpdateAsync(Arg.Any<CancellationToken>()).Returns(update);
        _updateService.IsUpdateSupported.Returns(true);

        // Act
        await viewModel.CheckForUpdateManuallyCommand.ExecuteAsync(null);

        // Assert
        viewModel.UpdateAvailable.Should().BeTrue();
        viewModel.LatestVersion.Should().Be("2.0.0");
        viewModel.PendingUpdate.Should().Be(update);
        viewModel.IsUpdateSupported.Should().BeTrue();
    }

    [Test]
    public async Task CheckForUpdateManuallyCommand_WhenNoUpdate_DoesNotSetAvailable()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        _updateService.CheckForUpdateAsync(Arg.Any<CancellationToken>()).Returns((UpdateCheckResult?)null);

        // Act
        await viewModel.CheckForUpdateManuallyCommand.ExecuteAsync(null);

        // Assert
        viewModel.UpdateAvailable.Should().BeFalse();
        viewModel.UpdateStatusMessage.Should().Be("WireBound v0.9.0 is up to date.");
    }

    [Test]
    public async Task ApplyUpdateAndRestartCommand_WhenNoPendingUpdate_DoesNothing()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        await viewModel.ApplyUpdateAndRestartCommand.ExecuteAsync(null);

        // Assert
        await _updateService.DidNotReceive().ApplyUpdateAndRestartAsync(Arg.Any<UpdateCheckResult>());
    }

    [Test]
    public async Task DownloadUpdateCommand_WhenManualInstallerIsRequired_DoesNotDownload()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        var update = new UpdateCheckResult("1.0.0", "https://example.com", null, null, CanInstallInApp: false);
        viewModel.SetAvailableUpdate(update);

        await viewModel.DownloadUpdateCommand.ExecuteAsync(null);

        viewModel.RequiresManualUpdate.Should().BeTrue();
        viewModel.CanDownloadUpdate.Should().BeFalse();
        await _updateService.DidNotReceive().DownloadUpdateAsync(
            Arg.Any<UpdateCheckResult>(), Arg.Any<Action<int>?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CheckForUpdateManuallyCommand_WhenCheckFails_ShowsFailureInsteadOfUpToDate()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        _updateService.CheckForUpdateAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<UpdateCheckResult?>(new HttpRequestException("offline")));

        await viewModel.CheckForUpdateManuallyCommand.ExecuteAsync(null);

        viewModel.UpdateAvailable.Should().BeFalse();
        viewModel.UpdateError.Should().Contain("offline");
        viewModel.UpdateStatusMessage.Should().Be("The update check did not complete.");
    }

    [Test]
    public async Task LoadSettings_WhenUpdateIsPrepared_ShowsReadyToInstall()
    {
        var update = new UpdateCheckResult("1.0.0", "https://example.com", null, new object(), CanInstallInApp: true);
        _updateService.PreparedUpdate.Returns(update);

        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        viewModel.PendingUpdate.Should().Be(update);
        viewModel.IsReadyToRestart.Should().BeTrue();
        viewModel.UpdateStatusMessage.Should().Contain("ready to install");
    }

    [Test]
    public async Task ApplyUpdateAndRestartCommand_WhenReady_SavesSettingsBeforeApplying()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        var update = new UpdateCheckResult("1.0.0", "https://example.com", null, new object(), CanInstallInApp: true);
        viewModel.SetAvailableUpdate(update, readyToRestart: true);

        await viewModel.ApplyUpdateAndRestartCommand.ExecuteAsync(null);

        await _persistence.Received().SaveSettingsAsync(Arg.Any<AppSettings>());
        await _updateService.Received(1).ApplyUpdateAndRestartAsync(update);
    }

    [Test]
    public async Task ApplyUpdateAndRestartCommand_WhenValidationFails_ExposesCheckNow()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        var update = new UpdateCheckResult("1.0.0", "https://example.com", null, new object(), CanInstallInApp: true);
        viewModel.SetAvailableUpdate(update, readyToRestart: true);
        _updateService.ApplyUpdateAndRestartAsync(update)
            .Returns(Task.FromException(new InvalidOperationException("Release withdrawn. Check for updates again.")));

        await viewModel.ApplyUpdateAndRestartCommand.ExecuteAsync(null);

        viewModel.IsInstallingUpdate.Should().BeFalse();
        viewModel.IsReadyToRestart.Should().BeFalse();
        viewModel.UpdateAvailable.Should().BeFalse();
        viewModel.PendingUpdate.Should().BeNull();
        viewModel.UpdateError.Should().Contain("Release withdrawn");
        viewModel.CheckForUpdateManuallyCommand.CanExecute(null).Should().BeTrue();
    }

    [Test]
    public async Task ManualCheck_WhenDownloadedUpdateIsVerified_ShowsRestartInsteadOfDownload()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        var update = new UpdateCheckResult("1.0.0", "https://example.com", null, new object(), CanInstallInApp: true);
        _updateService.CheckForUpdateAsync(Arg.Any<CancellationToken>()).Returns(update);
        _updateService.PreparedUpdate.Returns(update);

        await viewModel.CheckForUpdateManuallyCommand.ExecuteAsync(null);

        viewModel.IsReadyToRestart.Should().BeTrue();
        viewModel.CanDownloadUpdate.Should().BeFalse();
    }

    [Test]
    public async Task CancelDownloadCommand_CancelsDownloadToken()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act & Assert - should not throw even without active download
        var action = () => viewModel.CancelDownloadCommand.Execute(null);
        action.Should().NotThrow();
    }

    [Test]
    public async Task AutoDownloadUpdates_WhenChanged_SchedulesAutoSave()
    {
        // Arrange
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Act
        viewModel.AutoDownloadUpdates = false;

        // Advance fake time past debounce delay
        _fakeTimeProvider.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PendingAutoSaveTask!;

        // Assert
        await _persistence.Received().SaveSettingsAsync(
            Arg.Is<AppSettings>(s => s.AutoDownloadUpdates == false));
    }

    [Test]
    public async Task LoadSettings_SetsIsUpdateSupported()
    {
        // Arrange
        _updateService.IsUpdateSupported.Returns(true);

        // Act
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.IsUpdateSupported.Should().BeTrue();
    }

    #endregion

    #region Auto Adapter Tests

    [Test]
    public async Task Constructor_LoadsAutoAdapterAsFirstItem()
    {
        // Arrange
        var adapters = new List<NetworkAdapter>
        {
            new() { Id = "eth0", Name = "Ethernet" },
            new() { Id = "wifi0", Name = "WiFi" }
        };
        _networkMonitor.GetAdapters(Arg.Any<bool>()).Returns(adapters);

        // Act
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.Adapters.Should().HaveCountGreaterThanOrEqualTo(1);
        viewModel.Adapters[0].Id.Should().Be(NetworkMonitorConstants.AutoAdapterId);
        viewModel.Adapters[0].Name.Should().Be("Auto");
    }

    [Test]
    public async Task Constructor_AutoAdapterHasAutoCategory()
    {
        // Arrange
        _networkMonitor.GetAdapters(Arg.Any<bool>()).Returns(new List<NetworkAdapter>());

        // Act
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.Adapters.Should().HaveCountGreaterThanOrEqualTo(1);
        viewModel.Adapters[0].Category.Should().Be("Auto");
    }

    [Test]
    public async Task Constructor_WithAutoSetting_SelectsAutoAdapter()
    {
        // Arrange
        var adapters = new List<NetworkAdapter>
        {
            new() { Id = "eth0", Name = "Ethernet" }
        };
        _networkMonitor.GetAdapters(Arg.Any<bool>()).Returns(adapters);
        _persistence.GetSettingsAsync().Returns(new AppSettings { SelectedAdapterId = "auto" });

        // Act
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.SelectedAdapter?.Id.Should().Be(NetworkMonitorConstants.AutoAdapterId);
    }

    [Test]
    public async Task AdapterChoices_KeepSavedMonitorAndTrayPinsUntilReconnect()
    {
        const string adapterId = "ethernet";
        _persistence.GetSettingsAsync().Returns(new AppSettings
        {
            SelectedAdapterId = adapterId,
            TrayTrafficAdapterId = adapterId
        });
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        viewModel.SelectedAdapter?.Id.Should().Be(adapterId);
        viewModel.SelectedTrayAdapter?.Id.Should().Be(adapterId);
        viewModel.SelectedTrayAdapter?.IsActive.Should().BeFalse();

        var reconnected = new NetworkAdapter { Id = adapterId, Name = "Ethernet", IsActive = true };
        _networkMonitor.GetAdapters(Arg.Any<bool>()).Returns(new[] { reconnected });
        _networkMonitor.AdaptersChanged += Raise.Event<EventHandler>(this, EventArgs.Empty);
        _fakeTimeProvider.Advance(TimeSpan.FromSeconds(1));

        viewModel.SelectedAdapter.Should().BeSameAs(reconnected);
        viewModel.SelectedTrayAdapter.Should().BeSameAs(reconnected);
        await _persistence.DidNotReceive().SaveSettingsAsync(Arg.Any<AppSettings>());
    }

    [Test]
    public async Task Constructor_WithEmptyAdapterList_StillHasAutoItem()
    {
        // Arrange
        _networkMonitor.GetAdapters(Arg.Any<bool>()).Returns(new List<NetworkAdapter>());

        // Act
        var viewModel = CreateViewModel();
        // Wait for async initialization to complete
        await viewModel.InitializationTask;

        // Assert
        viewModel.Adapters.Should().HaveCount(1);
        viewModel.Adapters[0].Id.Should().Be(NetworkMonitorConstants.AutoAdapterId);
    }

    #endregion

    public ValueTask DisposeAsync()
    {
        foreach (var vm in _createdViewModels)
        {
            vm.Dispose();
        }
        _createdViewModels.Clear();
        return ValueTask.CompletedTask;
    }
}
