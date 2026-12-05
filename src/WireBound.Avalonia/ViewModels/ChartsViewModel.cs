using CommunityToolkit.Mvvm.ComponentModel;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using System.Collections.ObjectModel;
using WireBound.Avalonia.Helpers;
using WireBound.Core;
using WireBound.Core.Helpers;
using WireBound.Core.Models;
using WireBound.Core.Services;

namespace WireBound.Avalonia.ViewModels;

/// <summary>
/// ViewModel for the Charts page (full-screen chart view)
/// </summary>
public sealed partial class ChartsViewModel : ObservableObject, IDisposable
{
    private readonly IUiDispatcher _dispatcher;
    private readonly INetworkMonitorService _networkMonitor;
    private readonly ISpeedSnapshotRepository _speedSnapshotRepository;
    private readonly INavigationService _navigationService;
    private readonly ISystemMonitorService? _systemMonitorService;
    private readonly ISystemSnapshotRepository? _systemSnapshotRepository;
    private readonly ILogger<ChartsViewModel>? _logger;
    private readonly CancellationTokenSource _cts = new();
    private CancellationTokenSource? _timeRangeCts;
    private bool _disposed;
    private volatile bool _isViewActive;
    private readonly ChartDataManager _chartDataManager = new(maxBufferSize: 3600, maxDisplayPoints: 300);
    private readonly BatchObservableCollection<DateTimePoint> _downloadSpeedPoints = new();
    private readonly BatchObservableCollection<DateTimePoint> _uploadSpeedPoints = new();

    // CPU/Memory history for overlay
    private readonly BatchObservableCollection<DateTimePoint> _cpuHistoryPoints = new();
    private readonly BatchObservableCollection<DateTimePoint> _memoryHistoryPoints = new();

    // Latest-wins coalescing: only one UI post in-flight at a time per event type
    private NetworkStats? _pendingNetworkStats;
    private SystemStats? _pendingSystemStats;

    // Cached formatted values to avoid string allocation when value unchanged
    private long _lastDownloadBps = -1;
    private long _lastUploadBps = -1;
    private long _lastPeakDownloadBps = -1;
    private long _lastPeakUploadBps = -1;
    private long _lastAvgDownloadBps = -1;
    private long _lastAvgUploadBps = -1;

    // Overlay series (created once, added/removed from chart as needed)
    private readonly LineSeries<DateTimePoint> _cpuOverlaySeries;
    private readonly LineSeries<DateTimePoint> _memoryOverlaySeries;

    [ObservableProperty]
    private string _downloadSpeed = "0 B/s";

    [ObservableProperty]
    private string _uploadSpeed = "0 B/s";

    [ObservableProperty]
    private string _peakDownloadSpeed = "0 B/s";

    [ObservableProperty]
    private string _peakUploadSpeed = "0 B/s";

    [ObservableProperty]
    private string _averageDownloadSpeed = "0 B/s";

    [ObservableProperty]
    private string _averageUploadSpeed = "0 B/s";

    [ObservableProperty]
    private TimeRangeOption _selectedTimeRange;

    [ObservableProperty]
    private bool _isUpdatesPaused;

    [ObservableProperty]
    private string _pauseStatusText = "";

    // Layer toggle properties for multi-metric overlays
    [ObservableProperty]
    private bool _showCpuOverlay;

    [ObservableProperty]
    private bool _showMemoryOverlay;

    public ObservableCollection<TimeRangeOption> TimeRangeOptions { get; } =
    [
        new() { Label = "30s", Seconds = 30, Description = "Last 30 seconds" },
        new() { Label = "1m", Seconds = 60, Description = "Last 1 minute" },
        new() { Label = "5m", Seconds = 300, Description = "Last 5 minutes" },
        new() { Label = "15m", Seconds = 900, Description = "Last 15 minutes" },
        new() { Label = "1h", Seconds = 3600, Description = "Last 1 hour" }
    ];

    /// <summary>Completes when async initialization finishes. Exposed for testability.</summary>
    public Task InitializationTask { get; }

    public ObservableCollection<ISeries> SpeedSeries { get; } = [];

    public Axis[] XAxes { get; }

    public Axis[] YAxes { get; } = ChartSeriesFactory.CreateSpeedYAxes();

    /// <summary>
    /// Secondary Y-axis for percentage values (0-100%) when CPU/Memory overlays are shown.
    /// Positioned on the right side of the chart.
    /// </summary>
    public Axis[] SecondaryYAxes { get; } = ChartSeriesFactory.CreatePercentageYAxes();

