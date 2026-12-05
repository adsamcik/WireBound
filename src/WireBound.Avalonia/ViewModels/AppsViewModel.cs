using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WireBound.Avalonia.Helpers;
using WireBound.Core;
using WireBound.Core.Helpers;
using WireBound.Core.Models;
using WireBound.Core.Services;
using WireBound.Avalonia.Services;
using WireBound.Platform.Abstract.Helpers;
using WireBound.Platform.Abstract.Services;
using WireBound.Platform.Abstract.Models;

namespace WireBound.Avalonia.ViewModels;

/// <summary>
/// Task Manager-style monitor for currently running processes. Sampling is
/// active while either the unified dashboard or the full Processes page is
/// visible, and stops for every other route.
/// </summary>
public sealed partial class AppsViewModel : ObservableObject, IDisposable, IAsyncDisposable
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
    private readonly AppTrafficContext? _appTraffic;
    private readonly IProcessNetworkService? _processNetwork;
    private readonly Dictionary<int, ProcessUsageDisplayItem> _itemsByProcessId = [];
    private readonly Dictionary<string, ProcessUsageDisplayItem> _appGroups = new(AppTrafficFilter.PathComparer);
    private readonly HashSet<string> _searchCollapsedGroups = new(AppTrafficFilter.PathComparer);

    private List<ProcessUsageDisplayItem>? _pausedOrder;
    private ProcessUsageDisplayItem[]? _pausedProcessRows;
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

    public BatchObservableCollection<ProcessUsageDisplayItem> ProcessRows { get; } = new();

    public bool CanOpenConnections => _appTraffic is not null && SelectedProcess?.AppPath is not null
        && ConnectionIdentityAvailable;

    private bool ConnectionIdentityAvailable => !OperatingSystem.IsLinux() || _processNetwork is { HasRequiredPrivileges: false };

    public bool CanOpenHistory => _appTraffic is not null && SelectedProcess?.AppPath is not null
        && !OperatingSystem.IsLinux();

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

    public AppsViewModel(
        IUiDispatcher dispatcher,
        IProcessUsageService processUsageService,
        INavigationService navigationService,
        ILogger<AppsViewModel>? logger = null,
        TimeProvider? timeProvider = null,
        ISystemMonitorService? systemMonitor = null,
        INetworkMonitorService? networkMonitor = null,
        ProcessContextService? processContext = null,
        IWorkloadHostProvider? workloadHosts = null,
        ProcessColumnPreferences? columnPreferences = null,
        AppTrafficContext? appTraffic = null,
        IProcessNetworkService? processNetwork = null)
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
        _appTraffic = appTraffic;
        _processNetwork = processNetwork;
        if (_processContext is not null) _processContext.Changed += OnProcessContextChanged;
        InitializeColumns(columnPreferences);

        IsPageActive = !_navigationService.IsWindowHidden && IsProcessSurface(_navigationService.CurrentView);
        _refreshTimer = _timeProvider.CreateTimer(
            static state => ((AppsViewModel)state!).OnRefreshTimerTick(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);

        _navigationService.NavigationChanged += OnNavigationChanged;
        _navigationService.WindowVisibilityChanged += OnWindowVisibilityChanged;
        InitializationTask = IsPageActive ? ActivateAsync() : Task.CompletedTask;
    }

    private void OnNavigationChanged(string route)
    {
        if (route != Routes.Apps && IsUpdatesPaused)
        {
            ReleaseSnapshot(showLatest: route == Routes.Overview);
        }

        ToggleUpdatesPausedCommand.NotifyCanExecuteChanged();
        if (route == Routes.Apps) EnsureProcessSortVisible();

        if (!UpdatePageActivity() && IsPageActive && route == Routes.Apps)
            RebuildVisibleItems(preserveSelectedPosition: true);
    }

    private void OnWindowVisibilityChanged() => UpdatePageActivity();

    private bool UpdatePageActivity()
    {
        var shouldBeActive = !_navigationService.IsWindowHidden && IsProcessSurface(_navigationService.CurrentView);
        if (shouldBeActive == IsPageActive)
        {
            return false;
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
        return true;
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

        if (_navigationService.CurrentView == Routes.Apps && !IsSortColumnVisible(column))
        {
            column = CpuColumn.IsVisible ? ProcessUsageSortColumn.Cpu : ProcessUsageSortColumn.Name;
            descending = CpuColumn.IsVisible;
        }

        SortColumn = column;
        SortDescending = descending;
        if (_pausedOrder is not null)
        {
            _pausedOrder = SortItems(_pausedOrder).ToList();
            _pausedProcessRows = null;
        }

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
        KeepDisplayedOrder(_pausedOrder, ProcessItems);
        _pausedProcessRows = ProcessRows.ToArray();
        IsUpdatesPaused = true;
    }

    private void ReleaseSnapshot(bool showLatest)
    {
        var pending = _pendingSnapshot;
        var captureFailed = _captureFailedWhilePaused;
        _pausedOrder = null;
        _pausedProcessRows = null;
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
        if (SelectedProcess is { IsAppGroup: false } selected &&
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
        _searchCollapsedGroups.Clear();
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
    partial void OnSelectedProcessChanged(ProcessUsageDisplayItem? value) => NotifySelectedProcessChanged();

    private void NotifySelectedProcessChanged()
    {
        OnPropertyChanged(nameof(HasSelectedProcess));
        OnPropertyChanged(nameof(CanOpenConnections));
        OnPropertyChanged(nameof(CanOpenHistory));
    }

    [RelayCommand]
    private void OpenAppConnections()
    {
        if (!CanOpenConnections || SelectedProcess?.AppPath is not { } path) return;
        _appTraffic!.SetConnections(CreateAppTrafficFilter(path, SelectedProcess));
        _navigationService.NavigateTo(Routes.Connections);
    }

    [RelayCommand]
    private void OpenAppHistory()
    {
        if (!CanOpenHistory || SelectedProcess?.AppPath is not { } path) return;
        _appTraffic!.SetHistory(CreateAppTrafficFilter(path, SelectedProcess));
        _navigationService.NavigateTo(Routes.History);
    }

    private AppTrafficFilter CreateAppTrafficFilter(string path, ProcessUsageDisplayItem selected) =>
        new(AppIdentity.ComputeAppIdentifier(path), path, _appGroups.GetValueOrDefault(path)?.DisplayName ?? selected.DisplayName);

    [RelayCommand]
    private void ToggleGroup(ProcessUsageDisplayItem? group)
    {
        if (group is not { IsAppGroup: true }) return;
        var path = group.ExecutablePath;
        if (group.IsExpanded && SelectedProcess is { IsAppGroup: false } selected
            && AppTrafficFilter.PathComparer.Equals(selected.AppPath, path))
        {
            SelectedProcess = group;
        }

        if (HasSearchText)
        {
            if (group.IsExpanded) _searchCollapsedGroups.Add(path);
            else _searchCollapsedGroups.Remove(path);
        }
        else
        {
            group.UserExpanded = !group.IsExpanded;
        }

        RebuildVisibleItems(preserveSelectedPosition: true);
    }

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
        var descending = SortColumn == column
            ? !SortDescending
            : column is not (ProcessUsageSortColumn.Name or ProcessUsageSortColumn.Pid);
        SetSort(column, descending);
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

        var scoped = visible.ToList();
        if (HasSearchText)
        {
            var term = SearchText.Trim();
            visible = scoped.Where(item => item.Matches(term));
        }

        var sorted = (_pausedOrder is null ? SortItems(visible) : visible).ToList();

        // Live values may change sort order every two seconds. Keep the process
        // currently being inspected at its visual position until the user closes
        // the inspector or explicitly changes sorting/filtering. This prevents
        // focus from chasing a moving row while its values continue to update.
        if (preserveSelectedPosition && SelectedProcess is { } selected)
        {
            AnchorRow(sorted, selected, ProcessItems.IndexOf(selected));
        }

        ReconcileVisibleItems(ProcessItems, sorted);
        if (_navigationService.CurrentView == Routes.Apps)
            RebuildProcessRows(sorted, scoped, preserveSelectedPosition);
        NotifySelectedProcessChanged();

        VisibleProcessCount = sorted.Count;
        OnPropertyChanged(nameof(EmptyLabel));
    }

    private void RebuildProcessRows(IReadOnlyList<ProcessUsageDisplayItem> processes,
        IReadOnlyList<ProcessUsageDisplayItem> scoped, bool preserveSelectedPosition)
    {
        var executablePaths = _itemsByProcessId.Values.Select(item => item.GroupableExecutablePath).OfType<string>()
            .ToHashSet(AppTrafficFilter.PathComparer);
        var activePaths = new HashSet<string>(AppTrafficFilter.PathComparer);
        foreach (var item in _itemsByProcessId.Values)
        {
            if (item.GroupableExecutablePath is not { } path)
            {
                item.AppPath = null;
                continue;
            }
            var appPath = AppProcessOwnership.GetOwnerExecutable(path) is { } owner
                && executablePaths.TryGetValue(owner, out var ownerPath) ? ownerPath : path;
            item.AppPath = appPath;
            activePaths.Add(appPath);
        }

        foreach (var path in _appGroups.Keys.Where(path => !activePaths.Contains(path)).ToArray())
        {
            _appGroups.Remove(path);
            _searchCollapsedGroups.Remove(path);
        }

        var groups = new Dictionary<ProcessUsageDisplayItem, List<ProcessUsageDisplayItem>>();
        var topLevel = new List<ProcessUsageDisplayItem>();
        foreach (var process in processes)
        {
            process.IsAppChild = process.AppPath is not null;
            if (process.AppPath is not { } path)
            {
                topLevel.Add(process);
                continue;
            }

            if (!_appGroups.TryGetValue(path, out var group))
            {
                group = ProcessUsageDisplayItem.CreateGroup(path);
                _appGroups.Add(path, group);
            }

            if (!groups.TryGetValue(group, out var members))
            {
                members = [];
                groups.Add(group, members);
                topLevel.Add(group);
            }
            members.Add(process);
        }

        var scopedGroups = scoped.Where(process => process.AppPath is not null)
            .ToLookup(process => process.AppPath!, AppTrafficFilter.PathComparer);
        foreach (var (group, members) in groups)
        {
            group.UpdateGroup(scopedGroups[group.ExecutablePath].ToArray(), members.Count);
            group.IsExpanded = HasSearchText
                ? !_searchCollapsedGroups.Contains(group.ExecutablePath)
                : group.UserExpanded || (SelectedProcess is { IsAppGroup: false } selected && members.Contains(selected));
        }

        var sorted = SortItems(topLevel, useRowNames: true).ToList();
        if (_pausedProcessRows is not null) KeepDisplayedOrder(sorted, _pausedProcessRows);
        var selection = SelectedProcess;
        var selectedRoot = selection;
        var selectedGroupRemoved = selection is { IsAppGroup: true } && !groups.ContainsKey(selection);
        if (selectedRoot is { IsAppGroup: false, AppPath: { } selectedPath })
        {
            selectedRoot = _appGroups.GetValueOrDefault(selectedPath);
        }
        else if (selectedGroupRemoved && selection is not null)
        {
            var helper = processes.FirstOrDefault(process =>
                AppTrafficFilter.PathComparer.Equals(process.ExecutablePath, selection.ExecutablePath));
            selectedRoot = helper?.AppPath is { } ownerPath ? _appGroups.GetValueOrDefault(ownerPath) : null;
        }
        if (preserveSelectedPosition && selectedRoot is not null)
        {
            var previousRoot = (selectedGroupRemoved ? selection : null) ?? selectedRoot;
            var previousIndex = ProcessRows.Where(row => !row.IsAppChild).ToList().IndexOf(previousRoot);
            AnchorRow(sorted, selectedRoot, previousIndex);
        }

        var rows = new List<ProcessUsageDisplayItem>();
        foreach (var root in sorted)
        {
            rows.Add(root);
            if (!root.IsExpanded || !groups.TryGetValue(root, out var members)) continue;

            var children = SortItems(members, useRowNames: true).ToList();
            if (_pausedProcessRows is not null) KeepDisplayedOrder(children, _pausedProcessRows);
            if (preserveSelectedPosition && SelectedProcess is { IsAppChild: true } child && root == selectedRoot)
            {
                var oldIndex = ProcessRows.IndexOf(child);
                var oldRootIndex = ProcessRows.IndexOf(root);
                if (oldIndex > oldRootIndex && oldRootIndex >= 0)
                    AnchorRow(children, child, oldIndex - oldRootIndex - 1);
            }
            rows.AddRange(children);
        }

        var selectedChildHidden = selection is { IsAppGroup: false } && !rows.Contains(selection)
            && selectedRoot is { IsAppGroup: true } && groups.ContainsKey(selectedRoot);
        ReconcileVisibleItems(ProcessRows, rows);
        if (selectedGroupRemoved || selectedChildHidden)
            SelectedProcess = selectedRoot;
        if (IsUpdatesPaused) _pausedProcessRows ??= rows.ToArray();
    }

    private static void KeepDisplayedOrder(List<ProcessUsageDisplayItem> sorted, IEnumerable<ProcessUsageDisplayItem> displayed)
    {
        var current = sorted.ToHashSet();
        var retained = displayed.Where(current.Contains).ToArray();
        var retainedSet = retained.ToHashSet();
        var next = 0;
        for (var index = 0; index < sorted.Count; index++)
        {
            if (retainedSet.Contains(sorted[index])) sorted[index] = retained[next++];
        }
    }

    private static void AnchorRow(List<ProcessUsageDisplayItem> sorted, ProcessUsageDisplayItem selected, int previousIndex)
    {
        var sortedIndex = sorted.IndexOf(selected);
        if (previousIndex < 0 || sortedIndex < 0 || previousIndex == sortedIndex) return;
        sorted.RemoveAt(sortedIndex);
        sorted.Insert(Math.Min(previousIndex, sorted.Count), selected);
    }

    private static void ReconcileVisibleItems(
        BatchObservableCollection<ProcessUsageDisplayItem> items, IReadOnlyList<ProcessUsageDisplayItem> sorted)
    {
        var desiredItems = new HashSet<ProcessUsageDisplayItem>(sorted);
        for (var index = items.Count - 1; index >= 0; index--)
        {
            if (!desiredItems.Contains(items[index]))
            {
                items.RemoveAt(index);
            }
        }

        for (var targetIndex = 0; targetIndex < sorted.Count; targetIndex++)
        {
            var desiredItem = sorted[targetIndex];
            if (targetIndex < items.Count && ReferenceEquals(items[targetIndex], desiredItem))
            {
                continue;
            }

            var currentIndex = items.IndexOf(desiredItem);
            if (currentIndex >= 0)
            {
                items.Move(currentIndex, targetIndex);
            }
            else
            {
                items.Insert(targetIndex, desiredItem);
            }
        }
    }

    private IEnumerable<ProcessUsageDisplayItem> SortItems(IEnumerable<ProcessUsageDisplayItem> items, bool useRowNames = false)
    {
        string Name(ProcessUsageDisplayItem item) => useRowNames ? item.RowName : item.DisplayName;

        return SortColumn switch
        {
            ProcessUsageSortColumn.Name => SortDescending
                ? items.OrderByDescending(Name, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ProcessId)
                : items.OrderBy(Name, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ProcessId),
            ProcessUsageSortColumn.Memory => SortMetric(items, item => item.IsAppGroup ? null : item.WorkingSetBytes),
            ProcessUsageSortColumn.PrivateMemory => SortMetric(items, item => item.PrivateBytes),
            ProcessUsageSortColumn.Download => SortMetric(items, item => item.HasNetworkRates ? item.DownloadSpeedBps : null),
            ProcessUsageSortColumn.Upload => SortMetric(items, item => item.HasNetworkRates ? item.UploadSpeedBps : null),
            ProcessUsageSortColumn.Session => SortMetric(items, item => item.SessionTotalBytes),
            ProcessUsageSortColumn.Pid => SortMetric(items, item => item.IsAppGroup ? null : item.ProcessId),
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

    private IEnumerable<ProcessUsageDisplayItem> SortMetric(
        IEnumerable<ProcessUsageDisplayItem> items, Func<ProcessUsageDisplayItem, long?> metric)
    {
        // Unavailable measurements stay below sampled values in either direction.
        var availableFirst = items.OrderByDescending(item => metric(item).HasValue);
        var ordered = SortDescending ? availableFirst.ThenByDescending(metric) : availableFirst.ThenBy(metric);
        return ordered.ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ProcessId);
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();
        await _columnSaveTask.ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _navigationService.NavigationChanged -= OnNavigationChanged;
        _navigationService.WindowVisibilityChanged -= OnWindowVisibilityChanged;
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
    public bool IsAppGroup { get; }
    internal bool UserExpanded { get; set; }
    public string PrivateMemoryMetric => PrivateMemoryLabel;
    public static string PrivateMemoryLabel => OperatingSystem.IsLinux() ? "Est. private RAM" : "Private commit";

    public string? AppPath { get; internal set; }
    internal string? GroupableExecutablePath => string.IsNullOrWhiteSpace(ExecutablePath) || ServiceHost is not null
        || WindowsProgram?.SeparateInstances == true || (OperatingSystem.IsWindows() && ServiceHostPresentation.HasHostName(ProcessName))
            ? null : ExecutablePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowName))]
    private bool _isAppChild;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandGlyph))]
    [NotifyPropertyChangedFor(nameof(ExpandLabel))]
    private bool _isExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProcessIdLabel))]
    private int _memberCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProcessIdLabel))]
    private int _matchingMemberCount;

    public string ExpandGlyph => IsExpanded ? "▾" : "▸";
    public string ExpandLabel => $"{(IsExpanded ? "Collapse" : "Expand")} {DisplayName} processes";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsSystemProcess))]
    [NotifyPropertyChangedFor(nameof(ProcessTypeLabel))]
    [NotifyPropertyChangedFor(nameof(HasServiceDetails))]
    [NotifyPropertyChangedFor(nameof(ServiceDetails))]
    private ServiceHostInfo? _serviceHost;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(ExpandLabel))]
    [NotifyPropertyChangedFor(nameof(IsSystemProcess))]
    [NotifyPropertyChangedFor(nameof(ProcessTypeLabel))]
    private WindowsProgramInfo? _windowsProgram;

    public bool HasServiceDetails => ServiceHost is not null;
    public string ServiceDetails => ServiceHost is { } host ? ServiceHostPresentation.Details(host) : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsSystemProcess))]
    [NotifyPropertyChangedFor(nameof(ProcessTypeLabel))]
    [NotifyPropertyChangedFor(nameof(RowName))]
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
    [NotifyPropertyChangedFor(nameof(WorkingSetTooltip))]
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
    [NotifyPropertyChangedFor(nameof(TrafficCoverageLabel))]
    [NotifyPropertyChangedFor(nameof(ShowsPartialTraffic))]
    private bool _hasNetworkStats;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadDisplay))]
    [NotifyPropertyChangedFor(nameof(UploadDisplay))]
    [NotifyPropertyChangedFor(nameof(NetworkTelemetryLabel))]
    private bool _hasNetworkRates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadDisplay))]
    [NotifyPropertyChangedFor(nameof(UploadDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionTotalDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionDownloadDisplay))]
    [NotifyPropertyChangedFor(nameof(SessionUploadDisplay))]
    [NotifyPropertyChangedFor(nameof(NetworkTelemetryLabel))]
    private TrafficMeasurement _networkMeasurement;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NetworkTelemetryLabel))]
    [NotifyPropertyChangedFor(nameof(TrafficCoverageLabel))]
    [NotifyPropertyChangedFor(nameof(ShowsPartialTraffic))]
    private bool _hasPartialNetworkStats;

    public bool ShowsPartialTraffic => IsAppGroup && HasNetworkStats && HasPartialNetworkStats;
    public string TrafficCoverageLabel => ShowsPartialTraffic ? "Partial traffic" : string.Empty;

    private ProcessUsageDisplayItem(string executablePath)
    {
        IsAppGroup = true;
        ExecutablePath = executablePath;
        AppPath = executablePath;
    }

    internal static ProcessUsageDisplayItem CreateGroup(string executablePath) => new(executablePath);

    internal void UpdateGroup(IReadOnlyList<ProcessUsageDisplayItem> members, int matchingMemberCount)
    {
        var owner = members.Where(item => AppTrafficFilter.PathComparer.Equals(item.ExecutablePath, ExecutablePath))
            .MinBy(item => item.ProcessId);
        MemberCount = members.Count;
        MatchingMemberCount = matchingMemberCount;
        ProcessName = owner?.ProcessName ?? AppIdentity.ResolveDisplayName(ExecutablePath, string.Empty);
        WindowsProgram = owner?.WindowsProgram;
        PrivateBytes = members.Sum(item => Math.Max(0, item.PrivateBytes));
        HasCpuSample = members.Any(item => item.HasCpuSample);
        CpuPercent = members.Where(item => item.HasCpuSample).Sum(item => item.CpuPercent);

        var trafficMembers = members.Where(item => item.HasNetworkStats).ToArray();
        // Keep measured and estimated values distinct. An aggregate that includes
        // estimates is itself estimated, and missing processes make it partial.
        NetworkMeasurement = trafficMembers.Any(item => item.NetworkMeasurement == TrafficMeasurement.Estimated)
            ? TrafficMeasurement.Estimated
            : trafficMembers.Length > 0 ? TrafficMeasurement.Measured : TrafficMeasurement.Unavailable;
        HasNetworkStats = trafficMembers.Length > 0;
        HasPartialNetworkStats = trafficMembers.Length < members.Count || trafficMembers.Any(item => !item.HasNetworkRates);
        var rateMembers = trafficMembers.Where(item => item.HasNetworkRates).ToArray();
        HasNetworkRates = rateMembers.Length > 0;
        DownloadSpeedBps = rateMembers.Sum(item => item.DownloadSpeedBps);
        UploadSpeedBps = rateMembers.Sum(item => item.UploadSpeedBps);
        SessionBytesReceived = trafficMembers.Sum(item => item.SessionBytesReceived);
        SessionBytesSent = trafficMembers.Sum(item => item.SessionBytesSent);
    }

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
            var name = AppIdentity.ResolveDisplayName(ExecutablePath, ProcessName);
            return string.IsNullOrWhiteSpace(name) ? "Unknown process" : name;
        }
    }

    public string ProcessIdLabel => IsAppGroup
        ? MatchingMemberCount < MemberCount ? $"{MatchingMemberCount} of {MemberCount} processes match"
            : MemberCount == 1 ? "1 process" : $"{MemberCount} processes"
        : $"PID {ProcessId}";
    public string RowName => IsAppChild && !string.IsNullOrWhiteSpace(ProcessName) ? ProcessName : DisplayName;
    public string CpuDisplay => HasCpuSample ? $"{CpuPercent:F1}%" : "—";
    public string MemoryDisplay => IsAppGroup ? "—" : ByteFormatter.FormatBytes(Math.Max(0, WorkingSetBytes));
    public string WorkingSetTooltip => IsAppGroup ? $"Working sets can share pages. Use {PrivateMemoryLabel} for the app total." : MemoryDisplay;
    public string PidDisplay => IsAppGroup ? "—" : ProcessId.ToString();
    public string PrivateDisplay => ByteFormatter.FormatBytes(Math.Max(0, PrivateBytes));
    public string PrivateMemoryDisplay => ByteFormatter.FormatBytes(Math.Max(0, PrivateBytes));
    public string DownloadDisplay => HasNetworkRates ? TrafficPrefix + ByteFormatter.FormatSpeed(DownloadSpeedBps) : "—";
    public string UploadDisplay => HasNetworkRates ? TrafficPrefix + ByteFormatter.FormatSpeed(UploadSpeedBps) : "—";
    public string SessionDownloadDisplay => HasNetworkStats ? TrafficPrefix + ByteFormatter.FormatBytes(Math.Max(0, SessionBytesReceived)) : "—";
    public string SessionUploadDisplay => HasNetworkStats ? TrafficPrefix + ByteFormatter.FormatBytes(Math.Max(0, SessionBytesSent)) : "—";
    public long? SessionTotalBytes => HasNetworkStats
        ? Math.Max(0, SessionBytesReceived) + Math.Max(0, SessionBytesSent)
        : null;
    public string SessionTotalDisplay => SessionTotalBytes is { } bytes ? TrafficPrefix + ByteFormatter.FormatBytes(bytes) : "—";
    public bool IsSystemProcess => ServiceHost is not null || (WindowsProgram?.IsSystemProcess ?? (string.IsNullOrWhiteSpace(ExecutablePath)
                                   || string.Equals(ProcessName, "System", StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(ProcessName, "Idle", StringComparison.OrdinalIgnoreCase)));
    public string ProcessTypeLabel => IsAppGroup ? "Application" : ServiceHost is { } host ? host.IsSharedHost ? "Service host" : "Windows service"
        : WindowsProgram is { } program ? program.IsSystemProcess switch { true => "Windows component", false => "Windows app", _ => "Windows program" }
        : IsSystemProcess ? "System process" : "User process";
    public string ExecutablePathDisplay => string.IsNullOrWhiteSpace(ExecutablePath)
        ? "Executable path unavailable"
        : ExecutablePath;
    private string TrafficPrefix => NetworkMeasurement == TrafficMeasurement.Estimated ? "≈ " : string.Empty;

    public string NetworkTelemetryLabel => HasNetworkStats
        ? (NetworkMeasurement == TrafficMeasurement.Estimated ? "Estimated traffic" : "Measured traffic")
            + (HasPartialNetworkStats ? " · partial coverage" : "")
            + (HasNetworkRates ? "" : " · rates unavailable")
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
        HasNetworkRates = snapshot.HasNetworkStats && snapshot.HasNetworkRates;
        NetworkMeasurement = snapshot.HasNetworkStats ? snapshot.NetworkMeasurement : TrafficMeasurement.Unavailable;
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
    Upload,
    Session,
    PrivateMemory,
    Pid
}
