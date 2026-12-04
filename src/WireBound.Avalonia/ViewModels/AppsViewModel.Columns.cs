using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WireBound.Avalonia.Services;
using WireBound.Core;

namespace WireBound.Avalonia.ViewModels;

public sealed partial class AppsViewModel
{
    private ProcessColumnPreferences? _columnPreferences;
    private Task _columnSaveTask = Task.CompletedTask;

    public ProcessColumnOption NameColumn { get; private set; } = null!;
    public ProcessColumnOption CpuColumn { get; private set; } = null!;
    public ProcessColumnOption MemoryColumn { get; private set; } = null!;
    public ProcessColumnOption DownloadColumn { get; private set; } = null!;
    public ProcessColumnOption UploadColumn { get; private set; } = null!;
    public ProcessColumnOption SessionColumn { get; private set; } = null!;
    public ProcessColumnOption PrivateMemoryColumn { get; private set; } = null!;
    public ProcessColumnOption PidColumn { get; private set; } = null!;
    public IReadOnlyList<ProcessColumnOption> MetricColumns { get; private set; } = [];

    public double ProcessTableMinWidth => 280 + MetricColumns.Where(column => column.IsVisible).Sum(column => column.Width);

    [ObservableProperty]
    private string? _columnSaveError;

    [ObservableProperty]
    private bool _canChooseColumns;

    public Task ColumnPreferencesTask { get; private set; } = Task.CompletedTask;

    private void InitializeColumns(ProcessColumnPreferences? preferences)
    {
        _columnPreferences = preferences;
        NameColumn = new(ProcessUsageSortColumn.Name, "App / process", 0);
        CpuColumn = new(ProcessUsageSortColumn.Cpu, "CPU", 80);
        MemoryColumn = new(ProcessUsageSortColumn.Memory, "Resident RAM", 116);
        DownloadColumn = new(ProcessUsageSortColumn.Download, "Download", 108);
        UploadColumn = new(ProcessUsageSortColumn.Upload, "Upload", 108);
        SessionColumn = new(ProcessUsageSortColumn.Session, "Session traffic", 122);
        PrivateMemoryColumn = new(ProcessUsageSortColumn.PrivateMemory, ProcessUsageDisplayItem.PrivateMemoryLabel, 134);
        PidColumn = new(ProcessUsageSortColumn.Pid, "PID", 76);
        MetricColumns = [CpuColumn, MemoryColumn, PrivateMemoryColumn, DownloadColumn, UploadColumn, SessionColumn, PidColumn];

        ApplyColumns(ProcessColumnPreferences.DefaultColumns);
        ColumnPreferencesTask = LoadColumnPreferencesAsync();
    }

    private async Task LoadColumnPreferencesAsync()
    {
        var selected = ProcessColumnPreferences.DefaultColumns;
        if (_columnPreferences is not null)
        {
            try
            {
                selected = await _columnPreferences.LoadAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger?.LogWarning(ex, "Unable to load process columns");
            }
        }

        await _dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            ApplyColumns(selected);
            CanChooseColumns = true;
        }).ConfigureAwait(false);
    }

    private void ApplyColumns(IReadOnlyCollection<ProcessUsageSortColumn> selection)
    {
        foreach (var column in MetricColumns)
        {
            column.IsVisible = selection.Contains(column.SortColumn);
        }

        OnPropertyChanged(nameof(ProcessTableMinWidth));
        EnsureProcessSortVisible();
        NotifySortGlyphsChanged();
    }

    private void EnsureProcessSortVisible()
    {
        if (_navigationService.CurrentView == Routes.Apps && !IsSortColumnVisible(SortColumn))
        {
            SetSort(SortColumn, SortDescending);
        }
    }

    private bool IsSortColumnVisible(ProcessUsageSortColumn sort) =>
        sort == ProcessUsageSortColumn.Name || MetricColumns.Any(column => column.SortColumn == sort && column.IsVisible);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ToggleProcessColumnAsync(ProcessColumnOption? column)
    {
        if (_disposed || column is null || !MetricColumns.Contains(column)) return Task.CompletedTask;

        column.IsVisible = !column.IsVisible;
        OnPropertyChanged(nameof(ProcessTableMinWidth));
        EnsureProcessSortVisible();

        if (_columnPreferences is null) return Task.CompletedTask;

        var selection = MetricColumns.Where(option => option.IsVisible).Select(option => option.SortColumn).ToArray();
        return _columnSaveTask = SaveColumnSelectionAsync(_columnSaveTask, _columnPreferences, selection);
    }

    private async Task SaveColumnSelectionAsync(
        Task previousSave, ProcessColumnPreferences preferences, ProcessUsageSortColumn[] selection)
    {
        await previousSave;
        try
        {
            await preferences.SaveAsync(selection);
            ColumnSaveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Unable to save process columns");
            ColumnSaveError = "Couldn’t save columns. Change a column to try again.";
        }
    }

    private void NotifySortGlyphsChanged()
    {
        NameColumn.UpdateSort(SortColumn, SortDescending);
        foreach (var column in MetricColumns)
        {
            column.UpdateSort(SortColumn, SortDescending);
        }
    }
}

public sealed partial class ProcessColumnOption(ProcessUsageSortColumn sortColumn, string label, double width) : ObservableObject
{
    public ProcessUsageSortColumn SortColumn { get; } = sortColumn;
    public string Label { get; } = label;
    public double Width { get; } = width;

    [ObservableProperty]
    private bool _isVisible = true;

    [ObservableProperty]
    private bool _isActiveSort;

    [ObservableProperty]
    private string _sortGlyph = string.Empty;

    [ObservableProperty]
    private string _sortActionName = $"Sort by {label}";

    internal void UpdateSort(ProcessUsageSortColumn sort, bool descending)
    {
        IsActiveSort = sort == SortColumn;
        SortGlyph = IsActiveSort ? descending ? "▼" : "▲" : string.Empty;
        SortActionName = IsActiveSort
            ? $"Sort by {Label}, currently {(descending ? "descending" : "ascending")}"
            : $"Sort by {Label}";
    }
}
