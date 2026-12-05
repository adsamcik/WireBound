using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using WireBound.Avalonia.ViewModels;
using WireBound.Core;
using WireBound.Core.Helpers;
using WireBound.Core.Models;
using WireBound.Core.Services;
using WireBound.Avalonia.Services;
using WireBound.Tests.Fixtures;
using WireBound.Platform.Abstract.Models;

namespace WireBound.Tests.ViewModels;

/// <summary>
/// Tests the surface-scoped live process monitor. The process sampler is deliberately
/// pull-based and runs only for the unified dashboard and Processes surfaces.
/// </summary>
public class AppsViewModelTests : IAsyncDisposable
{
    [Test]
    public void WindowsProgramsAndStandaloneServices_UseFriendlyNamesAndCorrectRoles()
    {
        var item = new ProcessUsageDisplayItem(new()
        {
            ProcessId = 42,
            ProcessName = "dwm",
            ExecutablePath = "C:/Windows/System32/dwm.exe",
            WindowsProgram = new("Desktop Window Manager", true)
        });
        item.DisplayName.Should().Be("Desktop Window Manager");
        item.ProcessTypeLabel.Should().Be("Windows component");
        item.IsSystemProcess.Should().BeTrue();
        item.Matches("dwm").Should().BeTrue();
        item.Matches("Desktop Window Manager").Should().BeTrue();
        item.Update(new() { ProcessId = 42, ProcessName = "explorer", WindowsProgram = new("Windows Explorer", false) });
        item.IsSystemProcess.Should().BeFalse();
        item.ProcessTypeLabel.Should().Be("Windows app");
        item.Update(new() { ProcessId = 42, ProcessName = "msinfo32", ExecutablePath = "C:/Windows/System32/msinfo32.exe", WindowsProgram = new("System Information", null) });
        item.IsSystemProcess.Should().BeFalse();
        item.ProcessTypeLabel.Should().Be("Windows program");
        item.Update(new() { ProcessId = 42, ProcessName = "spoolsv", ServiceHost = new([new("Spooler", "Print Spooler")], false) });
        item.DisplayName.Should().Be("Print Spooler");
        item.ProcessTypeLabel.Should().Be("Windows service");
        item.IsSystemProcess.Should().BeTrue();
        item.ServiceDetails.Should().Contain("this service process");
        item.Matches("svchost").Should().BeFalse();
        item.Update(new()
        {
            ProcessId = 42,
            ProcessName = "MsMpEng",
            ServiceHost = new([new("WinDefend", "Microsoft Defender Antivirus Service")], false),
            WindowsProgram = new("Antimalware Service Executable", true)
        });
        item.Matches("Antimalware").Should().BeTrue();
    }

    [Test]
    public void ServiceHostRow_UsesNativeNamesSystemClassificationAndSearch()
    {
        var item = new ProcessUsageDisplayItem(new()
        {
            ProcessId = 42,
            ProcessName = "svchost",
            ExecutablePath = "C:/Windows/System32/svchost.exe",
            ServiceHost = new([new("wuauserv", "Windows Update"), new("BITS", "Background Intelligent Transfer Service")])
        });
        item.DisplayName.Should().Be("Service host: Windows Update +1");
        item.IsSystemProcess.Should().BeTrue();
        item.ProcessTypeLabel.Should().Be("Service host");
        item.Matches("bits").Should().BeTrue();
        item.Matches("Background Intelligent").Should().BeTrue();
        item.Matches("svchost").Should().BeTrue();
        item.ServiceDetails.Should().Contain("Windows Update (wuauserv)").And.Contain("whole host");

        item.Update(new() { ProcessId = 42, ProcessName = "svchost", ExecutablePath = "C:/Windows/System32/svchost.exe", ServiceHost = new([]) });
        item.DisplayName.Should().Be("Service host");
        item.Matches("bits").Should().BeFalse();
        item.ServiceDetails.Should().Contain("Service names unavailable");
    }

    private const long Kibibyte = 1024;
    private const long Mebibyte = 1024 * Kibibyte;

    private readonly IUiDispatcher _dispatcher = new SynchronousDispatcher();
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly IProcessUsageService _processUsageService;
    private readonly INavigationService _navigationService;
    private readonly ILogger<AppsViewModel> _logger;
    private readonly List<AppsViewModel> _createdViewModels = [];
    private string _currentRoute = Routes.Overview;

    public AppsViewModelTests()
    {
        _processUsageService = Substitute.For<IProcessUsageService>();
        _navigationService = Substitute.For<INavigationService>();
        _logger = Substitute.For<ILogger<AppsViewModel>>();

        _navigationService.CurrentView.Returns(_ => _currentRoute);
        ConfigureCapture();
    }

    [Test]
    public async Task ConfirmedMemoryAppContext_ShowsExactInstancesWithoutOptIn_AndRejectsRecycledPids()
    {
        var navigation = Substitute.For<INavigationService>();
        navigation.CurrentView.Returns(Routes.Apps);
        var context = new ProcessContextService();
        context.Set(new ProcessContext("app:browser", "browser", "exact executable group", DateTime.Now,
            new HashSet<ProcessInstanceId>(), new HashSet<ProcessInstanceId> { new(101, 7) }));
        ConfigureCapture(CreateSnapshot(101, "browser", startMarker: 7), CreateSnapshot(102, "browser", startMarker: 8));
        var viewModel = new AppsViewModel(_dispatcher, _processUsageService, navigation,
            timeProvider: _timeProvider, processContext: context);
        _createdViewModels.Add(viewModel);
        await WaitUntilAsync(() => viewModel.ProcessCount == 2);
        viewModel.IncludeLikelyMatches.Should().BeFalse();
        viewModel.HasLikelyContextMatches.Should().BeFalse();
        viewModel.ProcessItems.Select(i => i.ProcessId).Should().Equal(101);
        ConfigureCapture(CreateSnapshot(101, "browser", startMarker: 9));
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.ProcessItems.Should().BeEmpty();
        viewModel.EmptyLabel.Should().Be("Stopped");
    }

