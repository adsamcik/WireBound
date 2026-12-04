using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WireBound.Avalonia.Helpers;
using WireBound.Core;
using WireBound.Core.Helpers;
using WireBound.Core.Models;
using WireBound.Core.Services;
using WireBound.Avalonia.Services;
using WireBound.Platform.Abstract.Services;
using WireBound.Platform.Abstract.Models;

namespace WireBound.Avalonia.ViewModels;

/// <summary>
/// Task Manager-style monitor for currently running processes. Sampling is
/// active while either the unified dashboard or the full Processes page is
/// visible, and stops for every other route.
/// </summary>
public sealed partial class AppsViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private readonly IUiDispatcher _dispatcher;
    private readonly IProcessUsageService _processUsageService;
    private readonly INavigationService _navigationService;
    private readonly ILogger<AppsViewModel>? _logger;
    private readonly ISystemMonitorService? _systemMonitor;
    private readonly INetworkMonitorService? _networkMonitor;
    private readonly ProcessContextService? _processContext;
    private readonly IWorkloadHostProvider? _workloadHosts;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<int, ProcessUsageDisplayItem> _itemsByProcessId = [];
    private List<ProcessUsageDisplayItem>? _pausedOrder;
    private DisplaySnapshot? _pendingSnapshot;
    private bool _captureFailedWhilePaused;

    private ITimer? _refreshTimer;
    private CancellationTokenSource? _activationCts;
    private int _activationVersion;
    private int _refreshInProgress;
    private int _refreshQueued;
    private bool _disposed;

    /// <summary>
    /// Completes after the first visible-page capture. It is already complete
    /// for an instance constructed while another route is active.
    /// </summary>
    public Task InitializationTask { get; }

    [ObservableProperty]
    private BatchObservableCollection<ProcessUsageDisplayItem> _processItems = new();

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _showSystemProcesses = true;

    [ObservableProperty]
    private bool _includeLikelyMatches;


    public bool HasContext => _processContext?.Current is not null;
    public string ContextTitle => _processContext?.Current?.Title ?? string.Empty;
    public bool HasLikelyContextMatches => _processContext?.Current?.LikelyInstances.Count > 0;
    public string ContextDetail => _processContext?.Current is { } context
        ? context.ConfirmedInstances is { Count: > 0 } ? "Processes from the selected memory group"
            : $"Likely host · {context.Evidence} · Guest RAM has no process link"
        : string.Empty;
    public string EmptyLabel
    {
        get
        {
            if (_processContext?.Current is not { } context) return "No processes to show";
            if (IsLoading || LastUpdated is null) return "Checking process links";
            var running = _itemsByProcessId.Values.Any(item =>
                context.LikelyInstances.Contains(new ProcessInstanceId(item.ProcessId, item.StartMarker))
                || context.ConfirmedInstances?.Contains(new ProcessInstanceId(item.ProcessId, item.StartMarker)) == true);
            if (!running) return "Stopped";
            return IncludeLikelyMatches || context.ConfirmedInstances is { Count: > 0 } ? "No matching processes" : "No confirmed process link";
        }
    }

    [ObservableProperty]
    private ProcessUsageSortColumn _sortColumn = ProcessUsageSortColumn.Cpu;

    [ObservableProperty]
    private bool _sortDescending = true;

    [ObservableProperty]
    private bool _isPageActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseResumeLabel), nameof(LastUpdatedLabel), nameof(CanRefresh))]
    private bool _isUpdatesPaused;

    public string PauseResumeLabel => IsUpdatesPaused ? "Resume" : "Pause";
    public bool CanRefresh => !IsLoading && !IsUpdatesPaused;

    [ObservableProperty]
    private int _processCount;

    [ObservableProperty]
    private int _visibleProcessCount;

    [ObservableProperty]
    private ProcessUsageDisplayItem? _selectedProcess;

    public bool HasVisibleProcesses => VisibleProcessCount > 0;

    public bool HasSelectedProcess => SelectedProcess is not null;

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    public bool HasActiveProcessFilter => HasSearchText || !ShowSystemProcesses;

    public bool IsAllProcessesScope => ShowSystemProcesses;

    public bool IsUserProcessesScope => !ShowSystemProcesses;

    [ObservableProperty]
    private string _totalCpu = "—";

    [ObservableProperty]
    private string _totalMemory = "—";

    [ObservableProperty]
    private string _totalDownloadSpeed = "—";

    [ObservableProperty]
    private string _totalUploadSpeed = "—";

    [ObservableProperty]
    private bool _hasNetworkData;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleUpdatesPausedCommand))]
    private DateTime? _lastUpdated;

    [ObservableProperty]
    private string? _captureError;

    public string LastUpdatedLabel => IsUpdatesPaused && LastUpdated is { } pausedAt
        ? $"Paused at {pausedAt:HH:mm:ss}"
        : !string.IsNullOrWhiteSpace(CaptureError)
        ? CaptureError
        : LastUpdated is { } timestamp
        ? $"Updated {timestamp:HH:mm:ss}"
        : "Waiting for first sample…";

    public string NameSortGlyph => GetSortGlyph(ProcessUsageSortColumn.Name);
    public string CpuSortGlyph => GetSortGlyph(ProcessUsageSortColumn.Cpu);
    public string MemorySortGlyph => GetSortGlyph(ProcessUsageSortColumn.Memory);
    public string DownloadSortGlyph => GetSortGlyph(ProcessUsageSortColumn.Download);
    public string UploadSortGlyph => GetSortGlyph(ProcessUsageSortColumn.Upload);

    public bool IsNameSort => SortColumn == ProcessUsageSortColumn.Name;
    public bool IsCpuSort => SortColumn == ProcessUsageSortColumn.Cpu;
    public bool IsMemorySort => SortColumn == ProcessUsageSortColumn.Memory;
    public bool IsDownloadSort => SortColumn == ProcessUsageSortColumn.Download;
    public bool IsUploadSort => SortColumn == ProcessUsageSortColumn.Upload;

    public AppsViewModel(
        IUiDispatcher dispatcher,
        IProcessUsageService processUsageService,
        INavigationService navigationService,
        ILogger<AppsViewModel>? logger = null,
        TimeProvider? timeProvider = null,
        ISystemMonitorService? systemMonitor = null,
        INetworkMonitorService? networkMonitor = null,
        ProcessContextService? processContext = null,
        IWorkloadHostProvider? workloadHosts = null)
    {
        _dispatcher = dispatcher;
        _processUsageService = processUsageService;
        _navigationService = navigationService;
        _logger = logger;
        _systemMonitor = systemMonitor;
        _networkMonitor = networkMonitor;
        _processContext = processContext;
        _workloadHosts = workloadHosts;
        _timeProvider = timeProvider ?? TimeProvider.System;
        if (_processContext is not null) _processContext.Changed += OnProcessContextChanged;

        IsPageActive = IsProcessSurface(_navigationService.CurrentView);
        _refreshTimer = _timeProvider.CreateTimer(
            static state => ((AppsViewModel)state!).OnRefreshTimerTick(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);

        _navigationService.NavigationChanged += OnNavigationChanged;
        InitializationTask = IsPageActive ? ActivateAsync() : Task.CompletedTask;
    }

    private void OnNavigationChanged(string route)
    {
        if (route != Routes.Apps && IsUpdatesPaused)
        {
            ReleaseSnapshot(showLatest: route == Routes.Overview);
        }

        ToggleUpdatesPausedCommand.NotifyCanExecuteChanged();
        var shouldBeActive = IsProcessSurface(route);
        if (shouldBeActive == IsPageActive)
        {
            return;
        }

        IsPageActive = shouldBeActive;
        if (shouldBeActive)
        {
            _ = ActivateAsync();
        }
        else
        {
            Deactivate();
        }
    }

    private Task ActivateAsync()
    {
        if (_disposed || !IsPageActive)
        {
            return Task.CompletedTask;
        }

        CancelActivation();
        _activationCts = new CancellationTokenSource();
        Interlocked.Increment(ref _activationVersion);
        _processUsageService.Reset();
        CaptureError = null;
        IsLoading = ProcessItems.Count == 0;
        _refreshTimer?.Change(RefreshInterval, RefreshInterval);

        // Capture immediately on entry; the periodic timer maintains the view
        // after that. This is still pull-based and no sampling happens before
        // the route is active.
        return RequestRefreshAsync();
    }

    /// <summary>
    /// Applies a deterministic resource sort for dashboard contributor lists
    /// without emulating repeated header clicks.
    /// </summary>
    public void SetSort(ProcessUsageSortColumn column, bool descending)
    {
        if (_disposed)
        {
            return;
        }

        SortColumn = column;
        SortDescending = descending;
        NotifySortGlyphsChanged();
        RebuildVisibleItems();
    }

    private static bool IsProcessSurface(string route) =>
        route is Routes.Overview or Routes.Apps;

    private void Deactivate()
    {
        _refreshTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Interlocked.Increment(ref _activationVersion);
        Interlocked.Exchange(ref _refreshQueued, 0);
        CancelActivation();
        _processUsageService.Reset();
        IsLoading = false;
    }

    private void CancelActivation()
    {
        var previous = Interlocked.Exchange(ref _activationCts, null);
        if (previous is null)
        {
            return;
        }

        previous.Cancel();
        previous.Dispose();
    }

    private void OnRefreshTimerTick() => _ = RequestRefreshAsync();

    [RelayCommand]
    private Task RefreshAsync() => RequestRefreshAsync();

    private bool CanToggleUpdatesPaused() => _navigationService.CurrentView == Routes.Apps && LastUpdated is not null;

    [RelayCommand(CanExecute = nameof(CanToggleUpdatesPaused))]
    private void ToggleUpdatesPaused()
    {
        if (IsUpdatesPaused)
        {
            ReleaseSnapshot(showLatest: true);
            _ = RequestRefreshAsync();
            return;
        }

        _pausedOrder = SortItems(_itemsByProcessId.Values).ToList();
        // The inspector can shift the live order. Keep the order actually shown,
        // while allowing filters to reveal other rows from the same snapshot.
        var visibleItems = ProcessItems.ToHashSet();
        var visibleIndex = 0;
        for (var index = 0; index < _pausedOrder.Count; index++)
        {
            if (visibleItems.Contains(_pausedOrder[index]))
            {
                _pausedOrder[index] = ProcessItems[visibleIndex++];
            }
        }

        IsUpdatesPaused = true;
    }

    private void ReleaseSnapshot(bool showLatest)
    {
        var pending = _pendingSnapshot;
        var captureFailed = _captureFailedWhilePaused;
        _pausedOrder = null;
        _pendingSnapshot = null;
        _captureFailedWhilePaused = false;
        IsUpdatesPaused = false;

        if (showLatest && pending is not null)
        {
            ApplySnapshot(pending);
        }

        if (showLatest && captureFailed)
        {
            ShowCaptureError();
        }
    }

    private Task RequestRefreshAsync()
    {
        if (_disposed || !IsPageActive)
        {
            return Task.CompletedTask;
        }

        if (Interlocked.CompareExchange(ref _refreshInProgress, 1, 0) != 0)
        {
            // Never overlap process walks. One follow-up capture is enough to
            // coalesce any timer ticks that arrived while the provider was busy.
            Interlocked.Exchange(ref _refreshQueued, 1);
            return Task.CompletedTask;
        }

        return RefreshCoreAsync();
    }

    private async Task RefreshCoreAsync()
    {
        CancellationTokenSource? cts = null;
        var version = 0;

        try
        {
            cts = _activationCts;
            if (cts is null || _disposed || !IsPageActive)
            {
                return;
            }

            version = Volatile.Read(ref _activationVersion);
            var snapshots = await _processUsageService.CaptureAsync(cts.Token).ConfigureAwait(false);

            if (cts.IsCancellationRequested || _disposed || !IsPageActive || version != Volatile.Read(ref _activationVersion))
            {
                return;
            }

            await _dispatcher.InvokeAsync(() =>
            {
                // The capture may have finished just as navigation changed.
                // Recheck inside the UI callback so stale work cannot repaint
                // an invisible page or retain exited-process rows.
                if (cts.IsCancellationRequested || _disposed || !IsPageActive || version != Volatile.Read(ref _activationVersion))
                {
                    return;
                }

                var snapshot = CreateDisplaySnapshot(snapshots);
                if (IsUpdatesPaused)
                {
                    _pendingSnapshot = snapshot;
                    _captureFailedWhilePaused = false;
                }
                else
                {
                    ApplySnapshot(snapshot);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Expected when navigating away or disposing the singleton VM.
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Failed to capture live process usage");

            if (cts is not null)
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    // A failure that belongs to an old activation must not
                    // overwrite the status of a newly-visible page.
                    if (cts.IsCancellationRequested || _disposed || !IsPageActive || version != Volatile.Read(ref _activationVersion))
                    {
                        return;
                    }

                    if (IsUpdatesPaused)
                    {
                        _captureFailedWhilePaused = true;
                    }
                    else
                    {
                        ShowCaptureError();
                    }
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshInProgress, 0);

            if (Interlocked.Exchange(ref _refreshQueued, 0) != 0 && !_disposed && IsPageActive)
            {
                _ = RequestRefreshAsync();
            }
        }
    }

    private void ShowCaptureError()
    {
        IsLoading = false;
        CaptureError = "Couldn’t refresh process usage. Try again.";
    }

    private DisplaySnapshot CreateDisplaySnapshot(IReadOnlyList<ProcessUsageSnapshot> processes)
    {
        var machine = _systemMonitor?.GetCurrentStats();
        var network = _networkMonitor?.GetCurrentStats();
        return new DisplaySnapshot(
            processes,
            _timeProvider.GetLocalNow().DateTime,
            machine?.Memory.TotalBytes > 0 ? $"{machine.Cpu.UsagePercent:F1}%" : "—",
            machine?.Memory.TotalBytes > 0 ? ByteFormatter.FormatBytes(machine.Memory.UsedBytes) : "—",
            network is null ? "—" : ByteFormatter.FormatSpeed(network.DownloadSpeedBps),
            network is null ? "—" : ByteFormatter.FormatSpeed(network.UploadSpeedBps));
    }

    private sealed record DisplaySnapshot(
        IReadOnlyList<ProcessUsageSnapshot> Processes,
        DateTime CapturedAt,
        string TotalCpu,
        string TotalMemory,
        string TotalDownloadSpeed,
        string TotalUploadSpeed);

    private void ApplySnapshot(DisplaySnapshot displaySnapshot)
    {
        var snapshots = displaySnapshot.Processes;
        var activeProcessIds = new HashSet<int>();
        foreach (var snapshot in snapshots)
        {
            activeProcessIds.Add(snapshot.ProcessId);
            if (!_itemsByProcessId.TryGetValue(snapshot.ProcessId, out var item)
                || (item.StartMarker != 0 && snapshot.StartMarker != 0 && item.StartMarker != snapshot.StartMarker))
            {
                item = new ProcessUsageDisplayItem(snapshot);
                _itemsByProcessId[snapshot.ProcessId] = item;
            }
            else
            {
                item.Update(snapshot);
            }
            item.LikelyWorkload = _workloadHosts?.IdentifyHost(snapshot.ProcessName, snapshot.ExecutablePath)?.Label ?? string.Empty;
        }

        foreach (var processId in _itemsByProcessId.Keys.Where(id => !activeProcessIds.Contains(id)).ToArray())
        {
            _itemsByProcessId.Remove(processId);
        }
        if (SelectedProcess is { } selected &&
            (!_itemsByProcessId.TryGetValue(selected.ProcessId, out var current) || !ReferenceEquals(current, selected)))
        {
            SelectedProcess = null;
        }


        ProcessCount = snapshots.Count;
        HasNetworkData = snapshots.Any(snapshot => snapshot.HasNetworkStats);
        TotalCpu = displaySnapshot.TotalCpu;
        TotalMemory = displaySnapshot.TotalMemory;
        TotalDownloadSpeed = displaySnapshot.TotalDownloadSpeed;
        TotalUploadSpeed = displaySnapshot.TotalUploadSpeed;
        LastUpdated = displaySnapshot.CapturedAt;
        CaptureError = null;
        IsLoading = false;

        RebuildVisibleItems(preserveSelectedPosition: true);
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchText));
        OnPropertyChanged(nameof(HasActiveProcessFilter));
        RebuildVisibleItems();
    }

    partial void OnIncludeLikelyMatchesChanged(bool value) => RebuildVisibleItems();

    private void OnProcessContextChanged()
    {
        OnPropertyChanged(nameof(HasContext));
        OnPropertyChanged(nameof(ContextTitle));
        OnPropertyChanged(nameof(HasLikelyContextMatches));
        OnPropertyChanged(nameof(ContextDetail));
        OnPropertyChanged(nameof(EmptyLabel));
        IncludeLikelyMatches = false;
        RebuildVisibleItems();
    }

    [RelayCommand]
    private void BackToMemory() => _navigationService.NavigateTo(Routes.Memory);

    [RelayCommand]
    private void ClearContext() => _processContext?.Clear();
    partial void OnShowSystemProcessesChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAllProcessesScope));
        OnPropertyChanged(nameof(IsUserProcessesScope));
        OnPropertyChanged(nameof(HasActiveProcessFilter));
        RebuildVisibleItems();
    }
    partial void OnLastUpdatedChanged(DateTime? value) => OnPropertyChanged(nameof(LastUpdatedLabel));
    partial void OnCaptureErrorChanged(string? value) => OnPropertyChanged(nameof(LastUpdatedLabel));
    partial void OnVisibleProcessCountChanged(int value) => OnPropertyChanged(nameof(HasVisibleProcesses));
    partial void OnSelectedProcessChanged(ProcessUsageDisplayItem? value) => OnPropertyChanged(nameof(HasSelectedProcess));

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private void ShowAllProcesses() => ShowSystemProcesses = true;

    [RelayCommand]
    private void ShowUserProcesses() => ShowSystemProcesses = false;

    [RelayCommand]
    private void CloseProcessDetails() => SelectedProcess = null;

    [RelayCommand]
    private void ToggleSort(ProcessUsageSortColumn column)
    {
        if (SortColumn == column)
        {
            SortDescending = !SortDescending;
        }
        else
        {
            SortColumn = column;
            SortDescending = column != ProcessUsageSortColumn.Name;
        }

        NotifySortGlyphsChanged();
        RebuildVisibleItems();
    }

    private void RebuildVisibleItems(bool preserveSelectedPosition = false)
    {
        if (_disposed)
        {
            return;
        }

        IEnumerable<ProcessUsageDisplayItem> visible = _pausedOrder is { } pausedOrder
            ? pausedOrder
            : _itemsByProcessId.Values;
        if (_processContext?.Current is { } context)
        {
            visible = visible.Where(item =>
                context.ConfirmedInstances?.Contains(new ProcessInstanceId(item.ProcessId, item.StartMarker)) == true
                || (IncludeLikelyMatches && context.LikelyInstances.Contains(new ProcessInstanceId(item.ProcessId, item.StartMarker))));
        }
        if (!ShowSystemProcesses)
        {
            visible = visible.Where(item => !item.IsSystemProcess);
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            visible = visible.Where(item => item.Matches(term));
        }

        var sorted = (_pausedOrder is null ? SortItems(visible) : visible).ToList();

        // Live values may change sort order every two seconds. Keep the process
        // currently being inspected at its visual position until the user closes
        // the inspector or explicitly changes sorting/filtering. This prevents
        // focus from chasing a moving row while its values continue to update.
        if (preserveSelectedPosition && SelectedProcess is { } selected)
        {
            var previousIndex = ProcessItems.IndexOf(selected);
            var sortedIndex = sorted.IndexOf(selected);
            if (previousIndex >= 0 && sortedIndex >= 0 && previousIndex != sortedIndex)
            {
                sorted.RemoveAt(sortedIndex);
                sorted.Insert(Math.Min(previousIndex, sorted.Count), selected);
            }
        }

        ReconcileVisibleItems(sorted);

        VisibleProcessCount = sorted.Count;
        OnPropertyChanged(nameof(EmptyLabel));
    }

    private void ReconcileVisibleItems(IReadOnlyList<ProcessUsageDisplayItem> sorted)
    {
        var desiredItems = new HashSet<ProcessUsageDisplayItem>(sorted);
        for (var index = ProcessItems.Count - 1; index >= 0; index--)
        {
            if (!desiredItems.Contains(ProcessItems[index]))
            {
                ProcessItems.RemoveAt(index);
            }
        }

        for (var targetIndex = 0; targetIndex < sorted.Count; targetIndex++)
        {
            var desiredItem = sorted[targetIndex];
            if (targetIndex < ProcessItems.Count && ReferenceEquals(ProcessItems[targetIndex], desiredItem))
            {
                continue;
            }

            var currentIndex = ProcessItems.IndexOf(desiredItem);
            if (currentIndex >= 0)
            {
                ProcessItems.Move(currentIndex, targetIndex);
            }
            else
            {
                ProcessItems.Insert(targetIndex, desiredItem);
            }
        }
    }

    private IEnumerable<ProcessUsageDisplayItem> SortItems(IEnumerable<ProcessUsageDisplayItem> items)
    {
        return SortColumn switch
        {
            ProcessUsageSortColumn.Name => SortDescending
                ? items.OrderByDescending(item => item.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ProcessId)
                : items.OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ProcessId),
            ProcessUsageSortColumn.Memory => SortDescending
                ? items.OrderByDescending(item => item.WorkingSetBytes).ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                : items.OrderBy(item => item.WorkingSetBytes).ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase),
            ProcessUsageSortColumn.Download => SortDescending
                ? items.OrderByDescending(item => item.DownloadSpeedBps).ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                : items.OrderBy(item => item.DownloadSpeedBps).ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase),
            ProcessUsageSortColumn.Upload => SortDescending
                ? items.OrderByDescending(item => item.UploadSpeedBps).ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                : items.OrderBy(item => item.UploadSpeedBps).ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => SortCpu(items)
        };
    }

    private IEnumerable<ProcessUsageDisplayItem> SortCpu(IEnumerable<ProcessUsageDisplayItem> items)
    {
        // Baseline-only rows do not yet have a meaningful CPU value. Keep them
        // below rows with real samples regardless of sort direction.
        return SortDescending
            ? items.OrderByDescending(item => item.HasCpuSample)
                .ThenByDescending(item => item.CpuPercent)
                .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            : items.OrderByDescending(item => item.HasCpuSample)
                .ThenBy(item => item.CpuPercent)
                .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase);
    }

    private string GetSortGlyph(ProcessUsageSortColumn column)
    {
        return SortColumn == column ? (SortDescending ? "▼" : "▲") : string.Empty;
    }

    private void NotifySortGlyphsChanged()
    {
        if (_pausedOrder is not null)
        {
            _pausedOrder = SortItems(_pausedOrder).ToList();
        }

        OnPropertyChanged(nameof(NameSortGlyph));
        OnPropertyChanged(nameof(CpuSortGlyph));
        OnPropertyChanged(nameof(MemorySortGlyph));
        OnPropertyChanged(nameof(DownloadSortGlyph));
        OnPropertyChanged(nameof(UploadSortGlyph));
        OnPropertyChanged(nameof(IsNameSort));
        OnPropertyChanged(nameof(IsCpuSort));
        OnPropertyChanged(nameof(IsMemorySort));
        OnPropertyChanged(nameof(IsDownloadSort));
        OnPropertyChanged(nameof(IsUploadSort));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _navigationService.NavigationChanged -= OnNavigationChanged;
        if (_processContext is not null) _processContext.Changed -= OnProcessContextChanged;
        IsPageActive = false;
        Deactivate();
        _refreshTimer?.Dispose();
        _refreshTimer = null;
    }
}

