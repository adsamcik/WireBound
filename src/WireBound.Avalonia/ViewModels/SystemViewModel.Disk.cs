using CommunityToolkit.Mvvm.ComponentModel;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using WireBound.Avalonia.Helpers;
using WireBound.Core.Helpers;
using WireBound.Core.Models;
using WireBound.Platform.Abstract.Models;

namespace WireBound.Avalonia.ViewModels;

public sealed record DiskOption(string? Id, string Name);

public sealed partial class SystemViewModel
{
    private sealed record DiskFrame(long Sequence, DateTime Timestamp, DiskStats Disk);

    private static readonly DiskOption AllDisks = new(null, "All drives");
    private readonly CircularBuffer<DiskFrame> _diskBuffer = new(MaxBufferedHistoryPoints);
    private DiskFrame[] _savedDiskFrames = [];
    private long _diskSequence;
    private DiskFrame? _pendingDiskFrame;
    private DiskFrame? _shownDiskFrame;
    private bool _updatingDiskOptions;

    private readonly BatchObservableCollection<DateTimePoint> _selectedDiskReadPoints = new();
    private readonly BatchObservableCollection<DateTimePoint> _selectedDiskWritePoints = new();
    private readonly BatchObservableCollection<DateTimePoint> _selectedDiskActivityPoints = new();

    public BatchObservableCollection<DateTimePoint> DiskReadHistoryPoints { get; } = new();
    public BatchObservableCollection<DateTimePoint> DiskWriteHistoryPoints { get; } = new();
    public ISeries[] DiskSeries { get; }
    public ISeries[] SelectedDiskThroughputSeries { get; }
    public ISeries[] SelectedDiskActivitySeries { get; }
    public Axis[] DiskActivityXAxes { get; } = CreateTimeAxes();
    public Axis[] DiskActivityYAxes { get; } = CreatePercentageYAxes("Active time");

    [ObservableProperty]
    private IReadOnlyList<DiskOption> _diskOptions = [AllDisks];

    private DiskOption _selectedDisk = AllDisks;

    public DiskOption SelectedDisk
    {
        get => _selectedDisk;
        set
        {
            if (value is null || !SetProperty(ref _selectedDisk, value) || _updatingDiskOptions)
                return;

            OnPropertyChanged(nameof(DiskActivityLabel));
            RefreshSelectedDiskChart(GetVisibleDiskFrames(_diskBuffer.ToArray(), _shownDiskFrame?.Sequence));
        }
    }

    [ObservableProperty]
    private string _aggregateDiskRead = "—";

    [ObservableProperty]
    private string _aggregateDiskWrite = "—";

    [ObservableProperty]
    private string _diskActivityFormatted = "—";

    [ObservableProperty]
    private string _diskRead = "—";

    [ObservableProperty]
    private string _diskWrite = "—";

    [ObservableProperty]
    private string? _diskStatus = "Waiting for disk activity data";

    public bool HasDiskStatus => DiskStatus != null;
    public string DiskActivityLabel => SelectedDisk.Id == null ? "Busiest drive active time" : "Active time";

    partial void OnDiskStatusChanged(string? value) => OnPropertyChanged(nameof(HasDiskStatus));

    private void UpdateDiskOptions(DiskStats disk)
    {
        if (disk.Devices is not { } devices)
            return;

        if (DiskOptions.Count == devices.Count + 1 &&
            devices.Select((device, index) => device.Id == DiskOptions[index + 1].Id &&
                device.Name == DiskOptions[index + 1].Name).All(matches => matches))
        {
            return;
        }

        var selectedId = SelectedDisk?.Id;
        var options = new[] { AllDisks }.Concat(devices.Select(d => new DiskOption(d.Id, d.Name))).ToArray();
        _updatingDiskOptions = true;
        DiskOptions = options;
        SelectedDisk = options.FirstOrDefault(d => d.Id == selectedId) ?? AllDisks;
        // The ItemsSource replacement can reset the control even if the selected option is unchanged.
        OnPropertyChanged(nameof(SelectedDisk));
        OnPropertyChanged(nameof(DiskActivityLabel));
        _updatingDiskOptions = false;
    }

    private static DiskActivitySample? GetDiskSample(DiskStats disk, string? id) =>
        id == null ? disk.Sample : disk.Devices?.FirstOrDefault(d => d.Id == id)?.Sample;

    private void UpdateDiskValues(DiskStats disk, DiskActivitySample? sample)
    {
        DiskActivityFormatted = sample is { } activity ? $"{activity.ActivityPercent:F1}%" : "—";
        DiskRead = FormatDiskRate(sample?.ReadBytesPerSecond);
        DiskWrite = FormatDiskRate(sample?.WriteBytesPerSecond);
        DiskStatus = sample.HasValue ? null : disk.Devices switch
        {
            null => "Disk activity unavailable",
            { Count: 0 } => "No drives detected",
            _ => "Waiting for disk activity data"
        };
    }

