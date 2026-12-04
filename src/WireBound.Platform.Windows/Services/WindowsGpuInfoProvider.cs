using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Windows.Services;

[SupportedOSPlatform("windows")]
public sealed partial class WindowsGpuInfoProvider : IGpuInfoProvider, IDisposable
{
    private const uint FormatDouble = 0x200;
    private const uint FormatLarge = 0x400;
    private const uint FormatNoCap100 = 0x8000;
    private const uint MoreData = 0x800007D2;
    private const int RefreshMilliseconds = 30_000;

    private IReadOnlyList<DxgiGpuAdapters.Adapter> _adapters = [];
    private readonly HashSet<long> _linkedAdapters = [];
    private long? _lastRefresh;
    private nint _query;
    private nint _engine;
    private nint _memory;
    private bool _disposed;

    public IReadOnlyList<GpuAdapterInfo> GetAdapters()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var now = Environment.TickCount64;
        if (_lastRefresh is null || now - _lastRefresh >= RefreshMilliseconds)
        {
            _lastRefresh = now;
            _adapters = DxgiGpuAdapters.Enumerate();
            if (_adapters.Count > 0 && (_engine == 0 || _memory == 0))
            {
                CloseQuery();
                OpenQuery();
            }
        }

        if (_adapters.Count == 0)
            return [];

        var hasSample = _query != 0 && PdhCollectQueryData(_query) == 0;
        var engines = hasSample ? ReadCounter(_engine, FormatDouble | FormatNoCap100) : [];
        var memory = hasSample ? ReadCounter(_memory, FormatLarge) : [];

        return BuildReadings(
            _adapters,
            engines.Select(item => (item.Name, item.Value.Double)),
            memory.Select(item => (item.Name, item.Value.Large)),
            _linkedAdapters);
    }

    internal static IReadOnlyList<GpuAdapterInfo> BuildReadings(
        IReadOnlyList<DxgiGpuAdapters.Adapter> adapters,
        IEnumerable<(string Name, double Percent)> engines,
        IEnumerable<(string Name, long Bytes)> memory,
        HashSet<long> linkedAdapters)
    {
        // One counter per active process/engine. Sum within an engine, then take
        // the busiest engine for the adapter, as in Windows Task Manager.
        var engineTotals = new Dictionary<(long Luid, int Physical, int Engine), double>();
        foreach (var (name, percent) in engines)
        {
            var match = EngineInstance().Match(name);
            if (!TryReadInstance(match, out var luid, out var physical)
                || !int.TryParse(match.Groups[4].ValueSpan, out var engine)
                || !double.IsFinite(percent) || percent < 0)
            {
                continue;
            }

            var key = (luid, physical, engine);
            engineTotals[key] = engineTotals.GetValueOrDefault(key) + percent;
            if (physical != 0)
                linkedAdapters.Add(luid);
        }

        var busiestEngines = engineTotals
            .GroupBy(item => item.Key.Luid)
            .ToDictionary(group => group.Key, group => Math.Min(100, group.Max(item => item.Value)));

        var memoryByAdapter = new Dictionary<long, long>();
        foreach (var (name, bytes) in memory)
        {
            if (!TryReadInstance(MemoryInstance().Match(name), out var luid, out var physical) || bytes < 0)
                continue;

            if (physical == 0)
                memoryByAdapter[luid] = bytes;
            else
                linkedAdapters.Add(luid);
        }

        return adapters.Select(adapter =>
        {
            var usage = busiestEngines.TryGetValue(adapter.Luid, out var percent) ? percent : (double?)null;
            // DXGI describes one adapter; capacity cannot safely be compared to
            // combined usage across the physical members of a linked adapter.
            var total = linkedAdapters.Contains(adapter.Luid) ? null : adapter.DedicatedVideoMemory;
            var used = total is > 0 && memoryByAdapter.TryGetValue(adapter.Luid, out var bytes)
                ? bytes
                : (long?)null;
            return new GpuAdapterInfo(adapter.Luid.ToString("x16", CultureInfo.InvariantCulture),
                adapter.Name, usage, used, total);
        }).ToArray();
    }

    [GeneratedRegex(@"^pid_[0-9]+_luid_0x([a-f0-9]+)_0x([a-f0-9]+)_phys_([0-9]+)_eng_([0-9]+)_engtype_.+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EngineInstance();

    [GeneratedRegex(@"^luid_0x([a-f0-9]+)_0x([a-f0-9]+)_phys_([0-9]+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MemoryInstance();

    private static bool TryReadInstance(Match match, out long luid, out int physical)
    {
        luid = 0;
        physical = 0;
        if (!match.Success
            || !uint.TryParse(match.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var high)
            || !uint.TryParse(match.Groups[2].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var low)
            || !int.TryParse(match.Groups[3].ValueSpan, out physical))
        {
            return false;
        }

        luid = ((long)high << 32) | low;
        return true;
    }

    private void OpenQuery()
    {
        if (PdhOpenQueryW(null, 0, out var query) != 0)
            return;

        _query = query;
        if (PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _engine) != 0)
            _engine = 0;
        if (PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", 0, out _memory) != 0)
            _memory = 0;
    }

    private static List<(string Name, CounterValue Value)> ReadCounter(nint counter, uint format)
    {
        uint bufferSize = 0;
        if (counter == 0 || PdhGetFormattedCounterArrayW(counter, format, ref bufferSize, out _, 0) != MoreData)
            return [];

        // The set of process instances can grow between sizing and collection.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (bufferSize == 0 || bufferSize > int.MaxValue)
                break;

            var buffer = Marshal.AllocHGlobal((int)bufferSize);
            try
            {
                var status = PdhGetFormattedCounterArrayW(counter, format, ref bufferSize, out var count, buffer);
                if (status == MoreData)
                    continue;
                if (status != 0)
                    break;

                var result = new List<(string, CounterValue)>((int)count);
                var itemSize = Marshal.SizeOf<CounterItem>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<CounterItem>(buffer + i * itemSize);
                    if (item.Value.Status is 0 or 1 && Marshal.PtrToStringUni(item.Name) is { } name)
                        result.Add((name, item.Value));
                }

                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return [];
    }

    private void CloseQuery()
    {
        if (_query != 0)
            PdhCloseQuery(_query);
        _query = _engine = _memory = 0;
    }

    public void Dispose()
    {
        StopSampling();
        _disposed = true;
    }

    public void StopSampling()
    {
        CloseQuery();
        _lastRefresh = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem
    {
        public nint Name;
        public CounterValue Value;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct CounterValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Double;
        [FieldOffset(8)] public long Large;
    }

    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? source, nuint userData, out nint query);

    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nuint userData, out nint counter);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize,
        out uint itemCount, nint buffer);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(nint query);
}