/// <summary>
/// A lightweight row model reused across snapshots so virtualized item
/// containers retain their bindings and only changed cells notify.
/// </summary>
public sealed partial class ProcessUsageDisplayItem : ObservableObject
{
    public int ProcessId { get; }
    public long StartMarker { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsSystemProcess))]
    [NotifyPropertyChangedFor(nameof(ProcessTypeLabel))]
    [NotifyPropertyChangedFor(nameof(HasServiceDetails))]
    [NotifyPropertyChangedFor(nameof(ServiceDetails))]
    private ServiceHostInfo? _serviceHost;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsSystemProcess))]
    [NotifyPropertyChangedFor(nameof(ProcessTypeLabel))]
    private WindowsProgramInfo? _windowsProgram;

    public bool HasServiceDetails => ServiceHost is not null;
    public string ServiceDetails => ServiceHost is { } host ? ServiceHostPresentation.Details(host) : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsSystemProcess))]
    [NotifyPropertyChangedFor(nameof(ProcessTypeLabel))]
    private string _processName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsSystemProcess))]
    [NotifyPropertyChangedFor(nameof(ProcessTypeLabel))]
    [NotifyPropertyChangedFor(nameof(ExecutablePathDisplay))]
    private string _executablePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CpuDisplay))]
    private double _cpuPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CpuDisplay))]
    private bool _hasCpuSample;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MemoryDisplay))]
    [NotifyPropertyChangedFor(nameof(PrivateDisplay))]
    [NotifyPropertyChangedFor(nameof(PrivateMemoryDisplay))]
    private long _privateBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLikelyWorkload))]
    [NotifyPropertyChangedFor(nameof(LikelyWorkloadLabel))]
    private string _likelyWorkload = string.Empty;

    public bool HasLikelyWorkload => !string.IsNullOrEmpty(LikelyWorkload);
    public string LikelyWorkloadLabel => HasLikelyWorkload ? $"Likely host: {LikelyWorkload}" : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MemoryDisplay))]
    private long _workingSetBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadDisplay))]
    private long _downloadSpeedBps;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UploadDisplay))]
    private long _uploadSpeedBps;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionTotalDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionDownloadDisplay))]
    private long _sessionBytesReceived;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionTotalDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionUploadDisplay))]
    private long _sessionBytesSent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadDisplay))]
    [NotifyPropertyChangedFor(nameof(UploadDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionTotalDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionDownloadDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionUploadDisplay))]
    [NotifyPropertyChangedFor(nameof(NetworkTelemetryLabel))]
    private bool _hasNetworkStats;

    public ProcessUsageDisplayItem(ProcessUsageSnapshot snapshot)
    {
        ProcessId = snapshot.ProcessId;
        StartMarker = snapshot.StartMarker;
        Update(snapshot);
    }

    public string DisplayName
    {
        get
        {
            if (ServiceHost is { } host) return ServiceHostPresentation.Name(host);
            if (WindowsProgram is { } program) return program.DisplayName;
            if (!string.IsNullOrWhiteSpace(ExecutablePath))
            {
                var fileName = Path.GetFileNameWithoutExtension(ExecutablePath);
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    return fileName;
                }
            }

            return string.IsNullOrWhiteSpace(ProcessName) ? "Unknown process" : ProcessName;
        }
    }

    public string ProcessIdLabel => $"PID {ProcessId}";
    public string CpuDisplay => HasCpuSample ? $"{CpuPercent:F1}%" : "—";
    public string MemoryDisplay => ByteFormatter.FormatBytes(Math.Max(0, WorkingSetBytes));
    public string PrivateDisplay => ByteFormatter.FormatBytes(Math.Max(0, PrivateBytes));
    public string PrivateMemoryDisplay => ByteFormatter.FormatBytes(Math.Max(0, PrivateBytes));
    public string DownloadDisplay => HasNetworkStats ? ByteFormatter.FormatSpeed(DownloadSpeedBps) : "—";
    public string UploadDisplay => HasNetworkStats ? ByteFormatter.FormatSpeed(UploadSpeedBps) : "—";
    public string SessionDownloadDisplay => HasNetworkStats ? ByteFormatter.FormatBytes(Math.Max(0, SessionBytesReceived)) : "—";
    public string SessionUploadDisplay => HasNetworkStats ? ByteFormatter.FormatBytes(Math.Max(0, SessionBytesSent)) : "—";
    public string SessionTotalDisplay => HasNetworkStats
        ? ByteFormatter.FormatBytes(Math.Max(0, SessionBytesReceived) + Math.Max(0, SessionBytesSent))
        : "—";
    public bool IsSystemProcess => ServiceHost is not null || (WindowsProgram?.IsSystemProcess ?? (string.IsNullOrWhiteSpace(ExecutablePath)
                                   || string.Equals(ProcessName, "System", StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(ProcessName, "Idle", StringComparison.OrdinalIgnoreCase)));
    public string ProcessTypeLabel => ServiceHost is { } host ? host.IsSharedHost ? "Service host" : "Windows service"
        : WindowsProgram is { } program ? program.IsSystemProcess switch { true => "Windows component", false => "Windows app", _ => "Windows program" }
        : IsSystemProcess ? "System process" : "User process";
    public string ExecutablePathDisplay => string.IsNullOrWhiteSpace(ExecutablePath)
        ? "Executable path unavailable"
        : ExecutablePath;
    public string NetworkTelemetryLabel => HasNetworkStats
        ? "Per-process attribution"
        : "Network attribution unavailable";

    public void Update(ProcessUsageSnapshot snapshot)
    {
        ProcessName = snapshot.ProcessName;
        ExecutablePath = snapshot.ExecutablePath;
        ServiceHost = snapshot.ServiceHost;
        WindowsProgram = snapshot.WindowsProgram;
        CpuPercent = snapshot.CpuPercent;
        HasCpuSample = snapshot.HasCpuSample;
        PrivateBytes = snapshot.PrivateBytes;
        WorkingSetBytes = snapshot.WorkingSetBytes;
        DownloadSpeedBps = snapshot.DownloadSpeedBps;
        UploadSpeedBps = snapshot.UploadSpeedBps;
        SessionBytesReceived = snapshot.SessionBytesReceived;
        SessionBytesSent = snapshot.SessionBytesSent;
        HasNetworkStats = snapshot.HasNetworkStats;
    }

    public bool Matches(string term)
    {
        return DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase)
               || ProcessName.Contains(term, StringComparison.OrdinalIgnoreCase)
               || WindowsProgram?.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) == true
               || ExecutablePath.Contains(term, StringComparison.OrdinalIgnoreCase)
               || ServiceHost is { } host && ServiceHostPresentation.SearchTerms(host).Contains(term, StringComparison.OrdinalIgnoreCase)
               || ProcessId.ToString().Contains(term, StringComparison.Ordinal);
    }
}

public enum ProcessUsageSortColumn
{
    Name,
    Cpu,
    Memory,
    Download,
    Upload
}