    private void UpdateAggregateDiskValues(DiskActivitySample? sample)
    {
        AggregateDiskRead = FormatDiskRate(sample?.ReadBytesPerSecond);
        AggregateDiskWrite = FormatDiskRate(sample?.WriteBytesPerSecond);
    }

    private static string FormatDiskRate(long? rate) =>
        rate.HasValue ? ByteFormatter.FormatSpeedInBytes(rate.Value) : "—";

    private void RefreshDiskCharts()
    {
        var frames = _diskBuffer.ToArray();
        if (frames.Length == 0)
            return;

        _shownDiskFrame = frames[^1];
        UpdateDiskOptions(_shownDiskFrame.Disk);
        UpdateAggregateDiskValues(_shownDiskFrame.Disk.Sample);
        var visible = GetVisibleDiskFrames(frames, _shownDiskFrame.Sequence);
        DiskReadHistoryPoints.ReplaceAll(visible.Select(f => new DateTimePoint(f.Timestamp, f.Disk.Sample?.ReadBytesPerSecond)));
        DiskWriteHistoryPoints.ReplaceAll(visible.Select(f => new DateTimePoint(f.Timestamp, f.Disk.Sample?.WriteBytesPerSecond)));
        RefreshSelectedDiskChart(visible);
    }

    private DiskFrame[] GetVisibleDiskFrames(DiskFrame[] frames, long? shownSequence)
    {
        var visible = frames.Where(frame => frame.Sequence <= shownSequence).TakeLast(_liveWindowPointLimit).ToArray();
        if (visible.Length == 0 || visible.Length == _liveWindowPointLimit)
            return visible;

        return Volatile.Read(ref _savedDiskFrames)
            .Where(frame => frame.Timestamp < visible[0].Timestamp)
            .TakeLast(_liveWindowPointLimit - visible.Length)
            .Concat(visible).ToArray();
    }

    private void RefreshSelectedDiskChart(DiskFrame[] frames)
    {
        if (frames.Length == 0)
            return;

        var id = SelectedDisk?.Id;
        var points = frames
            .Select(f => (f.Timestamp, Sample: GetDiskSample(f.Disk, id))).ToArray();
        // An unavailable interval ends a drive's history, even if its identifier later reappears.
        var start = id == null ? 0 : Array.FindLastIndex(points, point => !point.Sample.HasValue) + 1;
        var visible = points.Skip(start);
        _selectedDiskActivityPoints.ReplaceAll(visible.Select(p => new DateTimePoint(p.Timestamp, p.Sample?.ActivityPercent)));
        _selectedDiskReadPoints.ReplaceAll(visible.Select(p => new DateTimePoint(p.Timestamp, p.Sample?.ReadBytesPerSecond)));
        _selectedDiskWritePoints.ReplaceAll(visible.Select(p => new DateTimePoint(p.Timestamp, p.Sample?.WriteBytesPerSecond)));
        UpdateDiskValues(frames[^1].Disk, points[^1].Sample);
    }

    private void UpdateDiskCharts()
    {
        var frame = Volatile.Read(ref _pendingDiskFrame);
        if (frame == null || frame.Sequence <= _shownDiskFrame?.Sequence)
            return;

        if (frame.Sequence != _shownDiskFrame?.Sequence + 1)
        {
            // Recover skipped intervals when the UI coalesces notifications.
            RefreshDiskCharts();
            return;
        }

        _shownDiskFrame = frame;
        var previousId = SelectedDisk?.Id;
        UpdateDiskOptions(frame.Disk);
        var id = SelectedDisk?.Id;
        UpdateAggregateDiskValues(frame.Disk.Sample);
        AddHistoryPoint(DiskReadHistoryPoints, frame.Timestamp, frame.Disk.Sample?.ReadBytesPerSecond);
        AddHistoryPoint(DiskWriteHistoryPoints, frame.Timestamp, frame.Disk.Sample?.WriteBytesPerSecond);
        if (id != previousId)
        {
            RefreshSelectedDiskChart(GetVisibleDiskFrames(_diskBuffer.ToArray(), frame.Sequence));
            return;
        }

        var sample = GetDiskSample(frame.Disk, id);
        UpdateDiskValues(frame.Disk, sample);
        if (id != null && !sample.HasValue)
        {
            _selectedDiskActivityPoints.Clear();
            _selectedDiskReadPoints.Clear();
            _selectedDiskWritePoints.Clear();
            return;
        }

        AddHistoryPoint(_selectedDiskActivityPoints, frame.Timestamp, sample?.ActivityPercent);
        AddHistoryPoint(_selectedDiskReadPoints, frame.Timestamp, sample?.ReadBytesPerSecond);
        AddHistoryPoint(_selectedDiskWritePoints, frame.Timestamp, sample?.WriteBytesPerSecond);
    }
}
