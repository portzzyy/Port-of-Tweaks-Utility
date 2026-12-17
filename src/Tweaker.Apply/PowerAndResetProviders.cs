using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// One setting of the active power plan (plugged-in value), via the documented powercfg commands.
/// Same place as Control Panel > Power Options > Change plan settings > Change advanced power settings.
/// </summary>
public sealed partial class PowerSettingProvider : ISettingProvider
{
    public string Kind => "power.setting";

    [GeneratedRegex(@"^[0-9a-fA-F\-]{36}$")]
    private static partial Regex Guid();

    [GeneratedRegex(@"0x([0-9a-fA-F]+)")]
    private static partial Regex Hex();

    /// <summary>
    /// The plugged-in value from "powercfg /qh" for one setting. Windows translates the labels, so go by position:
    /// the last two hex numbers are the current plugged-in (AC) and battery (DC) values.
    /// </summary>
    public static int? ParseAcValue(string output)
    {
        var m = Hex().Matches(output);
        return m.Count < 2 ? null : int.Parse(m[^2].Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static (string Sub, string Setting) Ids(TweakDefinition t)
    {
        var sub = t.ArgString("subgroup") ?? "";
        var setting = t.ArgString("setting") ?? "";
        if (!Guid().IsMatch(sub) || !Guid().IsMatch(setting)) throw new InvalidDataException("Power setting GUIDs are missing or malformed.");
        return (sub, setting);
    }

    private static string PowerCfg(string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("powercfg.exe"), args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Couldn't start powercfg.");
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit(15_000);
        if (p.ExitCode != 0) throw new InvalidOperationException($"powercfg failed: {(error + output).Trim()}");
        return output;
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var (sub, setting) = Ids(t);
        return ParseAcValue(PowerCfg($"/qh SCHEME_CURRENT {sub} {setting}")) is int v
            ? SettingValue.Of(v.ToString(CultureInfo.InvariantCulture))
            : throw new NotSupportedException("This power plan doesn't expose that setting.");
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) =>
        SettingValue.Of((t.ArgInt("value") ?? throw new InvalidDataException("Missing 'value'.")).ToString(CultureInfo.InvariantCulture));

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        if (!value.Exists) return; // a plan setting always has a value
        var (sub, setting) = Ids(t);
        var v = int.Parse(value.Value!, CultureInfo.InvariantCulture);
        PowerCfg($"/setacvalueindex SCHEME_CURRENT {sub} {setting} {v}");
        PowerCfg("/setactive SCHEME_CURRENT"); // re-apply the plan so the new value takes effect now
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        !value.Exists ? "Not available in this power plan"
        : t.Args.TryGetProperty("labels", out var labels) && labels.TryGetProperty(value.Value!, out var l)
            ? $"{l.GetString()} (plugged in)" : $"Index {value.Value} (plugged in)";
}

/// <summary>
/// Puts a watched registry value back to its Windows default (or removes it when Windows doesn't ship it).
/// Only values listed in the built-in catalog entry can be touched.
/// </summary>
public sealed class RegistryResetProvider : ISettingProvider
{
    public string Kind => "registry.reset";

    private static WatchedValue Value(TweakDefinition t, TweakTarget target) =>
        RegistryValueList.Find(t, target.Id) ?? throw new InvalidOperationException($"'{target.Id}' isn't on this tweak's list.");

    private static RegistryKey Root(WatchedValue v) => v.Hive switch
    {
        "HKLM" => Registry.LocalMachine,
        "HKCU" => Registry.CurrentUser,
        _ => throw new InvalidDataException($"Unsupported hive '{v.Hive}'."),
    };

    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => Value(t, target).Hive == "HKLM";

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        var v = Value(t, target);
        using var k = Root(v).OpenSubKey(v.Key);
        return k?.GetValue(v.Name) switch
        {
            null => SettingValue.Absent,
            int i => SettingValue.Of(i.ToString(CultureInfo.InvariantCulture)),
            var other => SettingValue.Of(other.ToString() ?? ""),
        };
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current)
    {
        var v = Value(t, target);
        return v.Default is int d ? SettingValue.Of(d.ToString(CultureInfo.InvariantCulture)) : SettingValue.Absent;
    }

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var v = Value(t, target);
        if (value.Exists)
        {
            using var k = Root(v).CreateSubKey(v.Key, writable: true);
            if (int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) k.SetValue(v.Name, n, RegistryValueKind.DWord);
            else k.SetValue(v.Name, value.Value ?? "", RegistryValueKind.String); // restoring a non-DWORD someone else wrote
        }
        else
        {
            using var k = Root(v).OpenSubKey(v.Key, writable: true);
            k?.DeleteValue(v.Name, throwOnMissingValue: false);
        }
    }