    public ChartsViewModel(
        IUiDispatcher dispatcher,
        INetworkMonitorService networkMonitor,
        ISpeedSnapshotRepository speedSnapshotRepository,
        INavigationService navigationService,
        ISystemMonitorService? systemMonitorService = null,
        ISystemSnapshotRepository? systemSnapshotRepository = null,
        ILogger<ChartsViewModel>? logger = null)
    {
        _dispatcher = dispatcher;
        _networkMonitor = networkMonitor;
        _speedSnapshotRepository = speedSnapshotRepository;
        _navigationService = navigationService;
        _systemMonitorService = systemMonitorService;
        _systemSnapshotRepository = systemSnapshotRepository;
        _logger = logger;
        _isViewActive = !navigationService.IsWindowHidden && navigationService.CurrentView == Routes.Charts;
        networkMonitor.StatsUpdated += OnStatsUpdated;
        navigationService.NavigationChanged += OnNavigationChanged;
        navigationService.WindowVisibilityChanged += OnWindowVisibilityChanged;

        _selectedTimeRange = TimeRangeOptions[1];

        // Initialize axes and series using factory
        XAxes = ChartSeriesFactory.CreateTimeXAxes();

        // Add base network speed series
        var baseSeries = ChartSeriesFactory.CreateSpeedLineSeries(_downloadSpeedPoints, _uploadSpeedPoints);
        foreach (var series in baseSeries)
            SpeedSeries.Add(series);

        // Create overlay series (dashed lines for CPU/Memory)
        _cpuOverlaySeries = ChartSeriesFactory.CreateOverlayLineSeries(
            "CPU %", _cpuHistoryPoints, ChartColors.CpuColor, useDashedLine: true);
        _memoryOverlaySeries = ChartSeriesFactory.CreateOverlayLineSeries(
            "Memory %", _memoryHistoryPoints, ChartColors.MemoryColor, useDashedLine: true);

        // Subscribe to system stats if service is available
        if (_systemMonitorService != null)
        {
            _systemMonitorService.StatsUpdated += OnSystemStatsUpdated;
        }

        // Load historical data asynchronously
        InitializationTask = LoadHistoryAsync();
    }

