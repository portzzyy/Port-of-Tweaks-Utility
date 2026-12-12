using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

#pragma warning disable SYSLIB1054 // DllImport kept for ByValTStr struct marshalling

public static class ProviderRegistry
{
    public static IReadOnlyDictionary<string, ISettingProvider> Create() =>
        new ISettingProvider[]
        {
            new MouseAccelerationProvider(), new MouseSpeedProvider(), new DisplayRefreshProvider(),
            new PowerSchemeProvider(), new RegistryDwordProvider(), new StartupApprovedProvider(), new NetAdapterAdvancedProvider(),
            new RegistryMultiProvider(), new RegistryKvStringProvider(), new AppxPackageProvider(), new RegistryStringProvider(), new StartupEntryProvider(),
            new HostsFileProvider(), new PowerSettingProvider(), new PowerPlanProvider(), new HibernateProvider(), new RegistryResetProvider(), new BcdOptionProvider(),
            new MsiModeProvider(), new InterruptPriorityProvider(), new InterruptAffinityProvider(), new DeviceEnabledProvider(),
            new ServiceStartProvider(), new DefenderRealtimeProvider(), new NvidiaDrsProvider(),
            new NetAdapterPropertyProvider(), new DnsServersProvider(), new StaticIpProvider(), new VisualEffectsProvider(), new TcpGlobalProvider(), new TcpNagleProvider(),
        }.ToDictionary(p => p.Kind);

    public static IReadOnlyDictionary<string, IActionProvider> CreateActions() =>
        new IActionProvider[] { new ShaderCacheAction() }.Concat(NetworkRepairAction.All()).Append(new LatencyTestAction()).Append(new WlanReportAction()).ToDictionary(a => a.Kind);
}

internal static class User32
{
    public const uint SPI_GETMOUSE = 0x0003, SPI_SETMOUSE = 0x0004, SPI_GETMOUSESPEED = 0x0070, SPI_SETMOUSESPEED = 0x0071;
    public const uint SPIF_UPDATEINIFILE = 0x01, SPIF_SENDCHANGE = 0x02;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    public static extern bool SpiInts(uint action, uint param, [In, Out] int[] value, uint winIni);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    public static extern bool SpiInt(uint action, uint param, ref int value, uint winIni);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    public static extern bool SpiPtr(uint action, uint param, IntPtr value, uint winIni);

    public static void Check(bool ok, string what)
    {
        if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), $"{what} failed");
    }
}

/// <summary>"Enhance pointer precision" = the third value of SPI_GETMOUSE (acceleration). Stored as "t1,t2,accel".</summary>
public sealed class MouseAccelerationProvider : ISettingProvider
{
    public string Kind => "mouse.acceleration";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var v = new int[3];
        User32.Check(User32.SpiInts(User32.SPI_GETMOUSE, 0, v, 0), "Reading mouse settings");
        return SettingValue.Of(string.Join(',', v));
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Of("0,0,0");

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var v = Parse(value);
        User32.Check(User32.SpiInts(User32.SPI_SETMOUSE, 0, v, User32.SPIF_UPDATEINIFILE | User32.SPIF_SENDCHANGE), "Changing mouse settings");
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!value.Exists) return "not set";
        var v = Parse(value);
        return v[2] == 0 ? "Enhance pointer precision: Off" : "Enhance pointer precision: On";
    }

    private static int[] Parse(SettingValue value)
    {
        var parts = (value.Value ?? "").Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        if (parts.Length != 3) throw new FormatException($"Expected three mouse values, got '{value.Value}'.");
        return parts;
    }
}

