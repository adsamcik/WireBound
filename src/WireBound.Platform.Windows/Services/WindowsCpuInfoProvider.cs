using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using WireBound.Platform.Abstract.Models;
using WireBound.Platform.Abstract.Services;

namespace WireBound.Platform.Windows.Services;

/// <summary>
/// Samples total and per-core Windows CPU counters from one snapshot.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsCpuInfoProvider : ICpuInfoProvider
{
    private const string UsageCounter = "% Processor Time";
    private const string KernelCounter = "% Privileged Time";
    private readonly PerformanceCounterCategory _category = new("Processor");
    private readonly string[] _coreInstances;
    private readonly ProcessorSample[] _previousCoreSamples;
    private readonly string _processorName;
    private readonly double? _frequencyMhz;
    private ProcessorSample _previousTotalSample;

    private readonly record struct ProcessorSample(CounterSample? Usage, CounterSample? Kernel);

    public WindowsCpuInfoProvider()
    {
        (_processorName, _frequencyMhz) = ReadProcessorMetadata();

        _coreInstances = new string[Environment.ProcessorCount];
        _previousCoreSamples = new ProcessorSample[_coreInstances.Length];
        for (var i = 0; i < _coreInstances.Length; i++)
            _coreInstances[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var snapshot = _category.ReadCategory();
        var usage = snapshot[UsageCounter];
        var kernel = snapshot[KernelCounter];
        _previousTotalSample = ReadSample(usage, kernel, "_Total");
        for (var i = 0; i < _coreInstances.Length; i++)
            _previousCoreSamples[i] = ReadSample(usage, kernel, _coreInstances[i]);
    }

    private static (string Name, double? FrequencyMhz) ReadProcessorMetadata()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = key?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "Unknown Processor";
            return (name, key?.GetValue("~MHz") is int mhz ? mhz : null);
        }
        catch
        {
            return ("Unknown Processor", null);
        }
    }

    public string GetProcessorName() => _processorName;

    public int GetProcessorCount() => _coreInstances.Length;

    public CpuInfoData GetCpuInfo()
    {
        var snapshot = _category.ReadCategory();
        var usage = snapshot[UsageCounter];
        var kernel = snapshot[KernelCounter];
        var (totalUsage, totalKernelUsage) = Measure(ReadSample(usage, kernel, "_Total"), ref _previousTotalSample);
        var perCoreUsage = new double[_coreInstances.Length];
        var perCoreKernelUsage = new double[_coreInstances.Length];

        for (var i = 0; i < _coreInstances.Length; i++)
        {
            var current = ReadSample(usage, kernel, _coreInstances[i]);
            (perCoreUsage[i], perCoreKernelUsage[i]) = Measure(current, ref _previousCoreSamples[i]);
        }

        return new CpuInfoData
        {
            UsagePercent = totalUsage,
            PerCoreUsagePercent = perCoreUsage,
            KernelUsagePercent = totalKernelUsage,
            PerCoreKernelUsagePercent = perCoreKernelUsage,
            ProcessorCount = _coreInstances.Length,
            FrequencyMhz = _frequencyMhz,
            TemperatureCelsius = null // Would require WMI or LibreHardwareMonitor for temps
        };
    }

    private static ProcessorSample ReadSample(InstanceDataCollection? usage, InstanceDataCollection? kernel, string instance) =>
        new(usage?[instance]?.Sample, kernel?[instance]?.Sample);

    private static (double Usage, double Kernel) Measure(ProcessorSample current, ref ProcessorSample previous)
    {
        var usage = CalculatePercentage(previous.Usage, current.Usage);
        var kernel = CalculatePercentage(previous.Kernel, current.Kernel);
        previous = current;
        return (usage, Math.Min(usage, kernel));
    }

    private static double CalculatePercentage(CounterSample? previous, CounterSample? current)
    {
        if (previous is not { } before || current is not { } after)
            return 0;

        var value = CounterSample.Calculate(before, after);
        return float.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0;
    }

    public bool SupportsPerCoreUsage => true;
    public bool SupportsTemperature => false; // Would need LibreHardwareMonitor
    public bool SupportsFrequency => true;

}
