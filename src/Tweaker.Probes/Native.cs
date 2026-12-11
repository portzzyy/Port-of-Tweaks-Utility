using System.Runtime.InteropServices;
using Tweaker.Core.Model;

namespace Tweaker.Probes;

#pragma warning disable SYSLIB1054 // DllImport is used deliberately: these structs use ByValTStr marshalling.

/// <summary>Read-only Win32 queries. No Set*/Change* APIs are imported anywhere in this project.</summary>
internal static class Native
{
    // ---------- Displays (user32 EnumDisplayDevices / EnumDisplaySettingsEx) ----------

    private const int EnumCurrentSettings = -1;
    private const int DisplayAttachedToDesktop = 0x1;
    private const int DisplayPrimaryDevice = 0x4;
    private const uint DmInterlaced = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsEx(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);

    private static DEVMODE NewDevMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
    private static DISPLAY_DEVICE NewDisplayDevice() => new() { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };

    public static List<DisplayInfo> Displays()
    {
        var list = new List<DisplayInfo>();
        for (uint i = 0; i < 32; i++)
        {
            var adapter = NewDisplayDevice();
            if (!EnumDisplayDevices(null, i, ref adapter, 0)) break;
            if ((adapter.StateFlags & DisplayAttachedToDesktop) == 0) continue;

            var mon = NewDisplayDevice();
            string? monitorName = EnumDisplayDevices(adapter.DeviceName, 0, ref mon, 0) ? mon.DeviceString : null;

            var cur = NewDevMode();
            if (!EnumDisplaySettingsEx(adapter.DeviceName, EnumCurrentSettings, ref cur, 0))
            {
                list.Add(new(adapter.DeviceName, monitorName, (adapter.StateFlags & DisplayPrimaryDevice) != 0, null, null, null, null, null));
                continue;
            }

            int maxAtRes = 0, maxAny = 0;
            for (var m = 0; m < 4096; m++)
            {
                var mode = NewDevMode();
                if (!EnumDisplaySettingsEx(adapter.DeviceName, m, ref mode, 0)) break;
                if ((mode.dmDisplayFlags & DmInterlaced) != 0) continue;
                var hz = (int)mode.dmDisplayFrequency;
                if (hz <= 1) continue; // 0/1 mean "hardware default"
                maxAny = Math.Max(maxAny, hz);
                if (mode.dmPelsWidth == cur.dmPelsWidth && mode.dmPelsHeight == cur.dmPelsHeight)
                    maxAtRes = Math.Max(maxAtRes, hz);
            }

            int? curHz = cur.dmDisplayFrequency > 1 ? (int)cur.dmDisplayFrequency : null;
            list.Add(new(
                adapter.DeviceName, monitorName, (adapter.StateFlags & DisplayPrimaryDevice) != 0,
                (int)cur.dmPelsWidth, (int)cur.dmPelsHeight, curHz,
                maxAtRes > 0 ? maxAtRes : null, maxAny > 0 ? maxAny : null));
        }
        return list;
    }

    // ---------- Power scheme (powrprof, read-only) ----------

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroup, IntPtr powerSetting, IntPtr buffer, ref uint bufferSize);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(out uint minimum, out uint maximum, out uint current);

    /// <summary>The timer interval Windows is using right now, in 100 ns units. 156250 = the 15.625 ms default; 5000 = 0.5 ms.</summary>
    public static int? CurrentTimerResolution() =>
        NtQueryTimerResolution(out _, out _, out var cur) == 0 && cur > 0 ? (int)cur : null;

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static PowerInfo? ActivePowerScheme()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != 0 || ptr == IntPtr.Zero) return null;
        Guid guid;
        try { guid = Marshal.PtrToStructure<Guid>(ptr); }
        finally { LocalFree(ptr); }

        string? name = null;
        uint size = 0;
        if (PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size) == 0 && size > 0)
        {
            var buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0)
                    name = Marshal.PtrToStringUni(buf);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return new PowerInfo(guid, name);
    }

    // ---------- CPU topology (GetLogicalProcessorInformationEx) ----------

    private const int RelationProcessorCore = 0;
    private const int RelationCache = 2;
    private const int RelationAll = 0xffff;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref uint returnedLength);

    /// <summary>
    /// Hybrid = more than one EfficiencyClass among cores (Intel P+E cores).
    /// L3 domains = number of distinct level-3 caches (more than one on AMD multi-CCD parts).
    /// </summary>
    public static (bool? IsHybrid, int? L3Domains) CpuTopology()
    {
        uint len = 0;
        GetLogicalProcessorInformationEx(RelationAll, IntPtr.Zero, ref len);
        if (len == 0) return (null, null);
        var buf = Marshal.AllocHGlobal((int)len);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationAll, buf, ref len)) return (null, null);
            var classes = new HashSet<byte>();
            var l3 = 0;
            var offset = 0;
            while (offset < len)
            {
                var p = buf + offset;
                var rel = Marshal.ReadInt32(p, 0);
                var size = Marshal.ReadInt32(p, 4);
                if (size <= 0) break;
                if (rel == RelationProcessorCore)
                    classes.Add(Marshal.ReadByte(p, 9)); // PROCESSOR_RELATIONSHIP.EfficiencyClass
                else if (rel == RelationCache && Marshal.ReadByte(p, 8) == 3) // CACHE_RELATIONSHIP.Level
                    l3++;
                offset += size;
            }
            return (classes.Count == 0 ? null : classes.Count > 1, l3);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}