/// <summary>Pointer speed 1-20 (SPI_GETMOUSESPEED). 10 is the 6th slider notch, 1:1.</summary>
public sealed class MouseSpeedProvider : ISettingProvider
{
    public string Kind => "mouse.speed";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var speed = 0;
        User32.Check(User32.SpiInt(User32.SPI_GETMOUSESPEED, 0, ref speed, 0), "Reading pointer speed");
        return SettingValue.Of(speed.ToString(CultureInfo.InvariantCulture));
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of((t.ArgInt("speed") ?? 10).ToString(CultureInfo.InvariantCulture));

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var speed = int.Parse(value.Value ?? "", CultureInfo.InvariantCulture);
        if (speed is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(value), "Pointer speed must be 1-20.");
        User32.Check(User32.SpiPtr(User32.SPI_SETMOUSESPEED, 0, speed, User32.SPIF_UPDATEINIFILE | User32.SPIF_SENDCHANGE), "Changing pointer speed");
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!int.TryParse(value.Value, CultureInfo.InvariantCulture, out var s)) return "unknown";
        var notch = (s + 2) / 2; // slider notches 1-11 map to speeds 1,2,4,...,20
        return s == 10 ? "Pointer speed: notch 6 of 11 (1:1)" : $"Pointer speed: {s} of 20 (about notch {Math.Clamp(notch, 1, 11)} of 11)";
    }
}

/// <summary>Refresh rate of one monitor at its current resolution. Target id is the device name, e.g. \\.\DISPLAY1.</summary>
public sealed class DisplayRefreshProvider : ISettingProvider
{
    public string Kind => "display.refresh";

    private const int EnumCurrentSettings = -1;
    private const uint DmDisplayFrequency = 0x00400000, DmInterlaced = 0x2;
    private const uint CdsUpdateRegistry = 0x01, CdsTest = 0x02;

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
    private static extern bool EnumDisplaySettingsEx(string deviceName, int modeNum, ref DEVMODE devMode, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string deviceName, ref DEVMODE devMode, IntPtr hwnd, uint flags, IntPtr param);

    private static DEVMODE NewMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };

    private static DEVMODE Current(string device)
    {
        var dm = NewMode();
        if (!EnumDisplaySettingsEx(device, EnumCurrentSettings, ref dm, 0))
            throw new InvalidOperationException($"Can't read the display mode of {device}.");
        return dm;
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target) =>
        SettingValue.Of(Current(target.Id).dmDisplayFrequency.ToString(CultureInfo.InvariantCulture));

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        var cur = Current(target.Id);
        uint max = 0;
        for (var i = 0; i < 4096; i++)
        {
            var m = NewMode();
            if (!EnumDisplaySettingsEx(target.Id, i, ref m, 0)) break;
            if ((m.dmDisplayFlags & DmInterlaced) != 0 || m.dmDisplayFrequency <= 1) continue;
            if (m.dmPelsWidth == cur.dmPelsWidth && m.dmPelsHeight == cur.dmPelsHeight && m.dmBitsPerPel == cur.dmBitsPerPel)
                max = Math.Max(max, m.dmDisplayFrequency);
        }
        return max == 0 ? current : SettingValue.Of(max.ToString(CultureInfo.InvariantCulture));
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var hz = uint.Parse(value.Value ?? "", CultureInfo.InvariantCulture);
        var dm = Current(target.Id);
        dm.dmDisplayFrequency = hz;
        dm.dmFields = DmDisplayFrequency;
        var test = ChangeDisplaySettingsEx(target.Id, ref dm, IntPtr.Zero, CdsTest, IntPtr.Zero);
        if (test != 0) throw new InvalidOperationException($"Windows rejected {hz} Hz for this monitor in a test (code {test}). Nothing was changed.");
        var result = ChangeDisplaySettingsEx(target.Id, ref dm, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero);
        if (result != 0) throw new InvalidOperationException($"Windows couldn't switch to {hz} Hz (code {result}).");
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Exists ? $"{value.Value} Hz" : "unknown";
}

