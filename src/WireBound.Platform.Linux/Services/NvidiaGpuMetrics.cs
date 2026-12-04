using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using WireBound.Platform.Abstract.Models;

namespace WireBound.Platform.Linux.Services;

[SupportedOSPlatform("linux")]
internal sealed class NvidiaGpuMetrics
{
    private const string Nvml = "libnvidia-ml.so.1";

    private bool _initialized;
    private bool _unavailable;
    private long _nextInitAttempt;

    public GpuAdapterInfo? Read(string slot, string fallbackName)
    {
        if (_unavailable)
            return null;

        try
        {
            if (!_initialized)
            {
                var now = Environment.TickCount64;
                if (now < _nextInitAttempt)
                    return null;

                // Initialization errors such as a missing or unloaded driver
                // leave the adapter visible with unavailable metrics.
                _initialized = nvmlInit_v2() == 0;
                if (!_initialized)
                {
                    _nextInitAttempt = now + 30_000;
                    return null;
                }
            }

            if (nvmlDeviceGetHandleByPciBusId_v2(slot, out var device) != 0)
                return null;

            var nameBuffer = new byte[96];
            var name = nvmlDeviceGetName(device, nameBuffer, (uint)nameBuffer.Length) == 0
                && Array.IndexOf(nameBuffer, (byte)0) is > 0 and var length
                ? $"{Encoding.UTF8.GetString(nameBuffer, 0, length)} ({slot})"
                : fallbackName;

            double? utilization = nvmlDeviceGetUtilizationRates(device, out var rates) == 0 && rates.Gpu <= 100
                ? rates.Gpu
                : null;
            long? used = null;
            long? total = null;
            if (nvmlDeviceGetMemoryInfo(device, out var memory) == 0 && memory.Total is > 0 and <= long.MaxValue)
            {
                total = (long)memory.Total;
                if (memory.Used <= memory.Total)
                    used = (long)memory.Used;
            }

            return new(slot, name, utilization, used, total);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _unavailable = true;
            return null;
        }
    }

    public void Stop()
    {
        if (!_initialized)
            return;

        _initialized = false;
        nvmlShutdown();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization
    {
        public uint Gpu;
        public uint MemoryController;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [DllImport(Nvml, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlInit_v2();

    [DllImport(Nvml, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlShutdown();

    [DllImport(Nvml, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetHandleByPciBusId_v2(
        [MarshalAs(UnmanagedType.LPStr)] string pciBusId, out nint device);

    [DllImport(Nvml, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetName(nint device, [Out] byte[] name, uint length);

    [DllImport(Nvml, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetUtilizationRates(nint device, out Utilization utilization);

    [DllImport(Nvml, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetMemoryInfo(nint device, out Memory memory);
}
