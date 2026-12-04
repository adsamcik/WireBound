using CommunityToolkit.Mvvm.ComponentModel;
using WireBound.Core.Helpers;
using WireBound.Platform.Abstract.Models;

namespace WireBound.Avalonia.ViewModels;

public sealed partial class GpuAdapterViewModel(string id) : ObservableObject
{
    internal string Id { get; } = id;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _utilization = string.Empty;

    [ObservableProperty]
    private string _videoMemory = string.Empty;

    internal void Update(GpuAdapterInfo adapter)
    {
        Name = adapter.Name;
        Utilization = adapter.UtilizationPercent is double percent ? $"{percent:F0}%" : "Unavailable";
        VideoMemory = (adapter.VideoMemoryUsedBytes, adapter.VideoMemoryTotalBytes) switch
        {
            (long used, long total) => $"{ByteFormatter.FormatBytes(used)} / {ByteFormatter.FormatBytes(total)}",
            (long used, null) => $"{ByteFormatter.FormatBytes(used)} used",
            (null, long total) => $"Usage unavailable ({ByteFormatter.FormatBytes(total)} total)",
            _ => "Unavailable"
        };
    }
}