/// <summary>Active power plan GUID (powrprof).</summary>
public sealed class PowerSchemeProvider : ISettingProvider
{
    public string Kind => "power.scheme";

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroup, IntPtr setting, IntPtr buffer, ref uint bufferSize);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var rc = PowerGetActiveScheme(IntPtr.Zero, out var ptr);
        if (rc != 0 || ptr == IntPtr.Zero) throw new Win32Exception((int)rc, "Reading the active power plan failed");
        try { return SettingValue.Of(Marshal.PtrToStructure<Guid>(ptr).ToString()); }
        finally { LocalFree(ptr); }
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of(Guid.Parse(t.ArgString("scheme") ?? throw new InvalidDataException("Missing 'scheme' arg.")).ToString());

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var g = Guid.Parse(value.Value ?? "");
        var rc = PowerSetActiveScheme(IntPtr.Zero, ref g);
        if (rc != 0) throw new Win32Exception((int)rc, "Switching power plan failed");
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!Guid.TryParse(value.Value, out var g)) return "unknown";
        uint size = 0;
        if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size) == 0 && size > 0)
        {
            var buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0)
                    return $"Power plan: {Marshal.PtrToStringUni(buf)}";
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return $"Power plan {g}";
    }
}

/// <summary>A REG_DWORD under HKCU or HKLM. Absent values are recorded as absent and deleted on undo.</summary>
public sealed class RegistryDwordProvider : ISettingProvider
{
    public string Kind => "registry.dword";

    private static (RegistryKey Root, string Key, string Name) Location(TweakDefinition t)
    {
        var root = t.ArgString("hive") switch
        {
            "HKCU" => Registry.CurrentUser,
            "HKLM" => Registry.LocalMachine,
            var h => throw new InvalidDataException($"Unsupported hive '{h}'."),
        };
        return (root, t.ArgString("key") ?? throw new InvalidDataException("Missing 'key'."),
            t.ArgString("name") ?? throw new InvalidDataException("Missing 'name'."));
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var (root, key, name) = Location(t);
        using var k = root.OpenSubKey(key);
        return k?.GetValue(name) is int v ? SettingValue.Of(v.ToString(CultureInfo.InvariantCulture)) : SettingValue.Absent;
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        // "match_ram": the value is this PC's installed RAM in KB, rounded up to a whole GB (for SvcHostSplitThresholdInKB).
        var want = t.ArgInt("match_ram") == 1
            ? (int)Math.Min(int.MaxValue, (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes + (1L << 30) - 1) / (1L << 30) * 1024 * 1024)
            : t.ArgInt("value") ?? throw new InvalidDataException("Missing 'value'.");
        // A missing value Windows already treats as the wanted one needs no change (e.g. Game Mode defaults to on).
        if (!current.Exists && t.ArgInt("absent_means") == want) return current;
        return SettingValue.Of(want.ToString(CultureInfo.InvariantCulture));
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var (root, key, name) = Location(t);
        if (value.Exists)
        {
            using var k = root.CreateSubKey(key, writable: true);
            k.SetValue(name, int.Parse(value.Value ?? "", CultureInfo.InvariantCulture), RegistryValueKind.DWord);
        }
        else
        {
            using var k = root.OpenSubKey(key, writable: true);
            k?.DeleteValue(name, throwOnMissingValue: false);
        }
        // Explorer keeps its view options in memory; tell it they changed so File Explorer and Folder Options show the new value.
        if (key.StartsWith(@"Software\Microsoft\Windows\CurrentVersion\Explorer", StringComparison.OrdinalIgnoreCase))
            NotifyExplorer();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private static void NotifyExplorer()
    {
        try
        {
            SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "ShellState", 2, 2000, out _);   // WM_SETTINGCHANGE
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);                                   // SHCNE_ASSOCCHANGED: refresh shell views
        }
        catch { /* the setting is saved either way; Explorer picks it up on the next window */ }
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        !value.Exists ? t.ArgString("absent_label") ?? $"{t.ArgString("name")} not set (Windows default)"
        : t.Args.ValueKind == System.Text.Json.JsonValueKind.Object && t.Args.TryGetProperty("labels", out var labels)
          && labels.ValueKind == System.Text.Json.JsonValueKind.Object && labels.TryGetProperty(value.Value!, out var label)
            ? label.GetString() ?? value.Value!
            : $"{t.ArgString("name")} = {value.Value}";
}