    public string Describe(TweakDefinition t, SettingValue value)
    {
        if (!value.Exists) return "Not set (Windows default)";
        return value.Value!;
    }
}

/// <summary>
/// Hibernation on or off, with the documented "powercfg /hibernate" command. Turning it off removes hiberfil.sys
/// (and Fast Startup, which needs it). State is read from the HibernateEnabled value Windows keeps for it.
/// </summary>
public sealed class HibernateProvider : ISettingProvider
{
    public string Kind => "power.hibernate";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities([Out] byte[] capabilities);

    /// <summary>SYSTEM_POWER_CAPABILITIES.SystemS4 (byte 6): the firmware offers the hibernate sleep state.</summary>
    private static bool CanHibernate()
    {
        var capabilities = new byte[128];
        return !GetPwrCapabilities(capabilities) || capabilities[6] != 0;
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target)
    {
        // Without it "powercfg /hibernate on" fails, so turning it off could not be undone.
        if (!CanHibernate()) throw new NotSupportedException("This PC doesn't support hibernation.");
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
        var v = k?.GetValue("HibernateEnabled");
        return SettingValue.Of(v is int i && i == 0 ? "off" : "on");
    }

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Of(t.ArgString("value") ?? "off");

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var arg = value.Value == "off" ? "/hibernate off" : value.Value == "on" ? "/hibernate on" : throw new InvalidOperationException("Hibernation is on or off.");
        using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("powercfg.exe"), arg)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Couldn't start powercfg.");
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(20_000);
        if (p.ExitCode != 0) throw new InvalidOperationException($"powercfg failed: {output.Trim()}");
    }

    public string Describe(TweakDefinition t, SettingValue value) => value.Value == "off" ? "Hibernation: off" : "Hibernation: on";
}

/// <summary>
/// The "Port of Tweaks" power plan. Made as a copy of the built-in Balanced plan (so it also exists on PCs that hide
/// High performance), then low-latency settings are written with the documented powercfg /setacvalueindex.
/// The tweak's state is "which plan is active": the journal records the plan that was active before, and undo
/// re-activates it. The plan itself is left in the plan list, so turning the tweak on again reuses it.
/// </summary>
public sealed class PowerPlanProvider : ISettingProvider
{
    public const string PlanName = "Port of Tweaks";
    public const string Token = "port-of-tweaks";
    private const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    public string Kind => "power.plan";
    public bool RequiresAdmin(TweakDefinition t, TweakTarget target) => true;

    private static string PowerCfg(string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Tweaker.Core.SystemTool.At("powercfg.exe"), args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Couldn't start powercfg.");
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit(20_000);
        if (p.ExitCode != 0) throw new InvalidOperationException($"powercfg failed: {(error + output).Trim()}");
        return output;
    }

    private static readonly System.Text.RegularExpressions.Regex GuidRx = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

    private static (string Guid, string Name)? Active()
    {
        var o = PowerCfg("/getactivescheme");
        var m = GuidRx.Match(o);
        if (!m.Success) return null;
        var open = o.IndexOf('(');
        var close = o.LastIndexOf(')');
        return (m.Value, open >= 0 && close > open ? o[(open + 1)..close] : "");
    }

