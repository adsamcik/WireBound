using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WireBound.Platform.Windows.Services;

[SupportedOSPlatform("windows")]
internal static class DxgiGpuAdapters
{
    private static readonly Guid Factory1Id = new("770AAE78-F26F-4DBA-A829-253C83D1B387");

    internal sealed record Adapter(long Luid, string Name, long? DedicatedVideoMemory);

    internal static IReadOnlyList<Adapter> Enumerate()
    {
        if (CreateDXGIFactory1(in Factory1Id, out var factory) < 0)
            return [];

        try
        {
            // COM vtable slots from IDXGIFactory1 and IDXGIAdapter1.
            var enumerate = GetMethod<EnumAdapters1>(factory, 12);
            var result = new List<Adapter>();
            for (uint index = 0; enumerate(factory, index, out var adapter) >= 0; index++)
            {
                try
                {
                    var getDescription = GetMethod<GetDesc1>(adapter, 10);
                    if (getDescription(adapter, out var description) < 0 || (description.Flags & 2) != 0)
                        continue;

                    var luid = ((long)description.LuidHigh << 32) | description.LuidLow;
                    var capacity = description.DedicatedVideoMemory;
                    result.Add(new(luid, description.Description.Trim(),
                        capacity > 0 && (ulong)capacity <= long.MaxValue ? (long)capacity : null));
                }
                finally
                {
                    Marshal.Release(adapter);
                }
            }

            return result;
        }
        finally
        {
            Marshal.Release(factory);
        }
    }

    private static T GetMethod<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(in Guid iid, out nint factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1(nint factory, uint index, out nint adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1(nint adapter, out AdapterDescription description);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDescription
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }
}
