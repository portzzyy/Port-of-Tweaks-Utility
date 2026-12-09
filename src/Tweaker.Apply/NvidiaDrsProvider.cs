using System.Globalization;
using System.Runtime.InteropServices;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// One DWORD setting in the NVIDIA driver's current global profile (what NVIDIA Control Panel calls Global
/// Settings and NVIDIA Profile Inspector calls the Base Profile), through NVIDIA's public NVAPI driver-settings
/// (DRS) functions. Function and setting IDs come from NVIDIA's MIT-licensed headers (github.com/NVIDIA/nvapi):
/// nvapi_interface.h and NvApiDriverSettings.h.
/// Absent = the user never set it, so the driver's own default applies; writing absent deletes the user value.
/// </summary>
public sealed class NvidiaDrsProvider : ISettingProvider
{
    public string Kind => "nvidia.drs";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true; // the driver's settings store is machine-wide

    private static uint SettingId(TweakDefinition t) =>
        uint.Parse((t.ArgString("setting_id") ?? throw new InvalidDataException("Missing 'setting_id'.")).Replace("0x", ""),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static uint WantValue(TweakDefinition t) =>
        uint.Parse((t.ArgString("value") ?? throw new InvalidDataException("Missing 'value'.")).Replace("0x", ""),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    public SettingValue Read(TweakDefinition t, TweakTarget target) =>
        Nvapi.WithSession(false, (s, p) =>
        {
            var (rc, current, predefined) = Nvapi.GetDword(s, p, SettingId(t));
            if (rc == Nvapi.SettingNotFound || (rc == 0 && predefined)) return SettingValue.Absent;
            Nvapi.Check(rc, "read the setting");
            return SettingValue.Of(current.ToString("x", CultureInfo.InvariantCulture));
        });

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        var want = WantValue(t).ToString("x", CultureInfo.InvariantCulture);
        // The driver default already is the wanted value (e.g. shader cache on): nothing to change.
        if (!current.Exists && t.ArgString("default") is { } d && d.Replace("0x", "").Equals(want, StringComparison.OrdinalIgnoreCase))
            return current;
        return SettingValue.Of(want);
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value) =>
        Nvapi.WithSession(true, (s, p) =>
        {
            var id = SettingId(t);
            if (value.Exists) Nvapi.Check(Nvapi.SetDword(s, p, id, uint.Parse(value.Value!, NumberStyles.HexNumber, CultureInfo.InvariantCulture)), "change the setting");
            else
            {
                var rc = Nvapi.Delete(s, p, id);
                if (rc != Nvapi.SettingNotFound) Nvapi.Check(rc, "reset the setting");
            }
            return 0;
        });

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!value.Exists) return t.ArgString("absent_label") ?? "Driver default";
        if (t.Args.TryGetProperty("labels", out var labels))
            foreach (var l in labels.EnumerateObject())
                if (l.Name.Replace("0x", "").Equals(value.Value, StringComparison.OrdinalIgnoreCase)) return l.Value.GetString() ?? value.Value!;
        return $"0x{value.Value}";
    }
}

/// <summary>Minimal NVAPI DRS binding. Only the documented functions this app needs.</summary>
internal static class Nvapi
{
    public const int SettingNotFound = -160; // NVAPI_SETTING_NOT_FOUND, as returned by the driver

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NoArgs();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int OutHandle(out IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int OneHandle(IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SessionOutProfile(IntPtr session, out IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetSettingFn(IntPtr session, IntPtr profile, uint id, IntPtr setting);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetSettingFn(IntPtr session, IntPtr profile, IntPtr setting);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ProfileIdFn(IntPtr session, IntPtr profile, uint id);

    // nvapi_interface.h
    private const uint Initialize = 0x0150e828, CreateSession = 0x0694d52e, DestroySession = 0xdad9cff8, LoadSettings = 0x375dbd6b,
        SaveSettings = 0xfcbc7e14, GetCurrentGlobalProfile = 0x617bff9f, GetSetting = 0x73bf8338, SetSetting = 0x577dd202,
        DeleteProfileSetting = 0xe4a26362;

    // NVDRS_SETTING_V1 (nvapi.h, pack 4): version, settingName[2048 UTF-16], settingId, settingType, settingLocation,
    // isCurrentPredefined, isPredefinedValid, predefined union (4100 bytes: binary = length + 4096), current union.
    private const int StructSize = 12320, NameOffset = 4, IdOffset = 4 + 4096, TypeOffset = IdOffset + 4,
        IsPredefinedOffset = IdOffset + 12, PredefinedValueOffset = IdOffset + 20, CurrentValueOffset = PredefinedValueOffset + 4100;
    private const int Version = StructSize | (1 << 16); // MAKE_NVAPI_VERSION(NVDRS_SETTING_V1, 1)

    private static T Fn<T>(uint id) where T : Delegate
    {
        var p = QueryInterface(id);
        if (p == IntPtr.Zero) throw new NotSupportedException("This NVIDIA driver doesn't provide the settings interface.");
        return Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    public static void Check(int rc, string what)
    {
        if (rc != 0) throw new InvalidOperationException($"The NVIDIA driver couldn't {what} (NVAPI error {rc}).");
    }

    public static T WithSession<T>(bool save, Func<IntPtr, IntPtr, T> body)
    {
        try { Check(Fn<NoArgs>(Initialize)(), "start"); }
        catch (DllNotFoundException) { throw new NotSupportedException("No NVIDIA driver is installed."); }
        Check(Fn<OutHandle>(CreateSession)(out var session), "open its settings");
        try
        {
            Check(Fn<OneHandle>(LoadSettings)(session), "load its settings");
            Check(Fn<SessionOutProfile>(GetCurrentGlobalProfile)(session, out var profile), "find the global profile");
            var result = body(session, profile);
            if (save) Check(Fn<OneHandle>(SaveSettings)(session), "save its settings");
            return result;
        }
        finally { Fn<OneHandle>(DestroySession)(session); }
    }

    private static IntPtr NewSetting()
    {
        var buf = Marshal.AllocHGlobal(StructSize);
        Marshal.Copy(new byte[StructSize], 0, buf, StructSize);
        Marshal.WriteInt32(buf, 0, Version);
        return buf;
    }

    public static (int Rc, uint Current, bool Predefined) GetDword(IntPtr session, IntPtr profile, uint id)
    {
        var buf = NewSetting();
        try
        {
            var rc = Fn<GetSettingFn>(GetSetting)(session, profile, id, buf);
            if (rc != 0) return (rc, 0, false);
            return (0, (uint)Marshal.ReadInt32(buf, CurrentValueOffset), Marshal.ReadInt32(buf, IsPredefinedOffset) != 0);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static int SetDword(IntPtr session, IntPtr profile, uint id, uint value)
    {
        var buf = NewSetting();
        try
        {
            Marshal.WriteInt32(buf, IdOffset, (int)id);
            Marshal.WriteInt32(buf, TypeOffset, 0); // NVDRS_DWORD_TYPE
            Marshal.WriteInt32(buf, CurrentValueOffset, (int)value);
            return Fn<SetSettingFn>(SetSetting)(session, profile, buf);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static int Delete(IntPtr session, IntPtr profile, uint id) => Fn<ProfileIdFn>(DeleteProfileSetting)(session, profile, id);
}