    private static string? FindPlan()
    {
        foreach (var line in PowerCfg("/list").Split('\n'))
            if (line.Contains($"({PlanName})", StringComparison.OrdinalIgnoreCase) && GuidRx.Match(line) is { Success: true } m)
                return m.Value;
        return null;
    }

    public SettingValue Read(TweakDefinition t, TweakTarget target) =>
        Active() is { } a ? SettingValue.Of(a.Name.Equals(PlanName, StringComparison.OrdinalIgnoreCase) ? Token : a.Guid)
                          : throw new NotSupportedException("Windows didn't report the active power plan.");

    public SettingValue Desired(TweakDefinition t, TweakTarget target, SettingValue current) => SettingValue.Of(Token);

    // (subgroup, setting, plugged-in value, battery value or null = leave alone, optional: skip silently if this PC lacks it)
    private static readonly (string Sub, string Setting, int Ac, int? Dc, bool Optional, bool PcOnly)[] Settings =
    [
        ("SUB_PROCESSOR", "PROCTHROTTLEMIN", 100, null, false, false),
        ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100, null, false, false),
        ("SUB_PROCESSOR", "0cc5b647-c1df-4637-891a-dec35c318583", 100, null, true, false),      // core parking: minimum unparked cores
        ("SUB_PROCESSOR", "be337238-0d82-4146-a960-4f3749d470c7", 2, null, true, false),       // processor performance boost mode: aggressive
        ("SUB_PROCESSOR", "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", 0, null, true, false),       // energy performance preference: 0 = favour performance (PERFEPP)
        ("SUB_PROCESSOR", "619b7505-003b-4e82-b7a6-4dd29c300971", 100, null, true, false),     // latency sensitivity hint: performance level 100% (LATENCYHINTPERF)
        ("SUB_PCIEXPRESS", "ASPM", 0, 0, true, true),                                           // PCIe link state power management: off (desktops only)
        ("SUB_DISK", "DISKIDLE", 0, 0, true, true),                                             // never spin down / power off the disk (desktops only)
        ("SUB_DISK", "0b2d69d7-a2a1-449c-9680-f91c70521c60", 0, null, true, true),              // SATA (AHCI) link power management: Active (desktops only)
        ("2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0, null, true, true),  // USB selective suspend: off (desktops only)
        ("2a737441-1930-4402-8d77-b2bebba308a3", "d4e98f31-5ffe-4ce1-be31-1b38b384c009", 0, null, true, true),  // USB 3 link power management: off (desktops only)
        ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, null, true, false), // Wi-Fi adapter power saving: maximum performance (plugged in)
    ];

    public void Write(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var laptop = (t.ArgString("profile") ?? "pc").Equals("laptop", StringComparison.OrdinalIgnoreCase);
        string guid;
        if (value.Value == Token)
        {
            guid = FindPlan() ?? NewPlan();
            foreach (var s in Settings)
            {
                if (laptop && s.PcOnly) continue;
                try
                {
                    PowerCfg($"/setacvalueindex {guid} {s.Sub} {s.Setting} {s.Ac}");
                    if (s.Dc is int dc && !laptop) PowerCfg($"/setdcvalueindex {guid} {s.Sub} {s.Setting} {dc}");
                }
                catch when (s.Optional) { /* this Windows build or CPU doesn't have the setting */ }
            }
        }
        else guid = value.Value ?? Balanced;
        PowerCfg($"/setactive {guid}");
    }

    private static string NewPlan()
    {
        var o = PowerCfg($"/duplicatescheme {Balanced}");
        var m = GuidRx.Match(o);
        if (!m.Success) throw new InvalidOperationException("Windows didn't create the power plan.");
        PowerCfg($"/changename {m.Value} \"{PlanName}\" \"Low-latency plan from Port of Tweaks Util\"");
        return m.Value;
    }

    public string Describe(TweakDefinition t, SettingValue value) =>
        value.Value == Token ? $"{PlanName} plan active"
        : value.Value == Balanced ? "Balanced plan active"
        : value.Value is null ? "unknown" : $"Another plan active ({value.Value})";
}