    [Test]
    public async Task WorkloadContext_RequiresOptInAndExactProcessGeneration()
    {
        _currentRoute = Routes.Apps;
        var context = new ProcessContextService();
        context.Set(new ProcessContext("wsl-host:101:7", "WSL utility VM host",
            "Process name: VmmemWSL", DateTime.Now,
            new HashSet<ProcessInstanceId> { new(101, 7) }));
        ConfigureCapture(
            CreateSnapshot(101, "VmmemWSL", startMarker: 7),
            CreateSnapshot(102, "VmmemWSL", startMarker: 8));
        var viewModel = new AppsViewModel(_dispatcher, _processUsageService,
            _navigationService, timeProvider: _timeProvider, processContext: context);
        _createdViewModels.Add(viewModel);
        await WaitUntilAsync(() => viewModel.ProcessCount == 2);

        viewModel.ProcessItems.Should().BeEmpty();
        viewModel.IncludeLikelyMatches = true;
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(101);

        ConfigureCapture(CreateSnapshot(101, "VmmemWSL", startMarker: 9));
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.ProcessItems.Should().BeEmpty();
    }

    [Test]
    public async Task Constructor_WhenRouteIsNotApps_DoesNotCaptureOrStartTimer()
    {
        // Arrange
        _currentRoute = Routes.Connections;
        ConfigureCapture(CreateSnapshot(processId: 101, processName: "code"));

        // Act
        var viewModel = CreateViewModel();
        await Task.Yield();

        // Assert
        viewModel.IsPageActive.Should().BeFalse();
        viewModel.ProcessItems.Should().BeEmpty();
        await _processUsageService.DidNotReceive().CaptureAsync(Arg.Any<CancellationToken>());

        // Advancing a fake clock makes this a deterministic assertion that the
        // inactive page did not leave a background timer behind.
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await Task.Yield();
        await _processUsageService.DidNotReceive().CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Constructor_WhenAppsRouteIsCurrent_CapturesInitialSnapshot()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var captureStarted = ConfigureCaptureWithSignal(
            CreateSnapshot(processId: 101, processName: "code", cpuPercent: 8.5, hasCpuSample: true));

        // Act
        var viewModel = CreateViewModel();
        await captureStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await Task.Yield();

        // Assert
        viewModel.IsPageActive.Should().BeTrue();
        viewModel.IsLoading.Should().BeFalse();
        viewModel.ProcessCount.Should().Be(1);
        viewModel.ProcessItems.Should().ContainSingle();
        await _processUsageService.Received(1).CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Constructor_WhenOverviewIsCurrent_CapturesDashboardContributors()
    {
        // Arrange
        _currentRoute = Routes.Overview;
        var captureStarted = ConfigureCaptureWithSignal(
            CreateSnapshot(processId: 101, processName: "code", cpuPercent: 8.5, hasCpuSample: true));

        // Act
        var viewModel = CreateViewModel();
        await captureStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await Task.Yield();

        // Assert
        viewModel.IsPageActive.Should().BeTrue();
        viewModel.ProcessItems.Should().ContainSingle();
        await _processUsageService.Received(1).CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    [Arguments(Routes.Overview)]
    [Arguments(Routes.Apps)]
    public async Task HidingWindow_StopsProcessSamplingUntilTheSamePageReturns(string route)
    {
        var navigation = new NavigationService();
        navigation.NavigateTo(route);
        ConfigureCapture(CreateSnapshot(101, "first"));
        var viewModel = new AppsViewModel(_dispatcher, _processUsageService, navigation, timeProvider: _timeProvider);
        _createdViewModels.Add(viewModel);
        await viewModel.InitializationTask;

        navigation.SetWindowHidden(true);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        viewModel.IsPageActive.Should().BeFalse();
        viewModel.ProcessItems.Should().ContainSingle(item => item.ProcessId == 101);
        await _processUsageService.Received(1).CaptureAsync(Arg.Any<CancellationToken>());

        ConfigureCapture(CreateSnapshot(202, "resumed"));
        navigation.SetWindowHidden(false);
        await WaitUntilAsync(() => viewModel.ProcessItems.Any(item => item.ProcessId == 202));
        navigation.CurrentView.Should().Be(route);
        viewModel.IsPageActive.Should().BeTrue();
        await _processUsageService.Received(2).CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task NavigationAway_CancelsInFlightCapture_AndStopsPeriodicCapture()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var captureStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var captureCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingCapture = new TaskCompletionSource<IReadOnlyList<ProcessUsageSnapshot>>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var token = callInfo.Arg<CancellationToken>();
                token.Register(() =>
                {
                    captureCancelled.TrySetResult();
                    pendingCapture.TrySetCanceled(token);
                });
                captureStarted.TrySetResult();
                return pendingCapture.Task;
            });

        var viewModel = CreateViewModel();
        await captureStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));

        // Act
        NavigateTo(Routes.Settings);
        await captureCancelled.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await Task.Yield();

        // Assert
        viewModel.IsPageActive.Should().BeFalse();

        _processUsageService.ClearReceivedCalls();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await Task.Yield();
        await _processUsageService.DidNotReceive().CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task NavigationBackToApps_ResumesWithOneFreshCapture()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var captureCount = 0;
        var secondCaptureStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                captureCount++;
                if (captureCount == 2)
                {
                    secondCaptureStarted.TrySetResult();
                }

                IReadOnlyList<ProcessUsageSnapshot> result =
                [
                    CreateSnapshot(
                        processId: captureCount == 1 ? 101 : 202,
                        processName: captureCount == 1 ? "first" : "resumed")
                ];
                return Task.FromResult(result);
            });

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => captureCount == 1);

        // Act
        NavigateTo(Routes.Settings);
        NavigateTo(Routes.Apps);
        await secondCaptureStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await Task.Yield();

        // Assert
        captureCount.Should().Be(2);
        viewModel.IsPageActive.Should().BeTrue();
        viewModel.ProcessItems.Should().ContainSingle();
        viewModel.ProcessItems[0].ProcessId.Should().Be(202);
    }

    [Test]
    public async Task Capture_MapsProcessSnapshotIntoDisplayAndSummaryMetrics()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var chromeMemory = 512 * Mebibyte;
        var workerMemory = 64 * Mebibyte;
        var chromeDownload = 2 * Mebibyte;
        var chromeUpload = 128 * Kibibyte;
        ConfigureCapture(
            CreateSnapshot(
                processId: 101,
                processName: "chrome",
                executablePath: "/opt/chrome/chrome",
                privateBytes: chromeMemory,
                workingSetBytes: chromeMemory,
                cpuPercent: 12.5,
                hasCpuSample: true,
                downloadSpeedBps: chromeDownload,
                uploadSpeedBps: chromeUpload,
                sessionBytesReceived: 9 * Mebibyte,
                sessionBytesSent: 3 * Mebibyte,
                hasNetworkStats: true),
            CreateSnapshot(
                processId: 102,
                processName: "worker",
                executablePath: "/opt/worker/worker",
                privateBytes: workerMemory,
                workingSetBytes: workerMemory,
                cpuPercent: 2.5,
                hasCpuSample: true));

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => viewModel.ProcessItems.Count == 2);

        // Assert
        var chrome = viewModel.ProcessItems.Single(item => item.ProcessId == 101);
        chrome.DisplayName.Should().Be("chrome");
        chrome.ProcessName.Should().Be("chrome");
        chrome.ExecutablePath.Should().Be("/opt/chrome/chrome");
        chrome.CpuDisplay.Should().Be("12.5%");
        chrome.MemoryDisplay.Should().Be(ByteFormatter.FormatBytes(chromeMemory));
        chrome.PrivateMemoryDisplay.Should().Be(ByteFormatter.FormatBytes(chromeMemory));
        chrome.DownloadDisplay.Should().Be(ByteFormatter.FormatSpeed(chromeDownload));
        chrome.UploadDisplay.Should().Be(ByteFormatter.FormatSpeed(chromeUpload));
        chrome.SessionDownloadDisplay.Should().Be(ByteFormatter.FormatBytes(9 * Mebibyte));
        chrome.SessionUploadDisplay.Should().Be(ByteFormatter.FormatBytes(3 * Mebibyte));
        chrome.SessionTotalDisplay.Should().Be(ByteFormatter.FormatBytes(12 * Mebibyte));
        chrome.ProcessTypeLabel.Should().Be("User process");
        chrome.ExecutablePathDisplay.Should().Be("/opt/chrome/chrome");
        chrome.NetworkTelemetryLabel.Should().Be("Measured traffic");
        chrome.HasCpuSample.Should().BeTrue();
        chrome.HasNetworkStats.Should().BeTrue();

        viewModel.ProcessCount.Should().Be(2);
        // Per-process working sets and network data are not complete machine totals.
        viewModel.TotalCpu.Should().Be("—");
        viewModel.TotalMemory.Should().Be("—");
        viewModel.TotalDownloadSpeed.Should().Be("—");
        viewModel.TotalUploadSpeed.Should().Be("—");
    }

    [Test]
    public async Task Filters_CanHideSystemProcesses_AndApplySearchLocally()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        ConfigureCapture(
            CreateSnapshot(processId: 4, processName: "System", executablePath: string.Empty),
            CreateSnapshot(processId: 101, processName: "chrome", executablePath: "/opt/chrome/chrome"),
            CreateSnapshot(processId: 202, processName: "code", executablePath: "/opt/code/code"));

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => viewModel.ProcessCount == 3);

        // Assert - the total tracks the full snapshot and system processes can
        // be included for a complete Task Manager-style view.
        viewModel.ShowSystemProcesses.Should().BeTrue();
        viewModel.IsAllProcessesScope.Should().BeTrue();
        viewModel.IsUserProcessesScope.Should().BeFalse();
        viewModel.HasActiveProcessFilter.Should().BeFalse();
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().BeEquivalentTo(new[] { 4, 101, 202 });

        // Act
        viewModel.ShowUserProcessesCommand.Execute(null);

        // Assert
        viewModel.IsAllProcessesScope.Should().BeFalse();
        viewModel.IsUserProcessesScope.Should().BeTrue();
        viewModel.HasActiveProcessFilter.Should().BeTrue();
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().BeEquivalentTo(new[] { 101, 202 });

        // Act
        viewModel.SearchText = "202";

        // Assert
        viewModel.ProcessItems.Should().ContainSingle();
        viewModel.ProcessItems[0].ProcessName.Should().Be("code");
        viewModel.HasSearchText.Should().BeTrue();

        // Act - the command bar can reset both controls without another capture.
        viewModel.ClearSearchCommand.Execute(null);
        viewModel.ShowAllProcessesCommand.Execute(null);

        // Assert
        viewModel.HasSearchText.Should().BeFalse();
        viewModel.HasActiveProcessFilter.Should().BeFalse();
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().BeEquivalentTo(new[] { 4, 101, 202 });
        await _processUsageService.Received(1).CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ColumnPicker_RestoresLastSelectionAndFallsBackToAVisibleSort()
    {
        NavigateTo(Routes.Apps);
        var folder = Directory.CreateTempSubdirectory("wirebound-process-columns");
        try
        {
            var path = Path.Combine(folder.FullName, "columns.txt");
            var viewModel = CreateViewModel(new ProcessColumnPreferences(path));
            await viewModel.ColumnPreferencesTask;

            viewModel.PidColumn.IsVisible.Should().BeFalse();
            viewModel.CpuColumn.IsVisible.Should().BeTrue();
            viewModel.SessionColumn.IsVisible.Should().BeTrue();

            var showPid = viewModel.ToggleProcessColumnCommand.ExecuteAsync(viewModel.PidColumn);
            var hideCpu = viewModel.ToggleProcessColumnCommand.ExecuteAsync(viewModel.CpuColumn);
            await viewModel.DisposeAsync();
            (showPid.IsCompletedSuccessfully && hideCpu.IsCompletedSuccessfully).Should().BeTrue();

            viewModel.NameColumn.IsActiveSort.Should().BeTrue();
            viewModel.SortDescending.Should().BeFalse();

            var reopened = CreateViewModel(new ProcessColumnPreferences(path));
            await reopened.ColumnPreferencesTask;
            reopened.PidColumn.IsVisible.Should().BeTrue();
            reopened.CpuColumn.IsVisible.Should().BeFalse();
            reopened.SessionColumn.IsVisible.Should().BeTrue();
            reopened.NameColumn.IsActiveSort.Should().BeTrue();

            foreach (var column in reopened.MetricColumns.Where(option => option.IsVisible).ToArray())
            {
                await reopened.ToggleProcessColumnCommand.ExecuteAsync(column);
            }

            var nameOnly = CreateViewModel(new ProcessColumnPreferences(path));
            await nameOnly.ColumnPreferencesTask;
            nameOnly.MetricColumns.Should().OnlyContain(column => !column.IsVisible);
            nameOnly.NameColumn.IsActiveSort.Should().BeTrue();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task AdditionalColumns_SortByNumericValuesAndKeepUnavailableTrafficLast()
    {
        NavigateTo(Routes.Apps);
        ConfigureCapture(
            CreateSnapshot(4, "unavailable", privateBytes: 300, sessionBytesSent: 999),
            CreateSnapshot(15, "higher", privateBytes: 200, sessionBytesReceived: 60, sessionBytesSent: 60, hasNetworkStats: true),
            CreateSnapshot(7, "lower", privateBytes: 100, sessionBytesReceived: 100, hasNetworkStats: true));
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        viewModel.ToggleSortCommand.Execute(ProcessUsageSortColumn.Session);
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(15, 7, 4);
        viewModel.ToggleSortCommand.Execute(ProcessUsageSortColumn.Session);
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(7, 15, 4);

        await viewModel.ToggleProcessColumnCommand.ExecuteAsync(viewModel.PidColumn);
        viewModel.ToggleSortCommand.Execute(ProcessUsageSortColumn.Pid);
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(4, 7, 15);

        viewModel.PrivateMemoryColumn.IsVisible.Should().BeTrue();
        viewModel.ToggleSortCommand.Execute(ProcessUsageSortColumn.PrivateMemory);
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(4, 15, 7);
    }

    [Test]
    public async Task ToggleSortCommand_SortsByNameThenNetworkDownload()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        ConfigureCapture(
            CreateSnapshot(processId: 1, processName: "zulu", executablePath: "/opt/zulu/zulu", downloadSpeedBps: 4 * Mebibyte, hasNetworkStats: true),
            CreateSnapshot(processId: 2, processName: "alpha", executablePath: "/opt/alpha/alpha", downloadSpeedBps: 3 * Mebibyte, hasNetworkStats: true),
            CreateSnapshot(processId: 3, processName: "bravo", executablePath: "/opt/bravo/bravo", downloadSpeedBps: 2 * Mebibyte, hasNetworkStats: true));

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => viewModel.ProcessItems.Count == 3);

        // Act
        viewModel.ToggleSortCommand.Execute(ProcessUsageSortColumn.Name);

        // Assert
        viewModel.SortColumn.Should().Be(ProcessUsageSortColumn.Name);
        viewModel.SortDescending.Should().BeFalse();
        viewModel.NameColumn.IsActiveSort.Should().BeTrue();
        viewModel.CpuColumn.IsActiveSort.Should().BeFalse();
        viewModel.ProcessItems.Select(item => item.ProcessName)
            .Should().Equal("alpha", "bravo", "zulu");

        // Act
        viewModel.ToggleSortCommand.Execute(ProcessUsageSortColumn.Download);

        // Assert
        viewModel.SortColumn.Should().Be(ProcessUsageSortColumn.Download);
        viewModel.SortDescending.Should().BeTrue();
        viewModel.NameColumn.IsActiveSort.Should().BeFalse();
        viewModel.DownloadColumn.IsActiveSort.Should().BeTrue();
        viewModel.ProcessItems.Select(item => item.ProcessName)
            .Should().Equal("zulu", "alpha", "bravo");
    }

    [Test]
    public async Task RefreshCommand_WhenPageActive_ReplacesTheSnapshot()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var snapshots = new Queue<IReadOnlyList<ProcessUsageSnapshot>>(
        [
            [CreateSnapshot(processId: 101, processName: "before")],
            [CreateSnapshot(processId: 202, processName: "after")]
        ]);
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(snapshots.Dequeue()));

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => viewModel.ProcessItems.SingleOrDefault()?.ProcessId == 101);
        _processUsageService.ClearReceivedCalls();

        // Act
        await viewModel.RefreshCommand.ExecuteAsync(null);

        // Assert
        viewModel.ProcessItems.Should().ContainSingle();
        viewModel.ProcessItems[0].ProcessId.Should().Be(202);
        await _processUsageService.Received(1).CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Refresh_WithUnchangedVisibleOrder_UpdatesRowsWithoutResettingTheVirtualizedCollection()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var snapshots = new Queue<IReadOnlyList<ProcessUsageSnapshot>>(
        [
            [
                CreateSnapshot(processId: 101, processName: "alpha", cpuPercent: 5, hasCpuSample: true),
                CreateSnapshot(processId: 202, processName: "bravo", cpuPercent: 2, hasCpuSample: true)
            ],
            [
                CreateSnapshot(processId: 101, processName: "alpha", cpuPercent: 8, hasCpuSample: true),
                CreateSnapshot(processId: 202, processName: "bravo", cpuPercent: 3, hasCpuSample: true)
            ]
        ]);
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(snapshots.Dequeue()));

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => viewModel.ProcessItems.Count == 2);
        var alpha = viewModel.ProcessItems.Single(item => item.ProcessId == 101);
        var collectionResets = 0;
        viewModel.ProcessItems.CollectionChanged += (_, eventArgs) =>
        {
            if (eventArgs.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                collectionResets++;
            }
        };

        // Act
        await viewModel.RefreshCommand.ExecuteAsync(null);

        // Assert
        collectionResets.Should().Be(0);
        viewModel.ProcessItems.Single(item => item.ProcessId == 101).Should().BeSameAs(alpha);
        alpha.CpuDisplay.Should().Be("8.0%");
    }

    [Test]
    public async Task Refresh_WhenLiveSortOrderChanges_KeepsSelectedProcessAnchoredWithoutReset()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var snapshots = new Queue<IReadOnlyList<ProcessUsageSnapshot>>(
        [
            [
                CreateSnapshot(processId: 101, processName: "alpha", cpuPercent: 20, hasCpuSample: true),
                CreateSnapshot(processId: 202, processName: "bravo", cpuPercent: 10, hasCpuSample: true)
            ],
            [
                CreateSnapshot(processId: 101, processName: "alpha", cpuPercent: 1, hasCpuSample: true),
                CreateSnapshot(processId: 202, processName: "bravo", cpuPercent: 40, hasCpuSample: true)
            ]
        ]);
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(snapshots.Dequeue()));

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => viewModel.ProcessItems.Count == 2);
        var alpha = viewModel.ProcessItems[0];
        viewModel.SelectedProcess = alpha;
        var collectionResets = 0;
        viewModel.ProcessItems.CollectionChanged += (_, eventArgs) =>
        {
            if (eventArgs.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                collectionResets++;
            }
        };

        // Act
        await viewModel.RefreshCommand.ExecuteAsync(null);

        // Assert - values continue updating, but the inspected row and keyboard
        // focus target do not chase the newly highest CPU consumer.
        collectionResets.Should().Be(0);
        viewModel.SelectedProcess.Should().BeSameAs(alpha);
        viewModel.ProcessItems[0].Should().BeSameAs(alpha);
        alpha.CpuDisplay.Should().Be("1.0%");
        viewModel.HasSelectedProcess.Should().BeTrue();

        // The inspector can be dismissed without mutating the process list.
        viewModel.CloseProcessDetailsCommand.Execute(null);
        viewModel.SelectedProcess.Should().BeNull();
        viewModel.HasSelectedProcess.Should().BeFalse();
    }

    [Test]
    public async Task Pause_HoldsVisibleRowsAndSelectedValuesWhileSamplingContinues_ThenResumesWithFilters()
    {
        NavigateTo(Routes.Apps);
        ConfigureCapture(
            CreateSnapshot(101, "alpha", executablePath: "/work/alpha", cpuPercent: 20, hasCpuSample: true),
            CreateSnapshot(202, "bravo", executablePath: "/work/bravo", cpuPercent: 10, hasCpuSample: true));
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        var alpha = viewModel.ProcessItems[0];
        viewModel.SelectedProcess = alpha;
        viewModel.SearchText = "/work";

        ConfigureCapture(
            CreateSnapshot(101, "alpha", executablePath: "/work/alpha", cpuPercent: 1, hasCpuSample: true),
            CreateSnapshot(202, "bravo", executablePath: "/work/bravo", cpuPercent: 40, hasCpuSample: true));
        await viewModel.RefreshCommand.ExecuteAsync(null);
        var snapshotTime = viewModel.LastUpdated;
        var displayedGroups = viewModel.ProcessRows.Where(row => row.IsAppGroup).ToArray();
        viewModel.CloseProcessDetailsCommand.Execute(null);
        viewModel.ToggleUpdatesPausedCommand.Execute(null);
        viewModel.SelectedProcess = alpha;

        ConfigureCapture(
            CreateSnapshot(101, "alpha", executablePath: "/work/alpha", cpuPercent: 7, hasCpuSample: true),
            CreateSnapshot(303, "charlie", executablePath: "/other/charlie", cpuPercent: 50, hasCpuSample: true));
        _timeProvider.Advance(TimeSpan.FromSeconds(2));
        await _processUsageService.Received(3).CaptureAsync(Arg.Any<CancellationToken>());
        viewModel.LastUpdated.Should().Be(snapshotTime);
        viewModel.LastUpdatedLabel.Should().Be($"Paused at {snapshotTime:HH:mm:ss}");
        viewModel.CanRefresh.Should().BeFalse();
        viewModel.SelectedProcess.Should().BeSameAs(alpha);
        alpha.CpuPercent.Should().Be(1);
        viewModel.ProcessRows.Where(row => row.IsAppGroup).Should().Equal(displayedGroups);
        viewModel.ProcessRows.Single(row => row.IsAppGroup && row.ExecutablePath == "/work/alpha").CpuPercent.Should().Be(1);
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(101, 202);

        viewModel.SearchText = "bravo";
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(202);
        viewModel.SearchText = "/work";
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(101, 202);
        viewModel.ProcessRows.Where(row => row.IsAppGroup).Should().Equal(displayedGroups);
        viewModel.SelectedProcess = alpha;

        viewModel.ToggleUpdatesPausedCommand.Execute(null);
        viewModel.IsUpdatesPaused.Should().BeFalse();
        viewModel.LastUpdated.Should().BeAfter(snapshotTime!.Value);
        viewModel.SearchText.Should().Be("/work");
        viewModel.ProcessItems.Should().ContainSingle().Which.Should().BeSameAs(alpha);
        viewModel.SelectedProcess.Should().BeSameAs(alpha);
        alpha.CpuPercent.Should().Be(7);
        viewModel.ProcessRows.Single(row => row.IsAppGroup).CpuPercent.Should().Be(7);
        viewModel.ProcessCount.Should().Be(2);
    }

    [Test]
    public async Task LeavingPausedProcessesForOverview_ShowsLatestRowsWithoutRestartingSampling()
    {
        NavigateTo(Routes.Apps);
        ConfigureCapture(CreateSnapshot(101, "old"));
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;
        viewModel.ToggleUpdatesPausedCommand.Execute(null);
        ConfigureCapture(CreateSnapshot(202, "current"));
        _timeProvider.Advance(TimeSpan.FromSeconds(2));

        NavigateTo(Routes.Overview);

        viewModel.ToggleUpdatesPausedCommand.CanExecute(null).Should().BeFalse();
        viewModel.IsUpdatesPaused.Should().BeFalse();
        viewModel.ProcessItems.Select(item => item.ProcessId).Should().Equal(202);
        _processUsageService.Received(1).Reset();
        await _processUsageService.Received(2).CaptureAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Refresh_WhenSelectedProcessExits_ClosesItsDetails()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        var snapshots = new Queue<IReadOnlyList<ProcessUsageSnapshot>>(
        [
            [CreateSnapshot(processId: 101, processName: "before")],
            [CreateSnapshot(processId: 202, processName: "after")]
        ]);
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(snapshots.Dequeue()));

        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => viewModel.ProcessItems.SingleOrDefault()?.ProcessId == 101);
        viewModel.SelectedProcess = viewModel.ProcessItems[0];

        // Act
        await viewModel.RefreshCommand.ExecuteAsync(null);

        // Assert
        viewModel.SelectedProcess.Should().BeNull();
        viewModel.HasSelectedProcess.Should().BeFalse();
        viewModel.ProcessItems.Should().ContainSingle(item => item.ProcessId == 202);
    }

    [Test]
    public async Task GroupedProcesses_UseExactPathsAndPreserveAppTotalsDuringPidSearch()
    {
        _currentRoute = Routes.Apps;
        ConfigureCapture(
            new() { ProcessId = 101, StartMarker = 1, ProcessName = "browser", ExecutablePath = "/opt/browser",
                WorkingSetBytes = 90_000, PrivateBytes = 4_000, HasCpuSample = true, CpuPercent = 7,
                HasNetworkStats = true, NetworkMeasurement = TrafficMeasurement.Measured, DownloadSpeedBps = 1024 },
            new() { ProcessId = 202, StartMarker = 2, ProcessName = "renderer", ExecutablePath = "/opt/browser",
                WorkingSetBytes = 90_000, PrivateBytes = 8_000, HasCpuSample = true, CpuPercent = 3,
                HasNetworkStats = true, NetworkMeasurement = TrafficMeasurement.Estimated, DownloadSpeedBps = 1024 },
            new() { ProcessId = 303, ProcessName = "browser", ExecutablePath = "/opt/browser", PrivateBytes = 4_000 },
            new() { ProcessId = 404, ProcessName = "browser", ExecutablePath = "/home/browser" },
            new() { ProcessId = 505, ProcessName = "browser" },
            new() { ProcessId = 606, ProcessName = "browser" });
        var viewModel = CreateViewModel();
        await viewModel.InitializationTask;

        viewModel.ProcessRows.Should().HaveCount(4);
        viewModel.ProcessRows.Where(row => !row.IsAppGroup).Select(row => row.ProcessId)
            .Should().BeEquivalentTo(new[] { 505, 606 });
        viewModel.ProcessRows.Where(row => row.IsAppGroup).Select(row => row.ExecutablePath)
            .Should().BeEquivalentTo(new[] { "/opt/browser", "/home/browser" });
        var group = viewModel.ProcessRows.Single(row => row.ExecutablePath == "/opt/browser");
        group.IsExpanded.Should().BeFalse();
        group.CpuPercent.Should().Be(10);
        group.PrivateBytes.Should().Be(16_000);
        group.MemoryDisplay.Should().Be("—");
        group.PidDisplay.Should().Be("—");
        group.DownloadDisplay.Should().StartWith("≈");
        group.ShowsPartialTraffic.Should().BeTrue();

        viewModel.SearchText = "202";
        viewModel.ProcessRows.Should().HaveCount(2);
        viewModel.ProcessRows[0].Should().BeSameAs(group);
        group.PrivateBytes.Should().Be(16_000);
        group.ProcessIdLabel.Should().Be("1 of 3 processes match");
        var child = viewModel.ProcessRows[1];
        child.ProcessId.Should().Be(202);
        child.WorkingSetBytes.Should().Be(90_000);
        viewModel.SelectedProcess = child;

        viewModel.SearchText = string.Empty;
        await viewModel.RefreshCommand.ExecuteAsync(null);
        group.IsExpanded.Should().BeTrue();
        viewModel.SelectedProcess.Should().BeSameAs(child);
        viewModel.ToggleGroupCommand.Execute(group);
        group.IsExpanded.Should().BeFalse();
        viewModel.SelectedProcess.Should().BeSameAs(group);
    }

    [Test]
    public async Task SteamGroup_UsesTheRunningClientFromTheSameInstallation()
    {
        _navigationService.CurrentView.Returns(Routes.Apps);
        var clientPath = OperatingSystem.IsWindows() ? @"D:\Apps\Steam\steam.exe" : "/opt/Steam/ubuntu12_32/steam";
        var helperPath = OperatingSystem.IsWindows() ? @"D:\Apps\Steam\bin\cef\cef.win64\steamwebhelper.exe"
            : "/opt/Steam/ubuntu12_64/steamwebhelper";
        var otherHelperPath = helperPath.Replace("Steam", "OtherSteam", StringComparison.Ordinal);
        var unrelatedPath = OperatingSystem.IsWindows() ? @"D:\Apps\Steam\steamapps\common\Game\steamwebhelper.exe"
            : "/opt/Steam/steamapps/common/Game/steamwebhelper";
        ProcessUsageSnapshot client = new()
        {
            ProcessId = 214, ProcessName = "steam", ExecutablePath = clientPath,
            WindowsProgram = new("Steam", false), HasCpuSample = true, CpuPercent = 1,
            HasNetworkStats = true, NetworkMeasurement = TrafficMeasurement.Measured, DownloadSpeedBps = 1024
        };
        ProcessUsageSnapshot helper = new()
        {
            ProcessId = 101, ProcessName = "steamwebhelper", ExecutablePath = helperPath,
            WindowsProgram = new("Steam Client WebHelper", false), HasCpuSample = true, CpuPercent = 4,
            HasNetworkStats = true, NetworkMeasurement = TrafficMeasurement.Measured, DownloadSpeedBps = 3072
        };
        ConfigureCapture(client, helper,
            new() { ProcessId = 303, ProcessName = "steamwebhelper", ExecutablePath = otherHelperPath },
            new() { ProcessId = 401, ProcessName = "steamwebhelper", ExecutablePath = unrelatedPath });
        var context = new AppTrafficContext();
        using var vm = new AppsViewModel(_dispatcher, _processUsageService, _navigationService, timeProvider: _timeProvider,
            appTraffic: context, processNetwork: Substitute.For<IProcessNetworkService>());
        await vm.InitializationTask;

        vm.ProcessRows.Select(row => row.ExecutablePath).Should().BeEquivalentTo([clientPath, otherHelperPath, unrelatedPath]);
        var group = vm.ProcessRows.Single(row => row.ExecutablePath == clientPath);
        group.DisplayName.Should().Be("Steam");
        group.CpuPercent.Should().Be(5);
        group.DownloadSpeedBps.Should().Be(4096);
        vm.ToggleGroupCommand.Execute(group);
        vm.ProcessRows.Where(row => row.IsAppChild).Select(row => row.ProcessId).Should().BeEquivalentTo([101, 214]);

        var helperRow = vm.ProcessRows.Single(row => row.IsAppChild && row.ProcessId == 101);
        vm.SelectedProcess = helperRow;
        vm.OpenAppConnectionsCommand.Execute(null);
        context.Connections!.ExecutablePath.Should().Be(clientPath);
        context.Connections.DisplayName.Should().Be("Steam");
        if (vm.CanOpenHistory)
        {
            vm.OpenAppHistoryCommand.Execute(null);
            context.History.Should().Be(context.Connections);
        }

        ConfigureCapture(helper);
        await vm.RefreshCommand.ExecuteAsync(null);
        var helperGroup = vm.ProcessRows.Single(row => row.IsAppGroup);
        helperGroup.ExecutablePath.Should().Be(helperPath);
        vm.SelectedProcess.Should().BeSameAs(helperRow);

        vm.SelectedProcess = helperGroup;
        ConfigureCapture(client, helper);
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedProcess.Should().BeSameAs(vm.ProcessRows.Single(row => row.IsAppGroup));
        vm.SelectedProcess!.ExecutablePath.Should().Be(clientPath);
    }

    [Test]
    public async Task AppActions_ScopeTrafficViewsByExecutableIdentity()
    {
        _currentRoute = Routes.Apps;
        ConfigureCapture(
            new() { ProcessId = 12, ProcessName = "browser", ExecutablePath = "/opt/browser" },
            new() { ProcessId = 13, ProcessName = "browser" });
        var context = new AppTrafficContext();
        var network = Substitute.For<IProcessNetworkService>();
        using var vm = new AppsViewModel(_dispatcher, _processUsageService, _navigationService,
            timeProvider: _timeProvider, appTraffic: context, processNetwork: network);
        await vm.InitializationTask;

        vm.SelectedProcess = vm.ProcessRows.Single(row => !row.IsAppGroup);
        vm.CanOpenConnections.Should().BeFalse();
        vm.CanOpenHistory.Should().BeFalse();

        vm.SelectedProcess = vm.ProcessRows.Single(row => row.IsAppGroup);
        vm.OpenAppConnectionsCommand.Execute(null);
        context.Connections!.ExecutablePath.Should().Be("/opt/browser");
        _navigationService.Received().NavigateTo(Routes.Connections);

        if (!OperatingSystem.IsLinux())
        {
            vm.OpenAppHistoryCommand.Execute(null);
            context.History.Should().Be(context.Connections);
            _navigationService.Received().NavigateTo(Routes.History);
        }
    }

    [Test]
    public async Task CaptureFailure_ClearsLoadingStateAndLeavesRefreshAvailable()
    {
        // Arrange
        _currentRoute = Routes.Apps;
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<ProcessUsageSnapshot>>(new InvalidOperationException("provider unavailable")));

        // Act
        var viewModel = CreateViewModel();
        await WaitUntilAsync(() => !viewModel.IsLoading);

        // Assert
        viewModel.CaptureError.Should().Be("Couldn’t refresh process usage. Try again.");
        viewModel.LastUpdatedLabel.Should().Be(viewModel.CaptureError);
        viewModel.RefreshCommand.CanExecute(null).Should().BeTrue();
    }

    [Test]
    public async Task Dispose_UnsubscribesFromNavigation_AndCannotRestartCapture()
    {
        // Arrange
        _currentRoute = Routes.Connections;
        ConfigureCapture(CreateSnapshot(processId: 101, processName: "code"));
        var viewModel = CreateViewModel();

        // Act
        viewModel.Dispose();
        NavigateTo(Routes.Apps);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await Task.Yield();

        // Assert
        viewModel.IsPageActive.Should().BeFalse();
        await _processUsageService.DidNotReceive().CaptureAsync(Arg.Any<CancellationToken>());
    }

    public ValueTask DisposeAsync()
    {
        foreach (var viewModel in _createdViewModels)
        {
            viewModel.Dispose();
        }

        _createdViewModels.Clear();
        return ValueTask.CompletedTask;
    }

    private AppsViewModel CreateViewModel(ProcessColumnPreferences? columnPreferences = null)
    {
        var viewModel = new AppsViewModel(
            _dispatcher,
            _processUsageService,
            _navigationService,
            logger: _logger,
            timeProvider: _timeProvider,
            columnPreferences: columnPreferences);
        _createdViewModels.Add(viewModel);
        return viewModel;
    }

    private void NavigateTo(string route)
    {
        _currentRoute = route;
        _navigationService.NavigationChanged += Raise.Event<Action<string>>(route);
    }

    private void ConfigureCapture(params ProcessUsageSnapshot[] snapshots)
    {
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ProcessUsageSnapshot>>(snapshots));
    }

    private TaskCompletionSource ConfigureCaptureWithSignal(params ProcessUsageSnapshot[] snapshots)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _processUsageService.CaptureAsync(Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                started.TrySetResult();
                return Task.FromResult<IReadOnlyList<ProcessUsageSnapshot>>(snapshots);
            });
        return started;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Yield();
        }

        condition().Should().BeTrue("the asynchronous process snapshot should have completed");
    }

    private static ProcessUsageSnapshot CreateSnapshot(
        int processId,
        string processName,
        string executablePath = "/opt/app/app",
        long privateBytes = 0,
        long? workingSetBytes = null,
        double cpuPercent = 0,
        bool hasCpuSample = false,
        long downloadSpeedBps = 0,
        long uploadSpeedBps = 0,
        long sessionBytesReceived = 0,
        long sessionBytesSent = 0,
        bool hasNetworkStats = false,
        long startMarker = 0)
    {
        return new ProcessUsageSnapshot
        {
            ProcessId = processId,
            StartMarker = startMarker,
            ProcessName = processName,
            ExecutablePath = executablePath,
            PrivateBytes = privateBytes,
            WorkingSetBytes = workingSetBytes ?? privateBytes,
            CpuPercent = cpuPercent,
            HasCpuSample = hasCpuSample,
            DownloadSpeedBps = downloadSpeedBps,
            UploadSpeedBps = uploadSpeedBps,
            SessionBytesReceived = sessionBytesReceived,
            SessionBytesSent = sessionBytesSent,
            HasNetworkStats = hasNetworkStats
        };
    }
}