    private async Task LoadHistoryAsync()
    {
        try
        {
            var token = _cts.Token;

            // Load up to 1 hour of history (max range)
            var since = DateTime.Now.AddHours(-1);
            var history = await _speedSnapshotRepository.GetSpeedHistoryAsync(since).ConfigureAwait(false);

            if (history.Count == 0 || token.IsCancellationRequested)
                return;

            // Load history into ChartDataManager (populates buffer and updates statistics)
            _chartDataManager.LoadHistory(history.Select(s => (s.Timestamp, s.DownloadSpeedBps, s.UploadSpeedBps)));

            // Run LTTB downsampling on background thread
            var rangeSeconds = SelectedTimeRange?.Seconds ?? 60;
            var (downloadPoints, uploadPoints) = await _chartDataManager.GetDisplayDataAsync(rangeSeconds);

            // Update UI on dispatcher thread — only lightweight collection swap
            await _dispatcher.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || rangeSeconds != (SelectedTimeRange?.Seconds ?? 60)) return;

                // Update statistics display from ChartDataManager
                PeakDownloadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.PeakDownloadBps);
                PeakUploadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.PeakUploadBps);
                AverageDownloadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.AverageDownloadBps);
                AverageUploadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.AverageUploadBps);

                var cutoff = DateTime.Now.AddSeconds(-rangeSeconds);
                ChartCollectionHelper.ApplyHistorySnapshot(_downloadSpeedPoints, downloadPoints, cutoff);
                ChartCollectionHelper.ApplyHistorySnapshot(_uploadSpeedPoints, uploadPoints, cutoff);

                // Update axis limits
                if (XAxes.Length > 0 && downloadPoints.Count > 0)
                {
                    XAxes[0].MinLimit = cutoff.Ticks;
                    XAxes[0].MaxLimit = DateTime.Now.Ticks;
                }
            });
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Failed to load history data for chart - chart will still work with live data");
        }
    }

    private void OnWindowVisibilityChanged() => OnNavigationChanged(_navigationService.CurrentView);

    private void OnNavigationChanged(string route)
    {
        var wasActive = _isViewActive;
        _isViewActive = !_navigationService.IsWindowHidden && route == Routes.Charts;

        if (_isViewActive && !wasActive)
        {
            // Refresh chart display from buffer when becoming visible
            _dispatcher.Post(RefreshChartFromBuffer);
        }
    }

    private async void RefreshChartFromBuffer()
    {
        try
        {
            var rangeSeconds = SelectedTimeRange?.Seconds ?? 60;
            var (downloadPoints, uploadPoints) = await _chartDataManager.GetDisplayDataAsync(rangeSeconds);

            if (_disposed || !_isViewActive || rangeSeconds != (SelectedTimeRange?.Seconds ?? 60)) return;

            var cutoff = DateTime.Now.AddSeconds(-rangeSeconds);
            ChartCollectionHelper.ApplyHistorySnapshot(_downloadSpeedPoints, downloadPoints, cutoff);
            ChartCollectionHelper.ApplyHistorySnapshot(_uploadSpeedPoints, uploadPoints, cutoff);

            // Update statistics
            PeakDownloadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.PeakDownloadBps);
            PeakUploadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.PeakUploadBps);
            AverageDownloadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.AverageDownloadBps);
            AverageUploadSpeed = ByteFormatter.FormatSpeed(_chartDataManager.AverageUploadBps);

            // Update axis limits
            if (XAxes.Length > 0 && downloadPoints.Count > 0)
            {
                XAxes[0].MinLimit = cutoff.Ticks;
                XAxes[0].MaxLimit = DateTime.Now.Ticks;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Failed to refresh chart from buffer");
        }
    }

    private void OnStatsUpdated(object? sender, Core.Models.NetworkStats stats)
    {
        if (_disposed) return;

        _chartDataManager.AddDataPoint(stats.Timestamp, stats.DownloadSpeedBps, stats.UploadSpeedBps);
        if (!_isViewActive || Interlocked.Exchange(ref _pendingNetworkStats, stats) is not null) return;

        _dispatcher.Post(() =>
        {
            var pending = Interlocked.Exchange(ref _pendingNetworkStats, null);
            if (!_disposed && pending != null) UpdateUI(pending);
        }, UiDispatcherPriority.Background);
    }

    private void UpdateUI(Core.Models.NetworkStats stats)
    {
        // Skip all UI updates when view is not active
        if (!_isViewActive) return;

        var now = stats.Timestamp;
        if (_lastDownloadBps != stats.DownloadSpeedBps)
        {
            _lastDownloadBps = stats.DownloadSpeedBps;
            DownloadSpeed = ByteFormatter.FormatSpeed(stats.DownloadSpeedBps);
        }
        if (_lastUploadBps != stats.UploadSpeedBps)
        {
            _lastUploadBps = stats.UploadSpeedBps;
            UploadSpeed = ByteFormatter.FormatSpeed(stats.UploadSpeedBps);
        }

        // Update statistics display (only when values change)
        var peakDown = _chartDataManager.PeakDownloadBps;
        var peakUp = _chartDataManager.PeakUploadBps;
        var avgDown = _chartDataManager.AverageDownloadBps;
        var avgUp = _chartDataManager.AverageUploadBps;

        if (_lastPeakDownloadBps != peakDown)
        {
            _lastPeakDownloadBps = peakDown;
            PeakDownloadSpeed = ByteFormatter.FormatSpeed(peakDown);
        }
        if (_lastPeakUploadBps != peakUp)
        {
            _lastPeakUploadBps = peakUp;
            PeakUploadSpeed = ByteFormatter.FormatSpeed(peakUp);
        }
        if (_lastAvgDownloadBps != avgDown)
        {
            _lastAvgDownloadBps = avgDown;
            AverageDownloadSpeed = ByteFormatter.FormatSpeed(avgDown);
        }
        if (_lastAvgUploadBps != avgUp)
        {
            _lastAvgUploadBps = avgUp;
            AverageUploadSpeed = ByteFormatter.FormatSpeed(avgUp);
        }

        if (!IsUpdatesPaused)
        {
            var rangeSeconds = SelectedTimeRange?.Seconds ?? 60;
            var cutoff = now.AddSeconds(-rangeSeconds);

            ChartCollectionHelper.AppendLivePoint(_downloadSpeedPoints, now, stats.DownloadSpeedBps);
            ChartCollectionHelper.AppendLivePoint(_uploadSpeedPoints, now, stats.UploadSpeedBps);

            // Remove old points from display collections
            ChartCollectionHelper.TrimBeforeCutoff(_downloadSpeedPoints, cutoff);
            ChartCollectionHelper.TrimBeforeCutoff(_uploadSpeedPoints, cutoff);

            if (XAxes.Length > 0)
            {
                XAxes[0].MinLimit = cutoff.Ticks;
                XAxes[0].MaxLimit = now.Ticks;
            }
        }
    }

    partial void OnSelectedTimeRangeChanged(TimeRangeOption value)
    {
        if (value == null) return;

        // Cancel any in-flight time range update to prevent stale data from overwriting
        _timeRangeCts?.Cancel();
        _timeRangeCts = new CancellationTokenSource();
        _ = UpdateTimeRangeSafelyAsync(value.Seconds, _timeRangeCts.Token);
    }

    private async Task UpdateTimeRangeSafelyAsync(int rangeSeconds, CancellationToken token)
    {
        try
        {
            await UpdateTimeRangeAsync(rangeSeconds, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Expected when rapidly switching time ranges.
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Failed to update chart time range");
        }
    }

    private async Task UpdateTimeRangeAsync(int rangeSeconds, CancellationToken token)
    {
        var (downloadPoints, uploadPoints) = await _chartDataManager.GetDisplayDataAsync(rangeSeconds);

        if (token.IsCancellationRequested) return;

        var cutoff = DateTime.Now.AddSeconds(-rangeSeconds);
        ChartCollectionHelper.ApplyHistorySnapshot(_downloadSpeedPoints, downloadPoints, cutoff);
        ChartCollectionHelper.ApplyHistorySnapshot(_uploadSpeedPoints, uploadPoints, cutoff);
    }

    /// <summary>
    /// Handles system stats updates for CPU/Memory overlays
    /// </summary>
    private void OnSystemStatsUpdated(object? sender, Core.Models.SystemStats stats)
    {
        if (_disposed || !_isViewActive || (!ShowCpuOverlay && !ShowMemoryOverlay)) return;

        if (Interlocked.Exchange(ref _pendingSystemStats, stats) is not null) return;

        _dispatcher.Post(() =>
        {
            var pending = Interlocked.Exchange(ref _pendingSystemStats, null);
            if (!_disposed && _isViewActive && pending != null) UpdateSystemOverlays(pending);
        }, UiDispatcherPriority.Background);
    }

    private void UpdateSystemOverlays(Core.Models.SystemStats stats)
    {
        var now = DateTime.Now;
        var rangeSeconds = SelectedTimeRange?.Seconds ?? 60;
        var cutoff = now.AddSeconds(-rangeSeconds);

        if (ShowCpuOverlay)
        {
            _cpuHistoryPoints.Add(new DateTimePoint(now, stats.Cpu.UsagePercent));
            ChartCollectionHelper.TrimBeforeCutoff(_cpuHistoryPoints, cutoff);
        }

        if (ShowMemoryOverlay)
        {
            _memoryHistoryPoints.Add(new DateTimePoint(now, stats.Memory.UsagePercent));
            ChartCollectionHelper.TrimBeforeCutoff(_memoryHistoryPoints, cutoff);
        }
    }

    /// <summary>
    /// Called when ShowCpuOverlay property changes - adds/removes CPU series from chart
    /// </summary>
    partial void OnShowCpuOverlayChanged(bool value)
    {
        if (value)
        {
            if (!SpeedSeries.Contains(_cpuOverlaySeries))
                SpeedSeries.Add(_cpuOverlaySeries);
            _ = LoadOverlayHistoryAsync(_cpuHistoryPoints, s => s.CpuPercent);
        }
        else
        {
            SpeedSeries.Remove(_cpuOverlaySeries);
            _cpuHistoryPoints.Clear();
        }
    }

    /// <summary>
    /// Called when ShowMemoryOverlay property changes - adds/removes Memory series from chart
    /// </summary>
    partial void OnShowMemoryOverlayChanged(bool value)
    {
        if (value)
        {
            if (!SpeedSeries.Contains(_memoryOverlaySeries))
                SpeedSeries.Add(_memoryOverlaySeries);
            _ = LoadOverlayHistoryAsync(_memoryHistoryPoints, s => s.MemoryPercent);
        }
        else
        {
            SpeedSeries.Remove(_memoryOverlaySeries);
            _memoryHistoryPoints.Clear();
        }
    }

    private async Task LoadOverlayHistoryAsync(
        BatchObservableCollection<DateTimePoint> points,
        Func<SystemSnapshot, double> valueSelector)
    {
        if (_systemSnapshotRepository == null) return;

        try
        {
            var rangeSeconds = SelectedTimeRange?.Seconds ?? 60;
            var since = DateTime.Now.AddSeconds(-rangeSeconds);
            var history = await _systemSnapshotRepository.GetSystemHistoryAsync(since).ConfigureAwait(false);

            if (history.Count == 0) return;

            var historyPoints = history
                .Select(s => new DateTimePoint(s.Timestamp, valueSelector(s)))
                .ToList();

            await _dispatcher.InvokeAsync(() =>
            {
                points.ReplaceAll(historyPoints);
            });
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Failed to load overlay history");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cts.Cancel();
        _cts.Dispose();
        _timeRangeCts?.Cancel();
        _timeRangeCts?.Dispose();

        _networkMonitor.StatsUpdated -= OnStatsUpdated;
        _navigationService.NavigationChanged -= OnNavigationChanged;
        _navigationService.WindowVisibilityChanged -= OnWindowVisibilityChanged;
        if (_systemMonitorService != null)
        {
            _systemMonitorService.StatsUpdated -= OnSystemStatsUpdated;
        }
    }
}
